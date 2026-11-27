using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Net.Http.Json;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Sync;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace easyTodo.SyncServer;

/// <summary>
/// Kestrel 托管（开发文档 12.1/12.5）：仅主机角色启动；绑任意局域网网卡（单网卡绑定/防火墙弹窗见 README）；
/// sync 会话经 SemaphoreSlim(1,1) 串行化，后到者拿到含前者结果的权威状态。
/// revision 持久化到独立文件（sync-server-state.json），重启不回退（修游标倒挂漏拉，?12）。
/// 配对：6 位配对码换长期 Bearer token（12.2-3），token 落 sync-tokens.json。
/// </summary>
public sealed class SyncServerHostedService : IHostedService
{
    private readonly SyncOptions _options;
    internal string DeviceId => _options.DeviceId;
    internal readonly ITodoStore Store;
    private WebApplication? _app;

    internal readonly ConcurrentDictionary<string, string> ClientNotifyUrls = new(); // deviceId → notifyUrl
    internal readonly ConcurrentDictionary<string, string> Tokens = new();           // deviceId → token

    /// <summary>配对码：启动时生成，6 位数字；主机侧经托盘「显示配对码」查看（12.2-3）。</summary>
    public string PairingCode { get; } = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    internal static readonly SemaphoreSlim SyncGate = new(1, 1);
    public long Revision { get; private set; }

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _statePath;
    private readonly string _tokensPath;

    public SyncServerHostedService(SyncOptions options, ITodoStore store)
    {
        _options = options;
        Store = store;
        _statePath = options.ServerStatePath;
        _tokensPath = options.TokensPath;
        LoadTokens();
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!string.Equals(_options.Role, "host", StringComparison.OrdinalIgnoreCase))
            return; // 非主机角色：不启动 Kestrel

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(Log.Logger);
        builder.WebHost.UseUrls($"http://0.0.0.0:{_options.Port}");
        _app = builder.Build();

        _app.MapSyncEndpoints(this);

        // revision：持久化文件与任务最大 Revision 取较大者，杜绝游标倒挂（?12）
        var tasks = Store.LoadAll();
        var maxTaskRev = tasks.Count == 0 ? 0 : tasks.Max(t => t.Revision);
        Revision = Math.Max(LoadPersistedRevision(), maxTaskRev);
        Log.Information("同步主机启动，版本 {Revision}，端口 {Port}", Revision, _options.Port);

        _ = _app.RunAsync(cancellationToken);
        await Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_app is not null)
        {
            await _app.StopAsync(cancellationToken);
            Log.Information("同步主机停止");
        }
    }

    internal void SetRevision(long revision)
    {
        Revision = revision;
        PersistRevision(revision);
    }

    private long LoadPersistedRevision()
    {
        try
        {
            if (!File.Exists(_statePath)) return 0;
            var json = File.ReadAllText(_statePath);
            return JsonSerializer.Deserialize<ServerState>(json, JsonOptions)?.Revision ?? 0;
        }
        catch (JsonException ex)
        {
            Log.Warning(ex, "同步版本状态文件损坏，按 0 启动");
            return 0; // 收敛：坏文件按 0，再取任务最大 Revision 兜底
        }
    }

    private void PersistRevision(long revision)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            var tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new ServerState(revision), JsonOptions));
            File.Move(tmp, _statePath, overwrite: true);
        }
        catch (IOException ex)
        {
            Log.Warning(ex, "同步版本状态写入失败，下次启动仍按任务最大版本兜底");
        }
    }

    internal void SaveTokens()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_tokensPath)!);
            var tmp = _tokensPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Tokens, JsonOptions));
            File.Move(tmp, _tokensPath, overwrite: true);
        }
        catch (IOException ex)
        {
            Log.Error(ex, "同步配对令牌写入失败");
        }
    }

    private void LoadTokens()
    {
        try
        {
            if (!File.Exists(_tokensPath)) return;
            var json = File.ReadAllText(_tokensPath);
            if (JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions) is { } dict)
                foreach (var (k, v) in dict) Tokens[k] = v;
        }
        catch (JsonException ex)
        {
            Log.Warning(ex, "同步配对令牌文件损坏，按空令牌表启动");
        }
    }

    private sealed record ServerState(long Revision);
}

internal static class SyncEndpointMapper
{
    /// <summary>Bearer 鉴权（12.2-3）：尚无已配对设备时不鉴权（骨架兼容）；有则要求匹配任一已签发 token。</summary>
    private static bool IsAuthorized(SyncServerHostedService server, HttpRequest request) =>
        server.Tokens.Count == 0 ||
        (request.Headers.Authorization is { } auth &&
         auth.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) &&
         server.Tokens.Values.Contains(auth.ToString()["Bearer ".Length..].Trim()));

    public static void MapSyncEndpoints(this IEndpointRouteBuilder app, SyncServerHostedService server)
    {
        var jsonOptions = SyncServerHostedService.JsonOptions;

        app.MapGet(SyncRoutes.Health, () =>
            Results.Json(new HealthResponse(server.Revision, server.DeviceId), jsonOptions));

        // 配对：6 位码换长期 token；token 本地持久化，之后请求带 Bearer（12.2-3）
        app.MapPost(SyncRoutes.Pair, async (HttpRequest request) =>
        {
            PairRequest? payload;
            try
            {
                payload = await request.ReadFromJsonAsync<PairRequest>(jsonOptions);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "invalid json" });
            }
            if (payload is null || payload.Code != server.PairingCode)
            {
                Log.Warning("同步配对失败，配对码不匹配");
                return Results.Json(new { error = "invalid code" }, statusCode: 403);
            }

            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            server.Tokens[payload.DeviceId] = token;
            server.SaveTokens();
            Log.Information("同步设备配对成功，设备 {DeviceId}", payload.DeviceId);
            return Results.Json(new PairResponse(token), jsonOptions);
        });

        app.MapPost(SyncRoutes.Sync, async (HttpRequest request) =>
        {
            if (!IsAuthorized(server, request))
            {
                Log.Warning("同步请求未授权");
                return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            }

            SyncRequest? payload;
            try
            {
                payload = await request.ReadFromJsonAsync<SyncRequest>(jsonOptions);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "invalid json" });
            }
            if (payload is null) return Results.BadRequest(new { error = "empty body" });

            await SyncServerHostedService.SyncGate.WaitAsync();
            try
            {
                var authoritative = await server.Store.LoadAllAsync();
                var currentRevision = authoritative.Count == 0 ? 0 : authoritative.Max(t => t.Revision);
                var startRevision = Math.Max(currentRevision, server.Revision);
                var (applied, rejected, merged, newRevision) =
                    LastWriteWinsResolver.ApplyChanges(authoritative, payload.Changes, startRevision);

                if (applied.Count > 0)
                    await server.Store.SaveAsync(merged);
                server.SetRevision(newRevision);

                // 记录客户端回调地址（notify 推送加速，12.6-③）：连接来源 IP + 客户端声明的监听端口
                if (payload.ClientNotifyPort is { } port &&
                    request.HttpContext.Connection.RemoteIpAddress is { } ip)
                {
                    var ipText = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();
                    server.ClientNotifyUrls[payload.DeviceId] = $"http://{ipText}:{port}{SyncRoutes.Notify}";
                }

                // 拉回变更：revision ∈ (cursor, new]
                var pullBack = merged
                    .Where(t => t.Revision > payload.Cursor && t.Revision <= newRevision)
                    .ToList();

                _ = NotifyClientsAsync(server, newRevision); // 不阻塞响应；失败靠心跳收敛（12.6）
                Log.Information("同步请求完成，设备 {DeviceId}，应用 {Applied} 条，拒绝 {Rejected} 条，合并 {Merged} 条，版本 {Revision}",
                    payload.DeviceId, applied.Count, rejected.Count, merged.Count, newRevision);

                return Results.Json(new SyncResponse(newRevision, applied, rejected, pullBack), jsonOptions);
            }
            finally
            {
                SyncServerHostedService.SyncGate.Release();
            }
        });

        // 客户端侧 notify 监听入口（主机→客户端，仅 revision 数字）
        app.MapPost(SyncRoutes.Notify, () => Results.Ok());
    }

    private static async Task NotifyClientsAsync(SyncServerHostedService server, long revision)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        foreach (var url in server.ClientNotifyUrls.Values)
        {
            try
            {
                await http.PostAsJsonAsync(url, new NotifyRequest(revision), SyncServerHostedService.JsonOptions);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "同步变更通知失败，地址 {Url}，等待心跳收敛", url);
            }
        }
    }
}
