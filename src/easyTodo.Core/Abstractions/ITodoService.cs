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
    Task<TodoTask> AddAsync(string title, DateTimeOffset? dueAt, Guid? parentId = null, TaskKind kind = TaskKind.Link, string note = "", CancellationToken ct = default);

    Task UpdateAsync(Guid id, Action<TodoTask> mutate, CancellationToken ct = default);

    /// <summary>画布/图形视图连线：经 TaskRelationValidator 校验（7.1），非法抛 InvalidOperationException。</summary>
    Task SetParentAsync(Guid id, Guid? parentId, TaskKind kind = TaskKind.Link, CancellationToken ct = default);

    /// <summary>设置分步步骤的前置要求（同父兄弟步骤 DAG，经 PrerequisiteGraph 校验）：
    /// 非法抛 InvalidOperationException；成功后去重保序写入并刷 LWW 字段、落盘、广播。</summary>
    Task SetPrerequisitesAsync(Guid id, IReadOnlyList<Guid> prerequisiteIds, CancellationToken ct = default);

    /// <summary>连带完成：完成 id 及其前置传递闭包 ∪ 父祖先链（逐个按 CompleteAsync 语义，已完成/墓碑跳过）；返回本次置为 Completed 的个数。</summary>
    Task<int> CompleteWithPrerequisitesAsync(Guid id, CancellationToken ct = default);

    /// <summary>完成：重复任务推导下一实例并回到 Active，否则 Status=Completed。</summary>
    Task CompleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>打墓碑，不物理删除（父任务级联墓碑见 7.1；includeDependents 时连同传递后置一起墓碑）；
    /// 返回本次实际打墓碑的任务 id（含级联后代），供撤销整批恢复。</summary>
    Task<IReadOnlyList<Guid>> DeleteAsync(Guid id, bool includeDependents = false, CancellationToken ct = default);

    /// <summary>恢复墓碑（回收站「恢复」按钮）。</summary>
    Task RestoreAsync(Guid id, CancellationToken ct = default);

    IReadOnlyList<TodoTask> Query(TaskViewFilter filter);

    /// <summary>全部任务快照（含墓碑），供画布布局清理等场景。</summary>
    IReadOnlyList<TodoTask> All();

    /// <summary>30 天墓碑物理清理（12.5）；返回移除数。</summary>
    Task<int> PruneTombstonesAsync(TimeSpan retention, CancellationToken ct = default);
}
