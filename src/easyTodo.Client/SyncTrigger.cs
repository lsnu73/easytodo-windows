using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core.Sync;

namespace easyTodo.Client;

/// <summary>
/// 即时同步触发器（开发文档 12.6-① / 5.1）：
/// TasksChangedMessage → 30 秒防抖合并 → SyncRequested 事件（客户端立即发起 sync，不等心跳）。
/// sync 会话串行由 SyncClientHostedService 保证；防抖窗口内连续变更合并为一次上传。
/// </summary>
public sealed class SyncTrigger : IDisposable
{
    private CancellationTokenSource? _debounce;
    public event Action? SyncRequested;

    public SyncTrigger()
    {
        WeakReferenceMessenger.Default.Register<SyncTrigger, TasksChangedMessage>(this, (trigger, _) => trigger.OnChanged());
    }

    public int DebounceMilliseconds { get; set; } = 30_000;

    private void OnChanged()
    {
        _debounce?.Cancel();
        _debounce = new CancellationTokenSource();
        var token = _debounce.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(DebounceMilliseconds, token);
                SyncRequested?.Invoke();
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    public void Dispose() => _debounce?.Cancel();
}
