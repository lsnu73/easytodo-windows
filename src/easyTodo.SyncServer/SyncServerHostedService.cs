using easyTodo.Core.Sync;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace easyTodo.SyncServer;

/// <summary>
/// 骨架占位：Kestrel 托管（仅主机角色时启动，绑局域网网卡）在第 12 章实现。
/// </summary>
internal sealed class SyncServerHostedService(SyncOptions options) : IHostedService
{
    private readonly SyncOptions _options = options;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
