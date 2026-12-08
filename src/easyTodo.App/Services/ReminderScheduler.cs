using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Timer = System.Threading.Timer;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using easyTodo.Core;
using easyTodo.Core.Models;
using Serilog;

namespace easyTodo.App.Services;

/// <summary>
/// 提醒调度器（开发文档 10.1）：每 30–60s 扫描到期任务，触发去重落本地 reminder-state.json（不进同步）。
/// 启动补偿：启动时补弹"到期但未触发"的欠账；超过 24h 的陈旧提醒只记日志不弹（防骚扰）。
/// </summary>
public sealed class ReminderScheduler : IHostedService
{
    private readonly TodoService _service;
    private readonly string _statePath;
    private readonly TimeProvider _clock;
    private Timer? _timer;
    private readonly object _gate = new();
    private HashSet<string> _fired = [];

    /// <summary>到期提醒事件（UI 层订阅并弹窗；回调在工作线程，需自行切 UI 线程）。</summary>
    public event Action<TodoTask>? ReminderDue;

    /// <summary>启动补偿扫描发现应用未运行时已到期的提醒；UI 只写入通知中心，不再弹桌面提醒。</summary>
    public event Action<TodoTask>? ReminderMissed;

    /// <summary>活动任务超过截止时间仍未完成；通知服务按任务与截止时间去重。</summary>
    public event Action<TodoTask>? TaskOverdue;

    /// <summary>本轮扫描失败；UI 层发布可重扫的通知。</summary>
    public event Action<string>? ScanFailed;

    public ReminderScheduler(TodoService service, string? statePath = null, TimeProvider? clock = null)
    {
        _service = service;
        _statePath = statePath
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "data", "reminder-state.json");
        _clock = clock ?? TimeProvider.System;
        LoadState();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Log.Information("提醒调度启动，扫描间隔 45 秒");
        // 立即做一次启动补偿扫描，再进入周期 tick
        _ = Task.Run(() => ScanAsync(startup: true), cancellationToken);
        _timer = new Timer(_ => _ = ScanAsync(), null, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(45));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _timer?.Dispose();
        _timer = null;
        Log.Information("提醒调度停止");
        return Task.CompletedTask;
    }

    public async Task ScanAsync(bool startup = false)
    {
        try
        {
            var now = _clock.GetLocalNow();
            PruneState(now);
            var due = new List<TodoTask>();
            var overdue = new List<TodoTask>();

            lock (_gate)
            {
                foreach (var task in _service.All())
                {
                    if (task.DeletedAt is not null || task.Status != TaskStatus.Active) continue;
                    if (task.DueAt is { } dueAt && dueAt < now && now - dueAt <= TimeSpan.FromDays(7))
                        overdue.Add(task);
                    if (task.ReminderAt is not { } at || at > now) continue;

                    var key = FireKey(task.Id, at);
                    if (_fired.Contains(key)) continue;

                    // 启动补偿只写入通知中心：保留 7 天与通知记录一致；运行期陈旧提醒仍按 24h 防骚扰
                    var age = now - at;
                    if (ReminderScanPolicy.Classify(age, startup) == ReminderScanAction.Skip)
                    {
                        var limit = startup ? ReminderScanPolicy.StartupWindow : ReminderScanPolicy.RunningWindow;
                        Warn($"陈旧提醒已跳过（超过 {(int)limit.TotalHours}h）：任务 {task.Id}，提醒时刻 {at:yyyy-MM-dd HH:mm}");
                    }
                    else
                    {
                        due.Add(task);
                    }
                    _fired.Add(key);
                }
            }

            SaveState();
            if (due.Count > 0)
            {
                Log.Information("到期提醒已触发，数量 {Count}，启动补偿 {Startup}", due.Count, startup);
                foreach (var task in due)
                {
                    if (startup) ReminderMissed?.Invoke(task);
                    else ReminderDue?.Invoke(task);
                }
            }
            if (overdue.Count > 0)
            {
                Log.Information("过期未完成待办已检查，数量 {Count}", overdue.Count);
                foreach (var task in overdue)
                    TaskOverdue?.Invoke(task);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "提醒扫描异常，调度继续运行");
            ScanFailed?.Invoke("提醒扫描失败，请检查运行日志后重试");
        }
    }

    /// <summary>Toast「延期」/应用内延期入口：ReminderAt += minutes（正常写路径，自然进同步）。</summary>
    public Task SnoozeAsync(Guid id, int minutes) =>
        _service.SnoozeReminderAsync(id, TimeSpan.FromMinutes(minutes));

    private static string FireKey(Guid id, DateTimeOffset at) => $"{id:N}@{at:O}";

    /// <summary>reminder-state 30 天物理清理（开发文档 12.5，?8）：去重键里的提醒时刻早于 30 天前 → 丢弃；
    /// 陈旧提醒超过 24h 本就只记日志不弹，30 天前的键已无去重价值。解析失败的键保留（宁多勿漏）。</summary>
    private void PruneState(DateTimeOffset now)
    {
        var cutoff = now - TimeSpan.FromDays(30);
        _fired = _fired
            .Where(k => DateTimeOffset.TryParse(k[(k.IndexOf('@') + 1)..], CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var at) ? at > cutoff : true)
            .ToHashSet();
    }

    private void LoadState()
    {
        try
        {
            if (!File.Exists(_statePath)) return;
            var json = File.ReadAllText(_statePath);
            var state = JsonSerializer.Deserialize<ReminderState>(json);
            if (state?.Fired is { } fired)
                _fired = [.. fired];
        }
        catch (Exception ex)
        {
            Warn($"reminder-state.json 收敛加载失败（按空状态启动）?：{ex.Message}");
        }
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            var tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new ReminderState(_fired.ToList())));
            File.Move(tmp, _statePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Warn($"reminder-state.json 写入失败?：{ex.Message}");
        }
    }

    private static void Warn(string message) => Log.Warning("提醒调度：{Message}", message);

    private sealed record ReminderState(List<string> Fired);
}
