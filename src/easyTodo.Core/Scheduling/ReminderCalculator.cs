using easyTodo.Core.Models;

namespace easyTodo.Core.Scheduling;

/// <summary>
/// 提醒策略推导（开发文档 10.3，Core 纯函数）：
/// ReminderAt = (StartAt ?? DueAt) - Reminder.Offset；两者皆无或策略为空 → null（不可提醒）。
/// </summary>
public static class ReminderCalculator
{
    public static DateTimeOffset? ComputeReminderAt(TodoTask task) =>
        task.Reminder is { } rule && (task.StartAt ?? task.DueAt) is { } baseTime
            ? baseTime - rule.Offset
            : null;
}
