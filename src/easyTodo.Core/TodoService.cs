using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using easyTodo.Core.Scheduling;
using easyTodo.Core.Sync;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core;

/// <summary>
/// 任务服务（开发文档 5.1）。数据驻内存缓存，写路径全量落盘；所有写操作串行（SemaphoreSlim）。
/// </summary>
public sealed class TodoService : ITodoService
{
    private readonly ITodoStore _store;
    private readonly TimeProvider _clock;
    private readonly string _deviceId;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<TodoTask> _tasks = [];
    private bool _loaded;

    public TodoService(ITodoStore store, TimeProvider? clock = null, string? deviceId = null, HolidayCalendar? calendar = null)
    {
        _store = store;
        _clock = clock ?? TimeProvider.System;
        _deviceId = deviceId ?? Environment.MachineName;
        _calendar = calendar ?? HolidayCalendar.Builtin;
    }

    public string DeviceId => _deviceId;

    /// <summary>节假日日历只读访问：视图层（日历虚拟展开/角标）与完成滚动共用同一实例（含官方 API 拉取数据）。</summary>
    public HolidayCalendar Calendar => _calendar;

    private async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (_loaded) return;
        _tasks = [.. await _store.LoadAllAsync(ct)];
        _loaded = true;
    }

    private DateTimeOffset Now => _clock.GetLocalNow();

    private async Task PersistAsync(CancellationToken ct)
    {
        await _store.SaveAsync(_tasks, ct);
        WeakReferenceMessenger.Default.Send(new TasksChangedMessage());
    }

    public async Task<TodoTask> AddAsync(string title, DateTimeOffset? dueAt, Guid? parentId = null, TaskKind kind = TaskKind.Link, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            if (parentId is not null)
                EnsureParentValid(_tasks, null, parentId);

            var task = new TodoTask
            {
                Id = Guid.NewGuid(),
                Title = string.IsNullOrWhiteSpace(title) ? "（无标题）" : title.Trim(),
                ParentTaskId = parentId,
                Kind = kind,
                DueAt = dueAt,
                Reminder = dueAt is null ? null : new ReminderRule(ReminderMode.OnTime),
                Status = TaskStatus.Active,
                UpdatedAt = Now,
                DeviceId = _deviceId,
            };
            task.ReminderAt = ReminderCalculator.ComputeReminderAt(task);
            _tasks.Insert(0, task); // 新任务置顶（交互模型 addTask unshift 行为）
            await PersistAsync(ct);
            return task;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpdateAsync(Guid id, Action<TodoTask> mutate, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var task = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在：{id}");
            mutate(task);

            if (task.ParentTaskId is not null)
                EnsureParentValid(_tasks, task.Id, task.ParentTaskId);

            task.ReminderAt = ReminderCalculator.ComputeReminderAt(task);
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetParentAsync(Guid id, Guid? parentId, TaskKind kind = TaskKind.Link, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            EnsureParentValid(_tasks, id, parentId);

            var task = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在：{id}");
            task.ParentTaskId = parentId;
            task.Kind = kind;
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CompleteAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var task = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在：{id}");

            if (task.Recurrence != RecurrenceRule.None && task.DeletedAt is null)
            {
                // 滚动实例：完成 → 推导下一次，保持 Active（开发文档 10.4）
                var baseTime = task.StartAt ?? task.DueAt ?? Now;
                await EnsureRecurrenceYearAsync(task.Recurrence, baseTime, ct);
                var next = RecurrenceCalculator.NextOccurrence(baseTime, task.Recurrence, _calendar);
                if (next is not null)
                {
                    task.StartAt = task.StartAt is null ? null : next;
                    task.DueAt = task.DueAt is null ? null : next;
                    task.ReminderAt = ReminderCalculator.ComputeReminderAt(task);
                    task.UpdatedAt = Now;
                    task.DeviceId = _deviceId;
                    await PersistAsync(ct);
                    return;
                }
                // ? 推导失败（如超 400 天上限）→ 停止重复，任务完成不再滚动
            }

            task.Status = TaskStatus.Completed;
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>仅删除当前这一条重复实例（滚动模型）：DueAt/StartAt 推进到下一次发生时刻，
    /// 任务保留继续重复、Status 不变。任务不存在/已删除/非重复/推导不出下一次 → false（调用方回退整条删除）。</summary>
    public async Task<bool> SkipOccurrenceAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task is null || task.DeletedAt is not null || task.Recurrence == RecurrenceRule.None)
                return false;

            // 滚动实例：跳过本次 → 推进到下一次，规则与状态均不动（写法同 CompleteAsync）
            var baseTime = task.StartAt ?? task.DueAt ?? Now;
            await EnsureRecurrenceYearAsync(task.Recurrence, baseTime, ct);
            var next = RecurrenceCalculator.NextOccurrence(baseTime, task.Recurrence, _calendar);
            if (next is null) return false;

            task.StartAt = task.StartAt is null ? null : next;
            task.DueAt = task.DueAt is null ? null : next;
            task.ReminderAt = ReminderCalculator.ComputeReminderAt(task);
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>删除未来所有的代办（滚动模型）：保留当前这一条实例，终止重复（Recurrence = None），
    /// 其余字段不动；ReminderAt 按终止后的规则重算。</summary>
    public async Task StopRecurrenceAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var task = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在：{id}");
            task.Recurrence = RecurrenceRule.None;
            task.ReminderAt = ReminderCalculator.ComputeReminderAt(task);
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var task = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在：{id}");
            var now = Now;

            // 递归级联墓碑（开发文档 7.1）
            task.DeletedAt = now;
            task.UpdatedAt = now;
            task.DeviceId = _deviceId;
            foreach (var descId in TaskRelationValidator.CascadeDescendants(_tasks, id))
            {
                var desc = _tasks.FirstOrDefault(t => t.Id == descId);
                if (desc is not null)
                {
                    desc.DeletedAt = now;
                    desc.UpdatedAt = now;
                    desc.DeviceId = _deviceId;
                }
            }

            await PersistAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RestoreAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var task = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在：{id}");
            task.DeletedAt = null;
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<TodoTask> Query(TaskViewFilter filter)
    {
        EnsureLoadedSync();
        var today = DateOnly.FromDateTime(Now.LocalDateTime);
        var tomorrow = today.AddDays(1);

        return filter switch
        {
            // 今天 = 当日到期的活动任务 + 归属今天的已完成任务（未定时/今天到期/未来到期提前完成）；
            // 截止日在过去的已完成任务归属该历史日（当日纸），不进今天
            TaskViewFilter.Today => Live().Where(t =>
                (t.Status == TaskStatus.Active && t.DueAt is { } d && InDay(d, today)) ||
                (t.Status == TaskStatus.Completed &&
                 (t.DueAt is null || DateOnly.FromDateTime(t.DueAt.Value.LocalDateTime) >= today))).ToList(),
            TaskViewFilter.Tomorrow => Live().Where(t => t.Status == TaskStatus.Active && t.DueAt is not null && InDay(t.DueAt.Value, tomorrow)).ToList(),
            TaskViewFilter.Next7Days => Live()
                .Where(t => t.Status == TaskStatus.Active && t.DueAt is not null &&
                            InRange(t.DueAt.Value, today, today.AddDays(7)))
                .OrderBy(t => t.DueAt).ToList(),
            TaskViewFilter.Undated => Live().Where(t => t.Status == TaskStatus.Active && t.DueAt is null).ToList(),
            TaskViewFilter.Deleted => _tasks.Where(t => t.DeletedAt is not null).ToList(),
            TaskViewFilter.All => Live().ToList(),
            _ => [],
        };
    }

    /// <summary>30 天墓碑物理清理（开发文档 12.5）：DeletedAt 早于保留期的任务从本地库物理移除。
    /// 全设备保留期一致，清理时墓碑早已全网可见；主机 revision 游标窗口已过，不会重发。</summary>
    public async Task<int> PruneTombstonesAsync(TimeSpan retention, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var cutoff = Now - retention;
            var before = _tasks.Count;
            _tasks.RemoveAll(t => t.DeletedAt is { } d && d < cutoff);
            var removed = before - _tasks.Count;
            if (removed > 0) await PersistAsync(ct);
            return removed;
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<TodoTask> All()
    {
        EnsureLoadedSync();
        return [.. _tasks];
    }

    /// <summary>同步兜底加载：Query/All 在未初始化时直接读盘（本地文件 IO，可接受；启动时仍建议先走异步预热）。</summary>
    private void EnsureLoadedSync()
    {
        if (_loaded) return;
        _tasks = [.. _store.LoadAll()]; // 同步读取：UI 线程禁止 GetResult 等待异步 IO（死锁，见 lore pitfalls）
        _loaded = true;
    }

    // ===== 内部 =====

    /// <summary>节假日日历：默认内置 2026/2027 官方数据，可注入自定义实例（App 层读用户 holidays.json 覆盖）。</summary>
    private readonly HolidayCalendar _calendar;

    /// <summary>重复推进前的官方节假日预热（任务6）：仅 WorkdaysOnly/HolidaysOnly 且该年完全无数据
    /// （无内置/用户配置兜底）时拉 API，避免离线时每次完成都白等 10 秒超时。</summary>
    private async Task EnsureRecurrenceYearAsync(RecurrenceRule rule, DateTimeOffset baseTime, CancellationToken ct)
    {
        if (rule is not (RecurrenceRule.WorkdaysOnly or RecurrenceRule.HolidaysOnly)) return;
        var year = baseTime.LocalDateTime.Year;
        if (_calendar.GetYear(year) is not null) return;
        await _calendar.EnsureYearAsync(year, ct);
    }

    private IEnumerable<TodoTask> Live() => _tasks.Where(t => t.DeletedAt is null);

    private static bool InDay(DateTimeOffset t, DateOnly day) =>
        DateOnly.FromDateTime(t.LocalDateTime) == day;

    private static bool InRange(DateTimeOffset t, DateOnly start, DateOnly end)
    {
        var d = DateOnly.FromDateTime(t.LocalDateTime);
        return d >= start && d < end;
    }

    private static void EnsureParentValid(List<TodoTask> tasks, Guid? childId, Guid? parentId)
    {
        var error = TaskRelationValidator.ValidateSetParent(tasks, childId ?? Guid.Empty, parentId);
        if (error == TaskRelationValidator.SetParentError.None) return;

        var message = error switch
        {
            TaskRelationValidator.SetParentError.SelfReference => "不能把任务连向自己",
            TaskRelationValidator.SetParentError.ParentMissing => "父任务不存在",
            TaskRelationValidator.SetParentError.ParentDeleted => "父任务已删除",
            TaskRelationValidator.SetParentError.Cycle => "会形成循环关系",
            _ => "关系非法",
        };
        throw new InvalidOperationException(message);
    }
}
