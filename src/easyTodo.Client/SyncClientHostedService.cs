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
/// ① 本地变更（TasksChangedMessage → SyncTrigger 防抖）② 网络恢复对账 ③ 主机 notify（? 未监听，靠心跳收敛）。
/// 离线静默重试：5s/15s/60s 封顶退避；游标本地保存（sync-state.json，不进同步）。
/// </summary>
internal sealed class SyncClientHostedService : IHostedService, CommunityToolkit.Mvvm.Messaging.IRecipient<TasksChangedMessage>
{
    private readonly SyncOptions _options;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly string _statePath;
    private Timer? _heartbeat;
    private long _cursor;
    private bool _syncing;
    private bool _dirty;
    private int _backoffSeconds;
    private bool _wasOffline = true;
    private SyncTrigger? _trigger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public SyncClientHostedService(SyncOptions options)
    {
        _options = options;
        _statePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "data", "sync-state.json");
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
            return Task.CompletedTask; // ? 存储工厂未注入 → 空转（见已知限制）

        // 启动即对账一次（补齐离线欠账），随后心跳保底
        _ = Task.Run(() => SyncOnceAsync(), cancellationToken);
        _heartbeat = new Timer(_ => _ = HeartbeatAsync(), null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _heartbeat?.Dispose();
        return Task.CompletedTask;
    }

    public void Receive(TasksChangedMessage message) => TriggerSync();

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

    /// <summary>本地变更触发入口（? UI 写防抖已在 DetailViewModel 500ms 合并；SyncTrigger 防抖待接入）。</summary>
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
            _wasOffline = true; // 主机不可达 → 静默转离线，状态栏提示 ?（未接 UI）
        }
    }

    /// <summary>
    /// 双向同步单入口：上传本地任务 → 主机裁决 → 应用拉回变更与游标。
    /// sync 进行中再来变更 → 标 dirty，会话结束补发一次（不并发多个 sync 会话，12.6-①）。
    /// </summary>
    private async Task SyncOnceAsync()
    {
        if (_syncing)
        {
            _dirty = true;
            return;
        }
        _syncing = true;
        try
        {
            do
            {
                _dirty = false;
                var store = _options.StoreFactory?.Invoke();
                if (store is null) return;

                var tasks = await store.LoadAllAsync();
                // ? 骨架期全量上传（宁多勿漏，主机 LWW 兜底）；增量判定（Revision>cursor 过滤）待客户端写路径接入后启用
                var changes = tasks;

                var request = new SyncRequest(_options.DeviceId, _cursor, changes);
                var response = await _http.PostAsJsonAsync(_options.HostUrl!.TrimEnd('/') + SyncRoutes.Sync, request, JsonOptions);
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
                SaveState();
                _backoffSeconds = 0;
            } while (_dirty);
        }
        catch (Exception)
        {
            // 即时 sync 失败 → 静默转离线，按退避重试（5s/15s/60s 封顶），不弹错打扰（12.6）
            _backoffSeconds = _backoffSeconds == 0 ? 5 : Math.Min(_backoffSeconds * 3, 60);
            _ = Task.Delay(TimeSpan.FromSeconds(_backoffSeconds)).ContinueWith(_ => SyncOnceAsync());
        }
        finally
        {
            _syncing = false;
        }
    }

    private void LoadState()
    {
        try
        {
            if (!File.Exists(_statePath)) return;
            var json = File.ReadAllText(_statePath);
            var state = JsonSerializer.Deserialize<SyncState>(json);
            if (state is not null) _cursor = state.Cursor;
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
            File.WriteAllText(tmp, JsonSerializer.Serialize(new SyncState(_cursor)));
            File.Move(tmp, _statePath, overwrite: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed record SyncState(long Cursor);
}
