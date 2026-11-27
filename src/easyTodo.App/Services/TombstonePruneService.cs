using easyTodo.Core.Abstractions;
using Microsoft.Extensions.Hosting;
using Serilog;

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
            try
            {
                var removed = await _service.PruneTombstonesAsync(Retention, cancellationToken);
                if (removed > 0)
                    Log.Information("启动清理过期墓碑完成，数量 {Count}，保留期 {RetentionDays} 天", removed, Retention.TotalDays);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Log.Error(ex, "启动清理过期墓碑失败");
            }
        }, cancellationToken);
        _timer = new Timer(_ => _ = PruneAsync(), null, Interval, Interval);
        return Task.CompletedTask;
    }

    private async Task PruneAsync()
    {
        try
        {
            var removed = await _service.PruneTombstonesAsync(Retention);
            if (removed > 0)
                Log.Information("定期清理过期墓碑完成，数量 {Count}，保留期 {RetentionDays} 天", removed, Retention.TotalDays);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "定期清理过期墓碑失败");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _timer?.Dispose();
        return Task.CompletedTask;
    }
}
