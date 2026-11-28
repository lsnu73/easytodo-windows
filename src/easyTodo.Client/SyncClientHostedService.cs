using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Sync;
using Microsoft.Extensions.Hosting;

namespace easyTodo.Client;

/// <summary>
/// 同步客户端引擎（开发文档 12.6）：三条即时触发路径 + 60s 心跳保底。
/// ① 本地变更（TasksChangedMessage → SyncTrigger 防抖）② 网络恢复对账 ③ 主机 notify（本地 HttpListener 监听，12.6-③）。
/// 离线静默重试：5s/15s/60s 封顶退避；游标与上传快照本地保存（sync-state.json，不进同步）。
/// 增量上传：与快照比对 UpdatedAt 变化的任务（新建/修改/墓碑都会刷新 UpdatedAt）；快照缺失 → 全量（宁多勿漏）。
/// </summary>
internal sealed class SyncClientHostedService : IHostedService
{
    private readonly SyncOptions _options;
    private readonly TimeProvider _clock;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly string _statePath;
    private Timer? _heartbeat;
    private HttpListener? _notifyListener;
    private long _cursor;
    private Dictionary<string, long> _snapshot = []; // taskId → 上次成功上传时的 UpdatedAt.UtcTicks
    private bool _snapshotLoaded;
    private int _syncing;
    private int _dirty;
    private int _backoffSeconds;
    private bool _wasOffline = true;
    private SyncTrigger? _trigger;

    /// <summary>notify 监听端口（主机经连接来源 IP + 此端口回推，12.6-③）。</summary>
    public const int NotifyPort = 58081;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public SyncClientHostedService(SyncOptions options, TimeProvider? clock = null)
    {
        _options = options;
        _clock = clock ?? TimeProvider.System;
        _statePath = options.ClientStatePath;
        LoadState();
        // 变更触发经 SyncTrigger 防抖（12.6-①）：
        var trigger = new SyncTrigger();
        trigger.SyncRequested += () => TriggerSync();
        _trigger = trigger;
        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.Equals(_options.Role, "host", StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask; // 主机自身不经客户端同步（单进程即权威）
        if (_options.StoreFactory is null)
            return Task.CompletedTask; // 存储工厂未注入 → 空转

        StartNotifyListener();

        // 启动即对账一次（补齐离线欠账），随后心跳保底
        _ = Task.Run(() => SyncOnceAsync(), cancellationToken);
        _heartbeat = new Timer(_ => _ = HeartbeatAsync(), null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _heartbeat?.Dispose();
        try
        {
            _notifyListener?.Stop();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>主机 notify 监听（12.6-③）：收到 revision 前进通知 → 立即对账。监听失败静默 → 心跳保底收敛。</summary>
    private void StartNotifyListener()
    {
        try
        {
            _notifyListener = new HttpListener();
            _notifyListener.Prefixes.Add($"http://+:{NotifyPort}/api/v1/notify/");
            _notifyListener.Start();
            _ = Task.Run(async () =>
            {
                while (_notifyListener is { IsListening: true } listener)
                {
                    try
                    {
                        var ctx = await listener.GetContextAsync();
                        using var resp = ctx.Response;
                        await ctx.Request.InputStream.CopyToAsync(Stream.Null);
                        TriggerSync();
                    }
                    catch (HttpListenerException)
                    {
                        break;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                }
            });
        }
        catch (Exception)
        {
            _notifyListener = null; // 端口被占/权限不足 → 只靠心跳与即时触发
        }
    }

    private void OnNetworkAvailabilityChanged(object? sender, System.Net.NetworkInformation.NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable && _wasOffline)
        {
            // 网络恢复 → 立即对账，不等下一个心跳（12.6-②）
            _wasOffline = false;
            TriggerSync();
        }
        else if (!e.IsAvailable)
        {
            _wasOffline = true;
        }
    }

    /// <summary>本地变更触发入口（UI 写防抖已在 DetailViewModel 500ms 合并；SyncTrigger 防抖合并连续变更）。</summary>
    private void TriggerSync()
    {
        if (string.Equals(_options.Role, "host", StringComparison.OrdinalIgnoreCase)) return;
        _ = SyncOnceAsync();
    }

    private async Task HeartbeatAsync()
    {
        try
        {
            var health = await _http.GetFromJsonAsync<HealthResponse>(_options.HostUrl!.TrimEnd('/') + SyncRoutes.Health, JsonOptions);
            _wasOffline = false;
            _backoffSeconds = 0;
            if (health is { } h && h.Revision > _cursor)
                await SyncOnceAsync();
        }
        catch (Exception)
        {
            _wasOffline = true; // 主机不可达 → 静默转离线，状态栏提示未接 UI
        }
    }

    /// <summary>带 Bearer 配对令牌（12.2-3；骨架期 token 可空 = 不带）。</summary>
    private void ApplyAuth(HttpRequestMessage request)
    {
        if (!string.IsNullOrEmpty(_options.Token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.Token);
    }

    /// <summary>
    /// 双向同步单入口：上传本地任务 → 主机裁决 → 应用拉回变更与游标。
    /// sync 进行中再来变更 → 标 dirty，会话结束补发一次（不并发多个 sync 会话，12.6-①）。
    /// </summary>
    private async Task SyncOnceAsync()
    {
        if (Interlocked.CompareExchange(ref _syncing, 1, 0) != 0)
        {
            Volatile.Write(ref _dirty, 1);
            return;
        }
        ReportStatus(true, null, null);
        var statusReported = false;
        try
        {
            do
            {
                Interlocked.Exchange(ref _dirty, 0);
                var store = _options.StoreFactory?.Invoke();
                if (store is null) return;

                var tasks = await store.LoadAllAsync();
                // 增量上传（12.6-①）：与快照比对 UpdatedAt；快照未加载（首次）→ 全量，宁多勿漏
                var changes = _snapshotLoaded
                    ? tasks.Where(t =>
                          !_snapshot.TryGetValue(t.Id.ToString(), out var ticks) ||
                          ticks != t.UpdatedAt.UtcTicks).ToList()
                    : tasks;

                var request = new HttpRequestMessage(HttpMethod.Post, _options.HostUrl!.TrimEnd('/') + SyncRoutes.Sync)
                {
                    // 手工序列化（JsonContent.Create 泛型重载在此 TFM 下解析歧义）
                    Content = new StringContent(JsonSerializer.Serialize(new SyncRequest(_options.DeviceId, _cursor, changes, NotifyPort), JsonOptions),
                        System.Text.Encoding.UTF8, "application/json"),
                };
                ApplyAuth(request);
                var response = await _http.SendAsync(request);
                response.EnsureSuccessStatusCode();
                var result = await response.Content.ReadFromJsonAsync<SyncResponse>(JsonOptions);
                if (result is null) return;

                // 应用拉回变更（本地 LWW 裁决，避免旧数据覆盖本地新改动）
                var localTasks = await store.LoadAllAsync();
                var merged = localTasks.ToList();
                foreach (var incoming in result.Changes)
                {
                    var idx = merged.FindIndex(t => t.Id == incoming.Id);
                    if (idx < 0)
                        merged.Add(incoming);
                    else if (LastWriteWinsResolver.Compare(merged[idx], incoming) == LastWriteWinsResolver.Outcome.IncomingWins)
                        merged[idx] = incoming;
                }
                if (result.Changes.Count > 0)
                    await store.SaveAsync(merged);

                _cursor = result.Cursor;
                _snapshot = localTasks.ToDictionary(t => t.Id.ToString(), t => t.UpdatedAt.UtcTicks);
                _snapshotLoaded = true;
                SaveState();
                _backoffSeconds = 0;
            } while (Volatile.Read(ref _dirty) != 0);
            ReportStatus(false, _clock.GetUtcNow(), true);
            statusReported = true;
        }
        catch (Exception)
        {
            // 即时 sync 失败 → 静默转离线，按退避重试（5s/15s/60s 封顶），不弹错打扰（12.6）
            ReportStatus(false, null, false);
            statusReported = true;
            _backoffSeconds = _backoffSeconds == 0 ? 5 : Math.Min(_backoffSeconds * 3, 60);
            _ = Task.Delay(TimeSpan.FromSeconds(_backoffSeconds)).ContinueWith(_ => SyncOnceAsync());
        }
        finally
        {
            if (!statusReported) ReportStatus(false, null, false);
            Interlocked.Exchange(ref _syncing, 0);
            if (Volatile.Read(ref _dirty) != 0) _ = SyncOnceAsync();
        }
    }

    private void ReportStatus(bool isSyncing, DateTimeOffset? lastSyncedAt, bool? succeeded) =>
        _options.StatusChanged?.Invoke(new SyncStatus(isSyncing, lastSyncedAt, succeeded));

    private void LoadState()
    {
        try
        {
            if (!File.Exists(_statePath)) return;
            var json = File.ReadAllText(_statePath);
            var state = JsonSerializer.Deserialize<SyncState>(json, JsonOptions);
            if (state is { } s)
            {
                _cursor = s.Cursor;
                _snapshot = s.Snapshot ?? [];
                _snapshotLoaded = s.Snapshot is not null;
            }
        }
        catch (JsonException)
        {
            // 收敛：坏文件按 0 游标启动
        }
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            var tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new SyncState(_cursor, _snapshot), JsonOptions));
            File.Move(tmp, _statePath, overwrite: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed record SyncState(long Cursor, Dictionary<string, long>? Snapshot);
}
