using System.Net.NetworkInformation;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core.Sync;
using easyTodo.Sync.Client;

namespace easyTodo.App.Infrastructure.Sync;

/// <summary>
/// App 适配（开发文档 §13.3）：把业务变更广播与网络恢复转发给同步客户端；
/// 30 秒防抖与 dirty 补发都在 easyTodo.Sync 内部。
/// </summary>
public sealed class SyncClientBridge : IDisposable
{
    private readonly SyncClientHostedService _client;

    public SyncClientBridge(SyncClientHostedService client)
    {
        _client = client;
        WeakReferenceMessenger.Default.Register<SyncClientBridge, TasksChangedMessage>(
            this, (bridge, _) => bridge._client.NotifyLocalChanged());
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) _client.OnNetworkAvailable();
    }

    public void Dispose()
    {
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
    }
}