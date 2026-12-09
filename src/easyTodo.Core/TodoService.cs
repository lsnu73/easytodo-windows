using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using easyTodo.Core.Scheduling;
using easyTodo.Core.Sync;
using Serilog;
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

    private async Task PersistAuthoritativeAsync(CancellationToken ct)
    {
        if (_store is IFullTaskStore full) await full.ReplaceAllAsync(_tasks, ct);
        else await _store.SaveAsync(_tasks, ct);
        WeakReferenceMessenger.Default.Send(new TasksChangedMessage());
    }

    public async Task<TodoTask> AddAsync(string title, DateTimeOffset? dueAt, Guid? parentId = null, TaskKind kind = TaskKind.Link, string note = "", CancellationToken ct = default)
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
                Note = note,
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
            Log.Information("任务创建成功，任务 {TaskId}，父任务 {ParentTaskId}", task.Id, task.ParentTaskId);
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
            Log.Information("任务更新成功，任务 {TaskId}", id);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SnoozeReminderAsync(Guid id, TimeSpan delay, CancellationToken ct = default)
    {
        if (delay <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(delay));
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var task = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在: {id}");
            if (task.ReminderAt is not { } reminderAt)
                throw new InvalidOperationException("任务没有可延期的提醒");
            task.ReminderAt = reminderAt.Add(delay);
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
            Log.Information("任务提醒已延期，任务 {TaskId}，延期 {Delay}", id, delay);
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
            Log.Information("任务父级设置成功，任务 {TaskId}，父任务 {ParentTaskId}", id, parentId);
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

            await CompleteCoreAsync(task, ct);
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
            Log.Information("任务完成成功，任务 {TaskId}，状态 {Status}", id, task.Status);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>完成语义核心（CompleteAsync / CompleteWithPrerequisitesAsync 共用）：
    /// 重复任务推导下一实例并回到 Active（滚动，不置 Completed），否则 Status=Completed。
    /// 只改任务本体，LWW 刷新与落盘由调用方负责（批量完成只落盘一次）。</summary>
    /// <returns>true = 已置为 Completed；false = 重复任务滚动后仍 Active</returns>
    private async Task<bool> CompleteCoreAsync(TodoTask task, CancellationToken ct)
    {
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
                return false;
            }
            // ? 推导失败（如超 400 天上限）→ 停止重复，任务完成不再滚动
        }

        task.Status = TaskStatus.Completed;
        return true;
    }

    /// <summary>设置任务的前置要求（DAG，2026-11-21 起不限同父/Kind——画布跨树连线共用此写路径）：
    /// 校验失败抛 InvalidOperationException（风格同 SetParentAsync）；成功后去重保序写入，刷 LWW 字段、落盘、广播（INV-001）。</summary>
    public async Task SetPrerequisitesAsync(Guid id, IReadOnlyList<Guid> prerequisiteIds, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var task = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在：{id}");

            var error = PrerequisiteGraph.ValidateSetPrerequisites(_tasks, id, prerequisiteIds);
            if (error != PrerequisiteGraph.SetPrerequisitesError.None)
                throw new InvalidOperationException(Describe(error));

            task.PrerequisiteIds = prerequisiteIds.Distinct().ToList(); // 去重保序
            task.UpdatedAt = Now;
            task.DeviceId = _deviceId;
            await PersistAsync(ct);
            Log.Information("任务前置要求设置成功，任务 {TaskId}，前置数量 {Count}", id, task.PrerequisiteIds.Count);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>连带完成：完成 id 及其全部前置闭包（前置传递闭包 ∪ 父祖先链，缺失/已删除跳过——墓碑不动；
    /// 逐个按 CompleteAsync 语义，已完成的跳过）。同一锁内批量变更，只落盘广播一次。返回本次置为 Completed 的个数。</summary>
    public async Task<int> CompleteWithPrerequisitesAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            if (_tasks.All(t => t.Id != id)) throw new KeyNotFoundException($"任务不存在：{id}");

            var byId = PrerequisiteGraph.Index(_tasks);
            var closure = PrerequisiteGraph.TransitivePrerequisites(_tasks, id)
                .Concat(PrerequisiteGraph.AncestorIds(_tasks, id))
                .Append(id)
                .Distinct()
                .ToList();

            var completedCount = 0;
            foreach (var closureId in closure)
            {
                if (!byId.TryGetValue(closureId, out var task)) continue;
                if (task.DeletedAt is not null || task.Status == TaskStatus.Completed) continue; // 已完成/墓碑跳过
                if (await CompleteCoreAsync(task, ct)) completedCount++;
                task.UpdatedAt = Now;
                task.DeviceId = _deviceId;
            }

            await PersistAsync(ct);
            Log.Information("任务及前置连带完成成功，任务 {TaskId}，完成数量 {Count}", id, completedCount);
            return completedCount;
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
            Log.Information("重复任务本次实例已跳过，任务 {TaskId}，下一时刻 {NextAt}", id, next);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>删除未来所有的待办（滚动模型）：保留当前这一条实例，终止重复（Recurrence = None），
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
            Log.Information("重复任务已停止，任务 {TaskId}", id);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<Guid>> DeleteAsync(Guid id, bool includeDependents = false, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            _ = _tasks.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"任务不存在：{id}");
            var now = Now;

            // 递归级联墓碑（开发文档 7.1）；includeDependents 时先收集传递后置，再补齐各自的树后代
            var deletedIds = new HashSet<Guid> { id };
            if (includeDependents)
                deletedIds.UnionWith(PrerequisiteGraph.TransitiveDependents(_tasks, id));
            foreach (var rootId in deletedIds.ToList())
                deletedIds.UnionWith(TaskRelationValidator.CascadeDescendants(_tasks, rootId));

            foreach (var deletedId in deletedIds)
            {
                var desc = _tasks.FirstOrDefault(t => t.Id == deletedId);
                if (desc is null) continue;
                desc.DeletedAt = now;
                desc.UpdatedAt = now;
                desc.DeviceId = _deviceId;
            }

            // 前置残留清理：删除集之外的任务引用了被删任务（含级联后代）→ 从 PrerequisiteIds 移除并逐个刷 LWW，
            // 免得读路径到处防御幽灵 id、恢复后突然冒出意外的阻塞边。
            // 删除集内部相互引用保留——整棵子树从回收站恢复后前置边原样复原（INV-006 墓碑可恢复）。
            foreach (var t in _tasks)
            {
                if (deletedIds.Contains(t.Id) || t.PrerequisiteIds.Count == 0) continue;
                if (t.PrerequisiteIds.RemoveAll(deletedIds.Contains) > 0)
                {
                    t.UpdatedAt = now;
                    t.DeviceId = _deviceId;
                }
            }

            await PersistAsync(ct);
            Log.Information("任务删除成功，任务 {TaskId}，级联数量 {Count}", id, deletedIds.Count);
            // 根任务排首位：撤销纸条以 _lastDeletedIds[0] 作为详情还原锚点
            return deletedIds.OrderBy(x => x == id ? 0 : 1).ToList();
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
            Log.Information("任务恢复成功，任务 {TaskId}", id);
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
            _tasks.RemoveAll(t => t.DeletedAt is { } d && d <= cutoff);
            var removed = before - _tasks.Count;
            if (removed > 0)
            {
                await PersistAuthoritativeAsync(ct);
                Log.Information("过期墓碑清理完成，清理数量 {Count}，保留期 {RetentionDays} 天", removed, retention.TotalDays);
            }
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

    /// <summary>
    /// 同步写入落盘后刷新内存缓存（主机合并、客户端拉回都会经存储直接写盘）。
    /// 不刷新会让后续本地写用旧缓存覆盖同步结果；刷新后广播变更让界面重建。
    /// </summary>
    public async Task ReloadFromStoreAsync(CancellationToken ct = default, bool fromSync = false)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _tasks = [.. await _store.LoadAllAsync(ct)];
            _loaded = true;
        }
        finally
        {
            _gate.Release();
        }
        WeakReferenceMessenger.Default.Send(new TasksChangedMessage(fromSync));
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

    /// <summary>前置校验错误 → 用户可读消息（风格同 EnsureParentValid）。</summary>
    private static string Describe(PrerequisiteGraph.SetPrerequisitesError error) => error switch
    {
        PrerequisiteGraph.SetPrerequisitesError.TargetMissing => "任务不存在",
        PrerequisiteGraph.SetPrerequisitesError.TargetDeleted => "任务已删除",
        PrerequisiteGraph.SetPrerequisitesError.SelfReference => "前置要求不能包含任务自己",
        PrerequisiteGraph.SetPrerequisitesError.Duplicate => "前置要求不能重复",
        PrerequisiteGraph.SetPrerequisitesError.PrerequisiteMissing => "前置任务不存在",
        PrerequisiteGraph.SetPrerequisitesError.PrerequisiteDeleted => "前置任务已删除",
        PrerequisiteGraph.SetPrerequisitesError.Cycle => "前置要求会形成循环",
        _ => "前置要求非法",
    };
}
