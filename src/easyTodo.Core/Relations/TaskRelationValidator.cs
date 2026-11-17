using easyTodo.Core.Models;

namespace easyTodo.Core.Relations;

/// <summary>
/// 父子关系校验（开发文档 7.1，Core 纯函数）：
/// 树约束——每任务至多一个父任务；连线/改父前校验：① 禁止自引用 ② 禁止环（沿新父祖先链上溯遇自己即拒绝）
/// ③ 父任务必须存在且未删除。多级链允许（父→步骤→步骤的步骤…）。
/// </summary>
public static class TaskRelationValidator
{
    /// <summary>校验失败原因。</summary>
    public enum SetParentError
    {
        None,
        SelfReference,
        ParentMissing,
        ParentDeleted,
        Cycle,
    }

    /// <summary>校验「把 childId 的父改为 parentId」是否合法；parentId = null 表示解除关系，恒合法。</summary>
    public static SetParentError ValidateSetParent(IReadOnlyList<TodoTask> tasks, Guid childId, Guid? parentId)
    {
        if (parentId is null) return SetParentError.None;
        if (parentId == childId) return SetParentError.SelfReference;

        var parent = tasks.FirstOrDefault(t => t.Id == parentId);
        if (parent is null) return SetParentError.ParentMissing;
        if (parent.DeletedAt is not null) return SetParentError.ParentDeleted;

        // 沿新父的祖先链上溯：遇到 childId 即成环
        var cursor = parentId;
        var depth = 0;
        while (cursor is not null && depth++ < MaxDepth)
        {
            if (cursor == childId) return SetParentError.Cycle;
            cursor = tasks.FirstOrDefault(t => t.Id == cursor)?.ParentTaskId;
        }
        if (depth > MaxDepth) return SetParentError.Cycle; // ? 祖先链异常超长，按环拒绝（防脏数据死循环）
        return SetParentError.None;
    }

    /// <summary>链最大深度防线（脏数据自环保护）。</summary>
    public const int MaxDepth = 64;

    /// <summary>
    /// 递归推导 task 的全部后代 id（父任务删除的级联墓碑用，开发文档 7.1 / 12.5）。
    /// 不含 task 自身。
    /// </summary>
    public static IReadOnlyList<Guid> CascadeDescendants(IReadOnlyList<TodoTask> tasks, Guid taskId)
    {
        var result = new List<Guid>();
        Collect(tasks, taskId, result, 0);
        return result;
    }

    private static void Collect(IReadOnlyList<TodoTask> tasks, Guid parentId, List<Guid> acc, int depth)
    {
        if (depth > MaxDepth) return;
        foreach (var child in tasks.Where(t => t.ParentTaskId == parentId))
        {
            acc.Add(child.Id);
            Collect(tasks, child.Id, acc, depth + 1);
        }
    }
}
