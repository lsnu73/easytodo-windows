using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Services;

/// <summary>
/// 到期提醒延迟写入通知中心的判定（纯函数）：桌面提醒实际显示后不立即写通知中心，
/// 5 分钟后仍未完成/延期才补写一条“待办到期”；任务被完成、删除或提醒时刻被延期时不再补写。
/// </summary>
public static class DueNotificationDelay
{
    public static readonly TimeSpan Delay = TimeSpan.FromMinutes(5);

    public static bool ShouldPublish(TodoTask displayed, TodoTask? current)
    {
        if (current is null || current.DeletedAt is not null) return false;
        if (current.Status != TaskStatus.Active) return false;
        return current.ReminderAt == displayed.ReminderAt;
    }
}