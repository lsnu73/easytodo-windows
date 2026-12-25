using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Services;

/// <summary>
/// 待办到期/逾期通知与任务当前状态的匹配规则（纯函数）：
/// 任务已完成，或任务当前提醒/截止时刻已推进（重复任务滚动、改期、延期、删除提醒）时，
/// 旧通知不再对应当前待办，应一并从通知中心移除。
/// </summary>
public static class TaskReminderCleanup
{
    public static IReadOnlySet<Guid> StaleNotificationIds(
        IEnumerable<AppNotification> notifications,
        IEnumerable<TodoTask> tasks)
    {
        var tasksById = tasks
            .GroupBy(task => task.Id)
            .ToDictionary(group => group.Key, group => group.Last());
        return notifications
            .Where(notification => IsStale(notification, tasksById))
            .Select(notification => notification.Id)
            .ToHashSet();
    }

    public static bool IsStale(AppNotification notification, IReadOnlyDictionary<Guid, TodoTask> tasksById)
    {
        if (notification.Kind is not (NotificationKind.TodoDue or NotificationKind.Overdue)) return false;
        if (notification.TaskId is not { } taskId || !tasksById.TryGetValue(taskId, out var task)) return false;
        if (task.Status == TaskStatus.Completed) return true;
        if (notification.SourceKey is not { Length: > 0 } sourceKey) return false;
        var expected = ExpectedSourceKey(notification, task);
        return expected is null || !string.Equals(sourceKey, expected, StringComparison.Ordinal);
    }

    private static string? ExpectedSourceKey(AppNotification notification, TodoTask task) =>
        notification.Kind == NotificationKind.TodoDue
            ? ReminderNotifications.SourceKey(task)
            : task.DueAt is { } due ? $"{task.Id:N}@{due:O}" : null;
}
