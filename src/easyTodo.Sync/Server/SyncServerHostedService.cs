using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using easyTodo.Sync.Contracts;
using easyTodo.Sync.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace easyTodo.Sync.Server;

/// <summary>
/// 主机角色（开发文档 §7）：Kestrel 承载 health/pair/sync/events/heartbeat/disconnect。
/// 全部数据端点 fail-closed；Token 只存哈希并绑定设备；revision 与 StoreId 持久化，重启不回退。
/// </summary>
public sealed class SyncServerHostedService : IHostedService
{
    private readonly SyncOptions _options;
    private readonly ISyncTaskStore _store;
    private readonly PairingRateLimiter _limiter;
    private readonly SyncDeviceRegistry _devices;
    private readonly ConcurrentDictionary<string, Channel<long>> _sse = new();
    private readonly ConcurrentDictionary<string, Challenge> _challenges = new();
    private readonly HashSet<string> _usedChallenges = [];
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly string _statePath;
    private WebApplication? _app;
    private readonly object _challengeGate = new();

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        // 协议契约（开发文档 §7.3/§6.2）使用 camelCase；手机端严格解析字段名
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    internal SyncOptions Options => _options;
    internal ISyncTaskStore Store => _store;
    internal SemaphoreSlim SyncGate => _syncGate;

    public string StoreId { get; }
    public long Revision { get; private set; }
    public string PairingCode { get; private set; }

    public SyncServerHostedService(SyncOptions options, TimeProvider? clock = null)
    {
        _options = options;
        _store = options.TaskStore ?? throw new InvalidOperationException("SyncOptions.TaskStore 未注入");
        _limiter = new PairingRateLimiter(clock);
        _statePath = options.ServerStatePath;
        LoadState(out var storeId, out var revision);
        StoreId = storeId;
        Revision = revision;
        PairingCode = PairingProof.NewPin();
        _devices = new SyncDeviceRegistry(options.DevicesPath, options.LegacyTokensPath, clock);
    }

    public IReadOnlyList<PairedDeviceInfo> PairedDevices => _devices.Snapshot();

    public void RegeneratePairingCode()
    {
        PairingCode = PairingProof.NewPin();
        lock (_challengeGate) _challenges.Clear();
        Log.Information("同步配对码已重新生成");
    }

    public bool RevokeDevice(string deviceId)
    {
        var removed = _devices.Revoke(deviceId);
        if (removed) CloseConnections(deviceId);
        return removed;
    }

    public void RevokeAll()
    {
        _devices.RevokeAll();
        foreach (var deviceId in _sse.Keys.ToArray()) CloseConnections(deviceId);
        Log.Information("同步设备已全部撤销");
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!IsHost) return;

        var tasks = _store.LoadAll();
        var maxTaskRevision = tasks.Count == 0 ? 0 : tasks.Max(task => task.Revision);
        if (maxTaskRevision > Revision) Revision = maxTaskRevision;
        PersistState(); // 主机启动即固化 StoreId 与 revision（客户端角色不写服务器状态）

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(Log.Logger);
        builder.WebHost.UseUrls($"http://0.0.0.0:{_options.Port}");
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 5 * 1024 * 1024);
        _app = builder.Build();
        _app.MapSyncEndpoints(this);
        Log.Information("同步主机启动，数据空间 {StoreId}，版本 {Revision}，端口 {Port}",
            StoreId, Revision, _options.Port);
        _options.StatusChanged?.Invoke(new SyncStatus(SyncPhase.Hosting, false, null));
        _ = _app.RunAsync(cancellationToken);
        await Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CloseAllConnections();
        if (_app is not null)
        {
            await _app.StopAsync(cancellationToken);
            Log.Information("同步主机停止");
        }
    }

    private bool IsHost => string.Equals(_options.Role, "host", StringComparison.OrdinalIgnoreCase);

    internal bool TryAuthenticate(HttpRequest request, out PairedDeviceRecord device)
    {
        device = null!;
        var value = request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        return _devices.TryAuthenticate(value[prefix.Length..].Trim(), out device);
    }

    internal void Touch(string deviceId) => _devices.Touch(deviceId);

    internal void BroadcastRevision(long revision)
    {
        foreach (var channel in _sse.Values)
        {
            // 有界通道满时丢弃旧值，只保留最新 revision（§7.4）
            while (!channel.Writer.TryWrite(revision) && channel.Reader.TryRead(out _))
            {
            }
        }
    }

    internal void RegisterConnection(string deviceId, Channel<long> channel)
    {
        if (_sse.TryRemove(deviceId, out var previous)) previous.Writer.TryComplete();
        _sse[deviceId] = channel;
    }

    internal void CloseConnections(string deviceId)
    {
        if (_sse.TryRemove(deviceId, out var channel)) channel.Writer.TryComplete();
    }

    private void CloseAllConnections()
    {
        foreach (var deviceId in _sse.Keys.ToArray()) CloseConnections(deviceId);
    }

    internal void SetRevision(long revision)
    {
        Revision = revision;
        PersistState();
    }

    internal Challenge? TakeChallenge(string challengeId)
    {
        lock (_challengeGate)
        {
            if (!_challenges.Remove(challengeId, out var challenge)) return null;
            _usedChallenges.Add(challengeId);
            return challenge.ExpiresAt > DateTimeOffset.UtcNow ? challenge : null;
        }
    }

    internal bool WasChallengeUsed(string challengeId)
    {
        lock (_challengeGate) return _usedChallenges.Contains(challengeId);
    }

    internal Challenge? PeekChallenge(string challengeId)
    {
        lock (_challengeGate) return _challenges.GetValueOrDefault(challengeId);
    }

    internal Challenge AddChallenge(string deviceId)
    {
        var challenge = new Challenge(
            Guid.NewGuid().ToString("N"),
            PairingProof.NewNonce(),
            DateTimeOffset.UtcNow.AddSeconds(SyncProtocol.ChallengeLifetimeSeconds),
            deviceId);
        lock (_challengeGate)
        {
            foreach (var key in _challenges.Where(pair => pair.Value.ExpiresAt <= DateTimeOffset.UtcNow)
                         .Select(pair => pair.Key).ToArray())
                _challenges.TryRemove(key, out _);
            if (_usedChallenges.Count > 256) _usedChallenges.Clear();
            _challenges[challenge.Id] = challenge;
        }
        return challenge;
    }

    internal bool RegisterPairedDevice(string deviceId, string deviceName, string token)
    {
        return _devices.AddOrReplace(deviceId, deviceName, TokenHasher.Hash(token));
    }

    internal bool IsPairingBlocked(string ip, string deviceId) => _limiter.IsBlocked(ip, deviceId);
    internal bool TryEnterPairingAttempt() => _limiter.TryEnterAttempt();
    internal void RegisterPairingFailure(string ip, string deviceId) => _limiter.RegisterFailure(ip, deviceId);
    internal void ResetPairingFailure(string ip, string deviceId) => _limiter.Reset(ip, deviceId);

    private void LoadState(out string storeId, out long revision)
    {
        try
        {
            if (File.Exists(_statePath) &&
                JsonSerializer.Deserialize<ServerState>(File.ReadAllText(_statePath), JsonOptions) is { } state &&
                Guid.TryParse(state.StoreId, out _))
            {
                storeId = state.StoreId;
                revision = state.Revision;
                return;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "同步主机状态文件损坏，重建数据空间标识");
        }
        storeId = Guid.NewGuid().ToString("N");
        revision = 0;
    }

    private void PersistState() => PersistState(StoreId, Revision);

    private void PersistState(string storeId, long revision)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            var tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new ServerState(storeId, revision), JsonOptions));
            File.Move(tmp, _statePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "同步主机状态写入失败，重启后按任务最大版本兜底");
        }
    }

    private sealed record ServerState(string StoreId, long Revision);

    internal sealed record Challenge(string Id, string ServerNonce, DateTimeOffset ExpiresAt, string DeviceId);
}

/// <summary>已配对设备表：只保存 Token 哈希与设备绑定（§6.4），旧明文令牌文件升级时迁移为哈希。</summary>
internal sealed class SyncDeviceRegistry
{
    private readonly string _path;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, PairedDeviceRecord> _records = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public SyncDeviceRegistry(string path, string legacyTokensPath, TimeProvider? clock = null)
    {
        _path = path;
        _clock = clock ?? TimeProvider.System;
        Load();
        MigrateLegacy(legacyTokensPath);
    }

    public PairedDeviceRecord? Authenticate(string token)
    {
        var hash = TokenHasher.Hash(token);
        lock (_gate) return _records.Values.FirstOrDefault(record => record.TokenHash == hash);
    }

    public bool TryAuthenticate(string token, out PairedDeviceRecord device)
    {
        device = Authenticate(token)!;
        return device is not null;
    }

    public bool AddOrReplace(string deviceId, string deviceName, string tokenHash)
    {
        lock (_gate)
        {
            _records[deviceId] = new PairedDeviceRecord(
                deviceId,
                deviceName,
                tokenHash,
                _clock.GetUtcNow(),
                null);
            Save();
            return true;
        }
    }

    public void Touch(string deviceId)
    {
        lock (_gate)
        {
            if (!_records.TryGetValue(deviceId, out var record)) return;
            _records[deviceId] = record with { LastSeenAt = _clock.GetUtcNow() };
        }
    }

    public bool Revoke(string deviceId)
    {
        lock (_gate)
        {
            if (!_records.Remove(deviceId)) return false;
            Save();
            return true;
        }
    }

    public void RevokeAll()
    {
        lock (_gate)
        {
            _records.Clear();
            Save();
        }
    }

    public IReadOnlyList<PairedDeviceInfo> Snapshot()
    {
        lock (_gate)
        {
            return _records.Values
                .OrderBy(record => record.DeviceName, StringComparer.OrdinalIgnoreCase)
                .Select(record => new PairedDeviceInfo(record.DeviceId, record.DeviceName, record.PairedAt, record.LastSeenAt))
                .ToList();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var records = JsonSerializer.Deserialize<List<PairedDeviceRecord>>(
                File.ReadAllText(_path), SyncServerHostedService.JsonOptions);
            if (records is null) return;
            foreach (var record in records.Where(record =>
                         !string.IsNullOrWhiteSpace(record.DeviceId) && !string.IsNullOrWhiteSpace(record.TokenHash)))
                _records[record.DeviceId] = record;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "同步设备表损坏，按空设备表启动（需重新配对）");
        }
    }

    private void MigrateLegacy(string legacyTokensPath)
    {
        if (!File.Exists(legacyTokensPath)) return;
        try
        {
            var legacy = JsonSerializer.Deserialize<Dictionary<string, string>>(
                File.ReadAllText(legacyTokensPath), SyncServerHostedService.JsonOptions);
            if (legacy is null) return;
            var migrated = false;
            lock (_gate)
            {
                foreach (var (deviceId, token) in legacy)
                {
                    if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(token)) continue;
                    if (_records.ContainsKey(deviceId)) continue;
                    _records[deviceId] = new PairedDeviceRecord(
                        deviceId, "旧版设备", TokenHasher.Hash(token), _clock.GetUtcNow(), null);
                    migrated = true;
                }
                if (migrated) Save();
            }
            if (migrated) Log.Information("旧版同步令牌已迁移为设备绑定哈希");
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "旧版同步令牌文件无法迁移，请重新配对");
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_records.Values.ToList(), SyncServerHostedService.JsonOptions));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error(ex, "同步设备表写入失败");
        }
    }
}

internal sealed record PairedDeviceRecord(
    string DeviceId,
    string DeviceName,
    string TokenHash,
    DateTimeOffset PairedAt,
    DateTimeOffset? LastSeenAt);

internal static class SyncEndpointMapper
{
    private const string SseContentType = "text/event-stream";

    public static void MapSyncEndpoints(this IEndpointRouteBuilder app, SyncServerHostedService server)
    {
        var json = SyncServerHostedService.JsonOptions;

        app.MapGet(SyncRoutes.Health, () => Results.Json(new HealthResponse(
            "ok", SyncProtocol.Version, server.Options.DeviceId, server.Options.DeviceName,
            server.StoreId, server.Revision), json));

        app.MapPost(SyncRoutes.PairChallenge, async (HttpRequest request) =>
        {
            PairChallengeRequest? payload;
            try
            {
                payload = await request.ReadFromJsonAsync<PairChallengeRequest>(json);
            }
            catch (JsonException)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_json", "请求内容无法解析");
            }
            if (payload is null || !Guid.TryParse(payload.DeviceId, out _))
                return Error(StatusCodes.Status400BadRequest, "invalid_device", "设备标识无效");

            var ip = RemoteIp(request);
            if (server.IsPairingBlocked(ip, payload.DeviceId) || !server.TryEnterPairingAttempt())
            {
                Log.Warning("同步配对被限流，设备 {DeviceId}", payload.DeviceId);
                return Error(StatusCodes.Status429TooManyRequests, "pairing_limited", "配对尝试过多，请稍后再试");
            }

            var challenge = server.AddChallenge(payload.DeviceId);
            return Results.Json(new PairChallengeResponse(
                challenge.Id, challenge.ServerNonce, challenge.ExpiresAt,
                server.Options.DeviceId, SyncProtocol.Version), json);
        });

        app.MapPost(SyncRoutes.PairConfirm, async (HttpRequest request) =>
        {
            PairConfirmRequest? payload;
            try
            {
                payload = await request.ReadFromJsonAsync<PairConfirmRequest>(json);
            }
            catch (JsonException)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_json", "请求内容无法解析");
            }
            if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId) ||
                string.IsNullOrWhiteSpace(payload.Proof) || string.IsNullOrWhiteSpace(payload.ClientNonce))
                return Error(StatusCodes.Status400BadRequest, "invalid_pair", "配对信息无效");

            var ip = RemoteIp(request);
            if (server.IsPairingBlocked(ip, payload.DeviceId) || !server.TryEnterPairingAttempt())
                return Error(StatusCodes.Status429TooManyRequests, "pairing_limited", "配对尝试过多，请稍后再试");

            var challenge = server.PeekChallenge(payload.ChallengeId);
            if (challenge is null)
                return server.WasChallengeUsed(payload.ChallengeId)
                    ? Error(StatusCodes.Status409Conflict, "challenge_used", "配对挑战已使用")
                    : PairFailed(server, ip, payload.DeviceId, "pair_failed");
            if (challenge.DeviceId != payload.DeviceId || challenge.ExpiresAt <= DateTimeOffset.UtcNow)
                return PairFailed(server, ip, payload.DeviceId, "pair_failed");

            var expected = PairingProof.Compute(
                server.PairingCode, challenge.Id, challenge.ServerNonce, payload.DeviceId, payload.ClientNonce);
            if (!PairingProof.FixedTimeEquals(expected, payload.Proof))
                return PairFailed(server, ip, payload.DeviceId, "pair_failed");
            if (server.TakeChallenge(payload.ChallengeId) is null)
                return PairFailed(server, ip, payload.DeviceId, "challenge_used");

            var token = TokenHasher.NewToken();
            server.RegisterPairedDevice(payload.DeviceId, payload.DeviceName, token);
            server.ResetPairingFailure(ip, payload.DeviceId);
            Log.Information("同步设备配对成功，设备 {DeviceName}（{DeviceId}）", payload.DeviceName, payload.DeviceId);
            return Results.Json(new PairConfirmResponse(
                token, payload.DeviceId, server.StoreId, SyncProtocol.Version), json);
        });

        app.MapPost(SyncRoutes.Sync, async (HttpRequest request) =>
        {
            if (!server.TryAuthenticate(request, out var device))
                return Error(StatusCodes.Status401Unauthorized, "unauthorized", "设备未配对或令牌已撤销");

            SyncRequest? payload;
            try
            {
                payload = await request.ReadFromJsonAsync<SyncRequest>(json);
            }
            catch (JsonException)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_json", "请求内容无法解析");
            }
            if (payload is null) return Error(StatusCodes.Status400BadRequest, "empty_body", "请求内容为空");
            if (payload.DeviceId != device.DeviceId)
                return Error(StatusCodes.Status403Forbidden, "device_mismatch", "请求设备与令牌不一致");
            if (payload.StoreId != server.StoreId)
                return Error(StatusCodes.Status409Conflict, "store_mismatch", "数据空间已变化，需要全量对账");
            if (payload.Changes.Count > SyncProtocol.MaxChangesPerRequest)
                return Error(StatusCodes.Status413PayloadTooLarge, "too_many_changes", "单次变更数量超过上限");
            if (payload.Changes.Any(change => change is null || !IsValidTask(change)))
                return Error(StatusCodes.Status400BadRequest, "invalid_change", "变更内容格式无效");

            server.Touch(device.DeviceId);
            await server.SyncGate.WaitAsync();
            try
            {
                var authoritative = await server.Store.LoadAllAsync();
                var currentRevision = authoritative.Count == 0 ? 0 : authoritative.Max(task => task.Revision);
                var startRevision = Math.Max(currentRevision, server.Revision);
                var (applied, rejected, merged, newRevision) =
                    LastWriteWinsResolver.ApplyChanges(authoritative, payload.Changes, startRevision);

                if (applied.Count > 0)
                    await server.Store.SaveAsync(merged);
                if (newRevision != server.Revision) server.SetRevision(newRevision);

                var pull = payload.FullSync
                    ? merged.ToList()
                    : merged.Where(task => task.Revision > payload.Cursor && task.Revision <= newRevision).ToList();

                if (applied.Count > 0) server.BroadcastRevision(newRevision);
                Log.Information("同步完成，设备 {DeviceName}，应用 {Applied} 条，拒绝 {Rejected} 条，版本 {Revision}",
                    device.DeviceName, applied.Count, rejected.Count, newRevision);

                return Results.Json(new SyncResponse(
                    server.StoreId, newRevision, applied, rejected, pull, payload.FullSync), json);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "同步合并失败，未推进版本");
                return Error(StatusCodes.Status500InternalServerError, "save_failed", "主机保存失败，请稍后重试");
            }
            finally
            {
                server.SyncGate.Release();
            }
        });

        app.MapGet(SyncRoutes.Events, async (HttpRequest request, CancellationToken cancellationToken) =>
        {
            if (!server.TryAuthenticate(request, out var device))
                return Error(StatusCodes.Status401Unauthorized, "unauthorized", "设备未配对或令牌已撤销");

            var response = request.HttpContext.Response;
            response.ContentType = SseContentType;
            response.Headers.CacheControl = "no-cache";
            response.Headers["X-Accel-Buffering"] = "no";
            var channel = Channel.CreateBounded<long>(new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            });
            server.RegisterConnection(device.DeviceId, channel);
            try
            {
                await WriteEventAsync(response, "ready",
                    new SseEnvelope(server.Revision, server.StoreId), cancellationToken);
                while (!cancellationToken.IsCancellationRequested)
                {
                    var read = channel.Reader.WaitToReadAsync(cancellationToken).AsTask();
                    var keepalive = Task.Delay(TimeSpan.FromSeconds(20), cancellationToken);
                    var finished = await Task.WhenAny(read, keepalive);
                    if (finished == keepalive)
                    {
                        await response.WriteAsync(": keepalive\n\n", cancellationToken);
                        await response.Body.FlushAsync(cancellationToken);
                        continue;
                    }
                    if (!await read) break;
                    while (channel.Reader.TryRead(out var revision))
                        await WriteEventAsync(response, "revision", new SseEnvelope(revision, server.StoreId), cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                server.CloseConnections(device.DeviceId);
            }
            return Results.Empty;
        });

        app.MapPost(SyncRoutes.Heartbeat, async (HttpRequest request) =>
        {
            if (!server.TryAuthenticate(request, out var device))
                return Error(StatusCodes.Status401Unauthorized, "unauthorized", "设备未配对或令牌已撤销");
            server.Touch(device.DeviceId);
            return Results.Json(new HeartbeatResponse(server.Revision, server.StoreId), json);
        });

        app.MapPost(SyncRoutes.Disconnect, (HttpRequest request) =>
        {
            if (!server.TryAuthenticate(request, out var device))
                return Error(StatusCodes.Status401Unauthorized, "unauthorized", "设备未配对或令牌已撤销");
            server.CloseConnections(device.DeviceId);
            return Results.Ok();
        });
    }

    private static IResult PairFailed(SyncServerHostedService server, string ip, string deviceId, string code)
    {
        server.RegisterPairingFailure(ip, deviceId);
        Log.Warning("同步配对失败，设备 {DeviceId}", deviceId);
        return Error(StatusCodes.Status403Forbidden, code, "配对码不正确或已过期");
    }

    private static string RemoteIp(HttpRequest request) =>
        request.HttpContext.Connection.RemoteIpAddress is { } address
            ? address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString()
            : "unknown";

    private static bool IsValidTask(Core.Models.TodoTask task) =>
        task.Id != Guid.Empty && task.Title is not null && task.UpdatedAt != default;

    private static IResult Error(int status, string code, string message) =>
        Results.Json(new { error = code, message }, statusCode: status);

    private static async Task WriteEventAsync(HttpResponse response, string name, object payload, CancellationToken ct)
    {
        await response.WriteAsync($"event: {name}\n", ct);
        await response.WriteAsync($"data: {JsonSerializer.Serialize(payload, SyncServerHostedService.JsonOptions)}\n\n", ct);
        await response.Body.FlushAsync(ct);
    }
}