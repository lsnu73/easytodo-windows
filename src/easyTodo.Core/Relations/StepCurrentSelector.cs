using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core.Relations;

/// <summary>
/// 分步任务「当前步骤」推导（Core 纯函数，桌面组件折叠行用）：
/// 直接子步骤（Kind=Step 且未删除）按 UpdatedAt 升序排列，首个「前置全部完成且 Status=Active」的步骤是当前步骤；
/// 没有任何前置全完成的 Active 步骤时回退为首个 Active（保持旧体验——前置为空时行为与旧版完全一致）；
/// Link 子任务是画布链前置（不是步骤），不参与推导。
/// </summary>
public static class StepCurrentSelector
{
    /// <summary>分步任务当前步骤：直接子步骤（Kind=Step 且未删除）按 UpdatedAt 升序，
    /// 首个「前置全部完成（缺失/已删除前置视为满足）且 Status=Active」的是当前步骤；全被前置挡住则回退首个 Active。</summary>
    /// <returns>（当前步骤, 步号 N 从 1 起, 总步数 M）；无 Step 子任务或全部步骤已完成 → null</returns>
    public static (TodoTask Step, int Index, int Total)? Current(TodoTask parent, IEnumerable<TodoTask> all)
    {
        var list = all as IReadOnlyList<TodoTask> ?? all.ToList();
        // 只认直接子步骤：Kind=Step（Link 是画布链语义）且未删除（墓碑不参与计数）
        var steps = list
            .Where(t => t.ParentTaskId == parent.Id && t.Kind == TaskKind.Step && t.DeletedAt is null)
            .OrderBy(t => t.UpdatedAt) // UpdatedAt 升序 = 步骤的既定顺序（步骤创建/调整顺序由该字段决定）
            .ToList();
        if (steps.Count == 0) return null;

        var byId = PrerequisiteGraph.Index(list);
        var zeroBased = steps.FindIndex(s => s.Status == TaskStatus.Active
                                             && !PrerequisiteGraph.HasBlockingPrerequisites(byId, s));
        if (zeroBased < 0)
        {
            // 全部 Active 步骤都被前置挡住 → 回退首个 Active（前置为空时等价于旧版行为）
            zeroBased = steps.FindIndex(s => s.Status == TaskStatus.Active);
            if (zeroBased < 0) return null; // 全部子步骤已完成 → 父任务按普通行显示
        }

        return (steps[zeroBased], zeroBased + 1, steps.Count);
    }

    /// <summary>
    /// 把候选行中的父子分步组折叠为当前步骤（未定时列表用）：
    /// 父任务行替换为当前步骤；同组其他步骤行隐藏；父任务不在候选行时，步骤行只保留当前步骤。
    /// 非分步任务保持原顺序原样返回。
    /// </summary>
    public static IReadOnlyList<TodoTask> CollapseToCurrentSteps(
        IReadOnlyList<TodoTask> rows, IReadOnlyList<TodoTask> all)
    {
        var byId = all.ToDictionary(t => t.Id);
        var currentByParent = new Dictionary<Guid, TodoTask>();
        foreach (var parentId in all
                     .Where(t => t.Kind == TaskKind.Step && t.ParentTaskId is not null && t.DeletedAt is null)
                     .Select(t => t.ParentTaskId!.Value)
                     .Distinct())
        {
            if (!byId.TryGetValue(parentId, out var parent) || parent.DeletedAt is not null) continue;
            if (Current(parent, all) is { } current)
                currentByParent[parentId] = current.Step;
        }

        var parentsInRows = rows
            .Where(t => currentByParent.ContainsKey(t.Id))
            .Select(t => t.Id)
            .ToHashSet();

        var result = new List<TodoTask>(rows.Count);
        var emitted = new HashSet<Guid>();
        foreach (var task in rows)
        {
            // 父任务行 → 只保留当前步骤
            if (currentByParent.TryGetValue(task.Id, out var current) && task.Id != current.Id)
            {
                if (emitted.Add(current.Id)) result.Add(current);
                continue;
            }

            if (task.Kind == TaskKind.Step && task.ParentTaskId is { } parentId)
            {
                // 父任务也在候选中：由父任务行统一折叠，步骤行不单独出现
                if (parentsInRows.Contains(parentId)) continue;
                // 父任务不在候选中：只保留当前步骤，后续未完成步骤隐藏
                if (currentByParent.TryGetValue(parentId, out var parentCurrent) && task.Id != parentCurrent.Id)
                    continue;
            }

            if (emitted.Add(task.Id)) result.Add(task);
        }

        return result;
    }
}
