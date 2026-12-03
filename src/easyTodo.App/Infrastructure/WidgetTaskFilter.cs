using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Infrastructure;

/// <summary>桌面组件的任务范围：只取今天到期的活动任务，未定时代办不进组件。</summary>
public static class WidgetTaskFilter
{
    public static IReadOnlyList<TodoTask> TodayCandidates(IEnumerable<TodoTask> tasks, DateTime today) =>
        tasks
            .Where(t => t.DeletedAt is null && t.Status == TaskStatus.Active &&
                        t.DueAt is { } due && due.LocalDateTime.Date == today)
            .OrderBy(t => t.DueAt)
            .ToList();
}