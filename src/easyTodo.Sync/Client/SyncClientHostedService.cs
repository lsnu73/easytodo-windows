using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using easyTodo.Core.Models;
using easyTodo.Sync.Contracts;
using easyTodo.Sync.Discovery;
using easyTodo.Sync.Protocol;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace easyTodo.Sync.Client;

/// <summary>
/// 客户端角色（开发文档 §8）：30 秒防抖上传 + SSE 下行通知 + 30 秒心跳 + 启动/网络恢复对账。
/// 增量上传依赖本地快照；全量对账在首次连接、换数据空间或离线超过 30 天时启用。
/// </summary>
public sealed class SyncClientHostedService : IHostedService, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SyncOptions _options;
    private readonly TimeProvider _clock;
    private readonly string _statePath;
    private readonly object _stateGate = new();
    private readonly HttpClient _http = SyncHttp.Create(TimeSpan.FromSeconds(10));
    private readonly HttpClient _sseHttp = SyncHttp.Create(Timeout.InfiniteTimeSpan);
    private CancellationTokenSource? _engineCts;
    private CancellationTokenSource? _debounceCts;
    private Task? _sseTask;
    private Timer? _heartbeat;
    private int _syncing;
    private int _dirty;
    private int _generation;
    private int _backoffSeconds;
    private int _lastReconnectSeconds;
    private bool _syncWasFailing;
    private long _revisionCursor;
    private string? _storeId;
    private Dictionary<string, long> _snapshot = [];
    private bool _hasSnapshot;
    private DateTimeOffset? _lastSyncedAt;
    private bool _mergeLocalOnce;
    private string? _hostUrl;
    private string? _hostName;
    private string? _token;
    private bool _manualDisconnect;

    public SyncClientHostedService(SyncOptions options, TimeProvider? clock = null)
    {
        _options = options;
        _clock = clock ?? TimeProvider.System;
        _statePath = options.ClientStatePath;
        LoadState();
    }

    private bool IsClient => !string.Equals(_options.Role, "host", StringComparison.OrdinalIgnoreCase);
    public bool IsConnected => _engineCts is { IsCancellationRequested: false };

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!IsClient || _options.ManualDisconnect || _options.TaskStore is null) return;
        if (string.IsNullOrWhiteSpace(_options.HostUrl) || string.IsNullOrWhiteSpace(_options.Token))
        {
            Report(SyncPhase.WaitingPairing, null);
            return;
        }
        // 旧配置可能没有 StoreId：先探活取当前数据空间，避免首轮请求被 409 拒绝
        var storeId = _options.StoreId;
        if (string.IsNullOrWhiteSpace(storeId) &&
            await SyncHttp.ProbeHealthAsync(_options.HostUrl, TimeSpan.FromSeconds(3)) is { } health)
        {
            storeId = health.StoreId;
            _hostName = health.DeviceName;
        }
        await ConnectAsync(_options.HostUrl, _options.Token, storeId, mergeLocal: false, _hostName);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await StopEngineAsync(sendDisconnect: true);
        _http.Dispose();
        _sseHttp.Dispose();
        Log.Information("同步客户端停止");
    }

    public void Dispose()
    {
        _engineCts?.Dispose();
        _debounceCts?.Dispose();
        _heartbeat?.Dispose();
    }

    /// <summary>连接或切换主机（供设置页与托盘调用）：健康检查由调用方先完成，这里只重建会话。</summary>
    public async Task ConnectAsync(string hostUrl, string token, string? storeId, bool mergeLocal, string? hostName = null)
    {
        if (!IsClient) return;
        var storeChanged = !string.Equals(storeId, _storeId, StringComparison.OrdinalIgnoreCase);
        _hostUrl = hostUrl.TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(hostName)) _hostName = hostName;
        _token = token;
        _storeId = storeId;
        _manualDisconnect = false;
        if (storeChanged || !_hasSnapshot)
        {
            _revisionCursor = 0;
            _snapshot = [];
            _hasSnapshot = false;
            _lastSyncedAt = null;
            PersistState();
        }
        _mergeLocalOnce = mergeLocal;

        await StopEngineAsync(sendDisconnect: false);
        _engineCts = new CancellationTokenSource();
        var generation = ++_generation;
        Report(SyncPhase.Connecting, null);
        _ = Task.Run(() => SyncLoopAsync(generation, _engineCts.Token));
        _sseTask = Task.Run(() => SseLoopAsync(generation, _engineCts.Token));
        _heartbeat?.Dispose();
        _heartbeat = new Timer(_ => _ = HeartbeatAsync(generation), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    /// <summary>手动断开：停止 SSE/心跳/对账，并尽力通知主机。</summary>
    public async Task DisconnectAsync(bool manual = true)
    {
        if (manual) _manualDisconnect = true;
        await StopEngineAsync(sendDisconnect: true);
        Report(manual ? SyncPhase.WaitingPairing : SyncPhase.Offline, _lastSyncedAt);
    }

    /// <summary>App 适配器把 TasksChangedMessage 转发到这里；30 秒防抖后上传。</summary>
    public void NotifyLocalChanged()
    {
        if (!IsConnected) return;
        _debounceCts?.Cancel();
        _debounceCts = new CancellationTokenSource();
        var token = _debounceCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(SyncProtocol.LocalChangeDebounceSeconds), token);
                TriggerSync();
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    /// <summary>标题栏手动同步入口：取消待执行的防抖并立即对账一次。</summary>
    public void RequestSync()
    {
        _debounceCts?.Cancel();
        TriggerSync();
    }

    public void OnNetworkAvailable()
    {
        if (!IsConnected) return;
        _ = SyncLoopAsync(_generation, _engineCts!.Token);
    }

    private void TriggerSync()
    {
        if (!IsConnected) return;
        _ = SyncLoopAsync(_generation, _engineCts!.Token);
    }

    private async Task StopEngineAsync(bool sendDisconnect)
    {
        var cts = _engineCts;
        _engineCts = null;
        _heartbeat?.Dispose();
        _heartbeat = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
        if (_sseTask is { } sse)
        {
            try { await sse.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch { }
        }
        _sseTask = null;
        if (sendDisconnect && IsClient) await SendDisconnectAsync();
    }

    private async Task SendDisconnectAsync()
    {
        if (_hostUrl is null || _token is null) return;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _hostUrl + SyncRoutes.Disconnect);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _http.SendAsync(request, timeout.Token);
        }
        catch
        {
            // 主动断开尽力而为，失败不影响本地断开
        }
    }

    /// <summary>单入口对账：上传变更 → 应用权威结果 → 保存游标/快照。请求失败进入退避重试。</summary>
    private async Task SyncLoopAsync(int generation, CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _syncing, 1, 0) != 0)
        {
            Volatile.Write(ref _dirty, 1);
            return;
        }
        Report(SyncPhase.Syncing, _lastSyncedAt);
        var succeeded = false;
        try
        {
            do
            {
                Interlocked.Exchange(ref _dirty, 0);
                if (generation != _generation || cancellationToken.IsCancellationRequested) return;
                await SyncOnceAsync(cancellationToken);
            } while (Volatile.Read(ref _dirty) != 0);
            succeeded = true;
            _backoffSeconds = 0;
            if (_syncWasFailing)
            {
                _syncWasFailing = false;
                Log.Information("与同步主机的同步已恢复（{Host}）", _hostUrl);
            }
            Report(SyncPhase.Online, _lastSyncedAt);
        }
        catch (SyncAuthException auth)
        {
            Log.Warning("同步会话被主机拒绝（{Host}）：{Reason}", _hostUrl,
                auth.Phase == SyncPhase.PairRequired ? "设备未配对或令牌已撤销" : "设备已被撤销");
            Report(auth.Phase, _lastSyncedAt);
            _ = StopEngineAsync(sendDisconnect: false);
        }
        catch (Exception ex)
        {
            _syncWasFailing = true;
            Report(SyncPhase.Offline, _lastSyncedAt);
            _backoffSeconds = _backoffSeconds == 0 ? 5 : Math.Min(_backoffSeconds * 3, 60);
            var delay = TimeSpan.FromSeconds(_backoffSeconds);
            Log.Warning(ex, "同步失败（主机 {Host}），{Seconds} 秒后重试", _hostUrl, _backoffSeconds);
            _ = Task.Delay(delay, cancellationToken).ContinueWith(task =>
            {
                if (!task.IsCanceled) TriggerSync();
            }, TaskScheduler.Default);
        }
        finally
        {
            Interlocked.Exchange(ref _syncing, 0);
            if (!succeeded && !cancellationToken.IsCancellationRequested && Volatile.Read(ref _dirty) != 0)
                TriggerSync();
        }
    }

    private async Task SyncOnceAsync(CancellationToken cancellationToken)
    {
        var store = _options.TaskStore!;
        var staleOffline = _lastSyncedAt is null ||
                           _clock.GetUtcNow() - _lastSyncedAt > TimeSpan.FromDays(30);
        var fullSync = !_hasSnapshot || staleOffline;
        var local = await store.LoadAllAsync(cancellationToken);
        List<TodoTask> changes;
        if (fullSync) changes = _mergeLocalOnce ? local.ToList() : [];
        else changes = DiffSnapshot(local);

        var request = new SyncRequest(
            _options.DeviceId, _storeId ?? "", _revisionCursor, fullSync, _mergeLocalOnce, changes);
        using var message = new HttpRequestMessage(HttpMethod.Post, _hostUrl + SyncRoutes.Sync)
        {
            Content = new StringContent(JsonSerializer.Serialize(request, JsonOptions), Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        using var response = await _http.SendAsync(message, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized)
            throw new SyncAuthException(SyncPhase.PairRequired);
        if (response.StatusCode is HttpStatusCode.Forbidden)
            throw new SyncAuthException(SyncPhase.Revoked);
        if (response.StatusCode is HttpStatusCode.Conflict)
        {
            // 数据空间变化：回读 health 取最新 StoreId，清空游标与快照，下一轮按全量对账
            if (_hostUrl is { } hostUrl &&
                await SyncHttp.ProbeHealthAsync(hostUrl, TimeSpan.FromSeconds(3)) is { } health)
                _storeId = health.StoreId;
            ResetClientSpace();
            throw new InvalidOperationException("主机数据空间已变化，改为全量对账");
        }
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<SyncResponse>(JsonOptions, cancellationToken)
                     ?? throw new InvalidOperationException("主机返回空响应");
        var current = await store.LoadAllAsync(cancellationToken);
        IReadOnlyList<TodoTask> final;
        if (result.ResetRequired)
        {
            final = result.Changes;
            if (!SameSet(current, final))
                await store.SaveAsync(final, cancellationToken);
        }
        else if (result.Changes.Count > 0)
        {
            var merged = current.ToList();
            foreach (var incoming in result.Changes)
            {
                var index = merged.FindIndex(task => task.Id == incoming.Id);
                if (index < 0) merged.Add(incoming);
                else if (LastWriteWinsResolver.Compare(merged[index], incoming) == LastWriteWinsResolver.Outcome.IncomingWins)
                    merged[index] = incoming;
            }
            final = merged;
            await store.SaveAsync(merged, cancellationToken);
        }
        else
        {
            final = current;
        }

        _revisionCursor = result.Cursor;
        _storeId = result.StoreId;
        _snapshot = final.ToDictionary(task => task.Id.ToString(), task => task.UpdatedAt.UtcTicks);
        _hasSnapshot = true;
        _lastSyncedAt = _clock.GetUtcNow();
        _mergeLocalOnce = false;
        PersistState();
        Log.Information("设备 {FromDevice} 向设备 {ToDevice} 同步完成：上传 {Uploaded} 条，接收 {Received} 条，版本 {Revision}",
            _options.DeviceName, _hostName ?? _hostUrl ?? "主机", changes.Count, result.Changes.Count, result.Cursor);
    }

    private List<TodoTask> DiffSnapshot(IReadOnlyList<TodoTask> local)
    {
        if (!_hasSnapshot) return local.ToList();
        return local.Where(task =>
            !_snapshot.TryGetValue(task.Id.ToString(), out var ticks) || ticks != task.UpdatedAt.UtcTicks).ToList();
    }

    private static bool SameSet(IReadOnlyList<TodoTask> left, IReadOnlyList<TodoTask> right) =>
        left.Count == right.Count && left.All(task => right.Any(other =>
            other.Id == task.Id && other.UpdatedAt == task.UpdatedAt && other.DeletedAt == task.DeletedAt));

    private void ResetClientSpace()
    {
        _revisionCursor = 0;
        _snapshot = [];
        _hasSnapshot = false;
        _lastSyncedAt = null;
        PersistState();
    }

    /// <summary>SSE 长连接：ready/revision 只含版本号；断线按 2s→60s→120s 退避，30 分钟后停止后台重连。</summary>
    private async Task SseLoopAsync(int generation, CancellationToken cancellationToken)
    {
        var startedAt = _clock.GetUtcNow();
        while (!cancellationToken.IsCancellationRequested && generation == _generation)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, _hostUrl + SyncRoutes.Events);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                request.Headers.Accept.ParseAdd("text/event-stream");
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                connectCts.CancelAfter(TimeSpan.FromSeconds(10));
                using var response = await _sseHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, connectCts.Token);
                connectCts.CancelAfter(Timeout.InfiniteTimeSpan); // 头已到达：之后由流读取与引擎取消控制
                if (response.StatusCode is HttpStatusCode.Unauthorized)
                {
                    Log.Warning("同步主机要求重新配对，已停止自动重连（{Host}）", _hostUrl);
                    Report(SyncPhase.PairRequired, _lastSyncedAt);
                    return;
                }
                if (response.StatusCode is HttpStatusCode.Forbidden)
                {
                    Log.Warning("同步设备已被主机撤销，已停止自动重连（{Host}）", _hostUrl);
                    Report(SyncPhase.Revoked, _lastSyncedAt);
                    return;
                }
                response.EnsureSuccessStatusCode();

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                string? eventName = null;
                while (!cancellationToken.IsCancellationRequested &&
                       await reader.ReadLineAsync(cancellationToken) is { } line)
                {
                    if (line.StartsWith("event:", StringComparison.Ordinal))
                    {
                        eventName = line[6..].Trim();
                    }
                    else if (line.StartsWith("data:", StringComparison.Ordinal))
                    {
                        var payload = line[5..].Trim();
                        if (JsonSerializer.Deserialize<SseEnvelope>(payload, JsonOptions) is { } envelope)
                        {
                            if (eventName == "ready")
                            {
                                _lastReconnectSeconds = 0;
                                Log.Information("已连接同步主机 {Host}，主机版本 {Revision}", _hostUrl, envelope.Revision);
                            }
                            if (eventName is "ready" or "revision" && envelope.Revision > _revisionCursor)
                                TriggerSync();
                        }
                    }
                    else if (line.Length == 0)
                    {
                        eventName = null;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "与同步主机的连接中断（{Host}），准备重连", _hostUrl);
            }

            if (cancellationToken.IsCancellationRequested) return;
            var elapsed = _clock.GetUtcNow() - startedAt;
            if (elapsed > TimeSpan.FromMinutes(30))
            {
                Log.Information("同步重连已超过 30 分钟，停止后台重连（{Host}）", _hostUrl);
                Report(SyncPhase.Offline, _lastSyncedAt);
                return;
            }
            var delay = elapsed < TimeSpan.FromMinutes(5) ? TimeSpan.FromSeconds(2)
                : elapsed < TimeSpan.FromMinutes(15) ? TimeSpan.FromSeconds(60)
                : TimeSpan.FromSeconds(120);
            var seconds = (int)delay.TotalSeconds;
            if (_lastReconnectSeconds != seconds)
            {
                _lastReconnectSeconds = seconds;
                Log.Information("同步重连间隔调整为 {Seconds} 秒", seconds);
            }
            else
            {
                Log.Debug("按 {Seconds} 秒间隔重试连接同步主机", seconds);
            }
            try
            {
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task HeartbeatAsync(int generation)
    {
        if (generation != _generation || _hostUrl is null || _token is null) return;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _hostUrl + SyncRoutes.Heartbeat);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            using var response = await _http.SendAsync(request);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return;
            response.EnsureSuccessStatusCode();
            var heartbeat = await response.Content.ReadFromJsonAsync<HeartbeatResponse>(JsonOptions);
            if (heartbeat is null) return;
            if (!string.Equals(heartbeat.StoreId, _storeId, StringComparison.OrdinalIgnoreCase))
            {
                ResetClientSpace();
                TriggerSync();
                return;
            }
            if (heartbeat.Revision > _revisionCursor) TriggerSync();
        }
        catch
        {
            // 心跳失败不阻塞 SSE；状态由对账与 SSE 重连驱动
        }
    }

    private void Report(SyncPhase phase, DateTimeOffset? lastSynced) =>
        _options.StatusChanged?.Invoke(new SyncStatus(
            phase,
            IsSyncing: phase == SyncPhase.Syncing,
            LastSyncedAt: lastSynced,
            HostName: _hostUrl));

    private void LoadState()
    {
        try
        {
            if (!File.Exists(_statePath)) return;
            var state = JsonSerializer.Deserialize<ClientState>(File.ReadAllText(_statePath), JsonOptions);
            if (state is null) return;
            _storeId = state.StoreId;
            _revisionCursor = state.Cursor;
            _snapshot = state.Snapshot ?? [];
            _hasSnapshot = state.Snapshot is not null;
            _lastSyncedAt = state.LastSyncedAt;
            _hostName = state.HostName;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "同步客户端状态文件损坏，按首次连接处理");
        }
    }

    private void PersistState()
    {
        lock (_stateGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
                var tmp = _statePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(
                    new ClientState(_storeId, _revisionCursor, _snapshot, _lastSyncedAt, _hostName), JsonOptions));
                File.Move(tmp, _statePath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "同步客户端状态写入失败");
            }
        }
    }

    private sealed record ClientState(
        string? StoreId,
        long Cursor,
        Dictionary<string, long>? Snapshot,
        DateTimeOffset? LastSyncedAt,
        string? HostName);

    private sealed class SyncAuthException(SyncPhase phase) : Exception
    {
        public SyncPhase Phase { get; } = phase;
    }
}

/// <summary>客户端配对流程（§6.2）：challenge → HMAC 证明 → confirm 换 Token。</summary>
public static class PairingClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<PairConfirmResponse> PairAsync(
        string hostUrl, string deviceId, string deviceName, string pin, CancellationToken cancellationToken = default)
    {
        using var http = SyncHttp.Create(TimeSpan.FromSeconds(10));
        var baseUrl = hostUrl.TrimEnd('/');

        var challengeResponse = await http.PostAsJsonAsync(baseUrl + SyncRoutes.PairChallenge,
            new PairChallengeRequest(deviceId, deviceName), JsonOptions, cancellationToken);
        if (challengeResponse.StatusCode is HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException("配对尝试过多，请稍后再试");
        challengeResponse.EnsureSuccessStatusCode();
        var challenge = await challengeResponse.Content.ReadFromJsonAsync<PairChallengeResponse>(JsonOptions, cancellationToken)
                        ?? throw new InvalidOperationException("主机未返回配对挑战");
        if (challenge.ProtocolVersion != SyncProtocol.Version)
            throw new InvalidOperationException("主机协议版本不兼容，请升级软件");

        var clientNonce = PairingProof.NewNonce();
        var proof = PairingProof.Compute(pin, challenge.ChallengeId, challenge.ServerNonce, deviceId, clientNonce);
        var confirm = await http.PostAsJsonAsync(baseUrl + SyncRoutes.PairConfirm,
            new PairConfirmRequest(challenge.ChallengeId, deviceId, deviceName, clientNonce, proof),
            JsonOptions, cancellationToken);
        if (confirm.StatusCode is HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException("配对尝试过多，请稍后再试");
        if (!confirm.IsSuccessStatusCode)
            throw new InvalidOperationException("配对码不正确或已过期");
        return await confirm.Content.ReadFromJsonAsync<PairConfirmResponse>(JsonOptions, cancellationToken)
               ?? throw new InvalidOperationException("主机未返回配对结果");
    }
}