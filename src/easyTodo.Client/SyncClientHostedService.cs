using easyTodo.Core.Sync;
using Microsoft.Extensions.Hosting;

namespace easyTodo.Client;

/// <summary>
/// 骨架占位：同步客户端引擎（60s 心跳 / 增量对账 / notify 监听）在第 12 章实现。
/// </summary>
internal sealed class SyncClientHostedService(SyncOptions options) : IHostedService
{
    private readonly SyncOptions _options = options;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
