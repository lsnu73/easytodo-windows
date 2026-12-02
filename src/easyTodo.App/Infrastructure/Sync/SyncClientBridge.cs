using System.Net.NetworkInformation;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.App.Services;
using easyTodo.Core.Sync;
using easyTodo.Sync.Client;
using easyTodo.Sync.Contracts;
using easyTodo.Sync.Server;
using Serilog;

namespace easyTodo.App.Infrastructure.Sync;

/// <summary>
/// App 适配（开发文档 §13.3）：把业务变更广播与网络恢复转发给同步模块。
/// 本地变更统一 30 秒防抖：客户端合并上传；主机在窗口结束后推进 revision 并广播。
/// </summary>
public sealed class SyncClientBridge : IDisposable
{
    private readonly SyncClientHostedService _client;
    private readonly SyncServerHostedService _server;
    private readonly SettingsStore _settings;
    private CancellationTokenSource? _hostDebounce;

    public SyncClientBridge(SyncClientHostedService client, SyncServerHostedService server, SettingsStore settings)
    {
        _client = client;
        _server = server;
        _settings = settings;
        WeakReferenceMessenger.Default.Register<SyncClientBridge, TasksChangedMessage>(
            this, (bridge, message) =>
            {
                if (!message.FromSync) bridge.OnLocalChanged();
            });
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
    }

    private void OnLocalChanged()
    {
        if (string.Equals(_settings.Settings.Role, "host", StringComparison.OrdinalIgnoreCase))
        {
            _hostDebounce?.Cancel();
            _hostDebounce = new CancellationTokenSource();
            var token = _hostDebounce.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(SyncProtocol.LocalChangeDebounceSeconds), token);
                    await _server.PushHostLocalChangesAsync();
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "主机本地变更推送失败");
                }
            });
            return;
        }
        _client.NotifyLocalChanged();
    }

    /// <summary>手动同步：取消防抖并立即推送主机本地变更；返回是否产生了新版本。</summary>
    public async Task<bool> FlushHostLocalChangesAsync()
    {
        if (!string.Equals(_settings.Settings.Role, "host", StringComparison.OrdinalIgnoreCase)) return false;
        _hostDebounce?.Cancel();
        return await _server.PushHostLocalChangesAsync();
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) _client.OnNetworkAvailable();
    }

    public void Dispose()
    {
        _hostDebounce?.Cancel();
        _hostDebounce?.Dispose();
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
    }
}