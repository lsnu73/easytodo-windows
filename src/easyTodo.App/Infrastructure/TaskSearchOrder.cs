using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Infrastructure;

/// <summary>标题搜索框与画布放置面板共用的候选口径：标题包含匹配 + 排序（未完成优先 → 截止时间近 → 最近更新）。</summary>
public static class TaskSearchOrder
{
    public static bool MatchesTitle(TodoTask task, string query) =>
        query.Length == 0 || task.Title.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>未定时排在有时限之后（没有截止时间即不紧急）。</summary>
    public static IReadOnlyList<TodoTask> Sort(IEnumerable<TodoTask> tasks) =>
        tasks
            .OrderBy(t => t.Status == TaskStatus.Active ? 0 : 1)
            .ThenBy(t => t.DueAt is null ? 1 : 0)
            .ThenBy(t => t.DueAt)
            .ThenByDescending(t => t.UpdatedAt)
            .ToList();
}
