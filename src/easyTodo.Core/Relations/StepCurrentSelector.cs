using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core.Relations;

/// <summary>
/// 分步任务「当前步骤」推导（Core 纯函数，桌面组件折叠行用）：
/// 直接子步骤（Kind=Step 且未删除）按 UpdatedAt 升序排列，首个 Status=Active 的是当前步骤；
/// Link 子任务是画布链前置（不是步骤），不参与推导。
/// </summary>
public static class StepCurrentSelector
{
    /// <summary>分步任务当前步骤：直接子步骤（Kind=Step 且未删除）按 UpdatedAt 升序，首个 Status=Active 的是当前步骤。</summary>
    /// <returns>（当前步骤, 步号 N 从 1 起, 总步数 M）；无 Step 子任务或全部步骤已完成 → null</returns>
    public static (TodoTask Step, int Index, int Total)? Current(TodoTask parent, IEnumerable<TodoTask> all)
    {
        // 只认直接子步骤：Kind=Step（Link 是画布链语义）且未删除（墓碑不参与计数）
        var steps = all
            .Where(t => t.ParentTaskId == parent.Id && t.Kind == TaskKind.Step && t.DeletedAt is null)
            .OrderBy(t => t.UpdatedAt) // UpdatedAt 升序 = 步骤的既定顺序（步骤创建/调整顺序由该字段决定）
            .ToList();
        if (steps.Count == 0) return null;

        var zeroBased = steps.FindIndex(s => s.Status == TaskStatus.Active);
        if (zeroBased < 0) return null; // 全部子步骤已完成 → 父任务按普通行显示

        return (steps[zeroBased], zeroBased + 1, steps.Count);
    }
}
