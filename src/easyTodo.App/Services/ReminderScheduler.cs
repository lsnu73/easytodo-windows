using Microsoft.Extensions.Hosting;

namespace easyTodo.App.Services;

/// <summary>
/// 骨架占位：提醒调度器（每 30–60s 扫描 ReminderAt 到期任务 + 启动补偿扫描）在开发文档 10.1 实现。
/// </summary>
public sealed class ReminderScheduler : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
