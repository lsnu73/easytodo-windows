using easyTodo.Core.Abstractions;
using Microsoft.Extensions.Hosting;

namespace easyTodo.App.Services;

/// <summary>
/// 墓碑物理清理托管服务（开发文档 12.5，?8/?12）：启动时 + 每 24h 调 TodoService.PruneTombstonesAsync(30 天)。
/// 全设备保留期一致（30 天），清理时墓碑早已全网可见，物理删除不影响收敛。
/// </summary>
public sealed class TombstonePruneService : IHostedService
{
    private readonly ITodoService _service;
    private Timer? _timer;

    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    public TombstonePruneService(ITodoService service) => _service = service;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _ = Task.Run(async () =>
        {
            var removed = await _service.PruneTombstonesAsync(Retention, cancellationToken);
            if (removed > 0)
                Console.WriteLine($"[easyTodo][maintain] 清理 {removed} 条过期墓碑（30 天）");
        }, cancellationToken);
        _timer = new Timer(_ => _ = _service.PruneTombstonesAsync(Retention), null, Interval, Interval);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _timer?.Dispose();
        return Task.CompletedTask;
    }
}
