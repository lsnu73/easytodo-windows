using easyTodo.Core.Models;

namespace easyTodo.App.Services;

/// <summary>
/// 待办到期通知的纯数据构造：桌面弹窗关闭补写与启动补偿扫描共用同一来源键和业务时间。
/// </summary>
public sealed record DueNotification(
    string Title,
    string Message,
    string SourceKey,
    DateTimeOffset? OccurredAt,
    NotificationAction Action);

public static class ReminderNotifications
{
    public const string DueTitle = "待办到期";

    public static string SourceKey(TodoTask task) =>
        task.ReminderAt is { } at ? $"{task.Id:N}@{at:O}" : task.Id.ToString("N");

    public static DueNotification Build(TodoTask task) => new(
        DueTitle,
        task.Title,
        SourceKey(task),
        task.ReminderAt,
        new NotificationAction("查看待办", NotificationActionKind.OpenTask));
}