using easyTodo.Core.Models;

namespace easyTodo.Core.Abstractions;

/// <summary>任务视图过滤器（开发文档 5.1）。</summary>
public enum TaskViewFilter
{
    Today,
    Tomorrow,
    Next7Days,
    Undated,
    Deleted,
    All,
}

/// <summary>
/// 任务服务统一入口（开发文档 5.1）。写路径统一在实现内：
/// 改字段 → 关系/时间校验 → 重算 ReminderAt → 刷新 UpdatedAt/DeviceId → SaveAsync → TasksChangedMessage。
/// </summary>
public interface ITodoService
{
    Task<TodoTask> AddAsync(string title, DateTimeOffset? dueAt, Guid? parentId = null, TaskKind kind = TaskKind.Link, CancellationToken ct = default);

    Task UpdateAsync(Guid id, Action<TodoTask> mutate, CancellationToken ct = default);

    /// <summary>画布/图形视图连线：经 TaskRelationValidator 校验（7.1），非法抛 InvalidOperationException。</summary>
    Task SetParentAsync(Guid id, Guid? parentId, TaskKind kind = TaskKind.Link, CancellationToken ct = default);

    /// <summary>完成：重复任务推导下一实例并回到 Active，否则 Status=Completed。</summary>
    Task CompleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>打墓碑，不物理删除（父任务级联墓碑见 7.1）。</summary>
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>恢复墓碑（回收站「恢复」按钮）。</summary>
    Task RestoreAsync(Guid id, CancellationToken ct = default);

    IReadOnlyList<TodoTask> Query(TaskViewFilter filter);

    /// <summary>全部任务快照（含墓碑），供画布布局清理等场景。</summary>
    IReadOnlyList<TodoTask> All();

    /// <summary>30 天墓碑物理清理（12.5）；返回移除数。</summary>
    Task<int> PruneTombstonesAsync(TimeSpan retention, CancellationToken ct = default);
}
