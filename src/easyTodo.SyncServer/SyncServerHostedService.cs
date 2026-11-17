using easyTodo.Core.Abstractions;
using easyTodo.Core.Sync;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace easyTodo.SyncServer;

/// <summary>
/// Kestrel 托管（开发文档 12.1/12.5）：仅主机角色启动；绑任意局域网网卡（? 未做单网卡绑定）；
/// sync 会话经 SemaphoreSlim(1,1) 串行化，后到者拿到含前者结果的权威状态。
/// </summary>
internal sealed class SyncServerHostedService : IHostedService
{
    private readonly SyncOptions _options;
    private readonly ITodoStore _store;
    private WebApplication? _app;

    // 权威状态（进程内）：任务全量 + 单调 revision；? 未持久化 revision（重启后客户端 cursor>revision 会漏拉，见已知限制）
    private static readonly SemaphoreSlim SyncGate = new(1, 1);
    private long _revision;
    private long _loadedRevision;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SyncServerHostedService(SyncOptions options, ITodoStore store, IHostApplicationLifetime lifetime)
    {
        _options = options;
        _store = store;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!string.Equals(_options.Role, "host", StringComparison.OrdinalIgnoreCase))
            return; // 非主机角色：不启动 Kestrel

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://0.0.0.0:{_options.Port}");
        _app = builder.Build();

        _app.MapSyncEndpoints(_options, SyncGate, () => _store, () => Revision, r => _revision = r);

        _ = _app.RunAsync(cancellationToken);
        await Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_app is not null)
            await _app.StopAsync(cancellationToken);
    }

    private long Revision
    {
        get
        {
            if (_loadedRevision == 0)
            {
                // 从存储推导初始 revision（所有任务 Revision 最大值）
                var tasks = _store.LoadAllAsync().GetAwaiter().GetResult();
                _revision = tasks.Count == 0 ? 0 : tasks.Max(t => t.Revision);
                _loadedRevision = 1;
            }
            return _revision;
        }
    }
}

internal static class SyncEndpointMapper
{
    public static void MapSyncEndpoints(
        this IEndpointRouteBuilder app,
        SyncOptions options,
        SemaphoreSlim gate,
        Func<ITodoStore> store,
        Func<long> getRevision,
        Action<long> setRevision)
    {
        var jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() },
        };

        app.MapGet(SyncRoutes.Health, () =>
            Results.Json(new HealthResponse(getRevision(), options.DeviceId), jsonOptions));

        app.MapPost(SyncRoutes.Sync, async (HttpRequest request) =>
        {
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

            await gate.WaitAsync();
            try
            {
                var authoritative = await store().LoadAllAsync();
                var currentRevision = authoritative.Count == 0 ? 0 : authoritative.Max(t => t.Revision);
                var (applied, rejected, merged, newRevision) =
                    LastWriteWinsResolver.ApplyChanges(authoritative, payload.Changes, currentRevision);

                if (applied.Count > 0)
                    await store().SaveAsync(merged);
                setRevision(newRevision);

                // 拉回变更：revision ∈ (cursor, new]
                var pullBack = merged
                    .Where(t => t.Revision > payload.Cursor && t.Revision <= newRevision)
                    .ToList();

                return Results.Json(
                    new SyncResponse(newRevision, applied, rejected, pullBack),
                    jsonOptions);
            }
            finally
            {
                gate.Release();
            }
        });

        // ? /notify 推送到客户端：客户端 URL 注册/监听未实现（骨架期靠心跳收敛，见已知限制）
        app.MapPost(SyncRoutes.Notify, () => Results.Ok());
    }
}
