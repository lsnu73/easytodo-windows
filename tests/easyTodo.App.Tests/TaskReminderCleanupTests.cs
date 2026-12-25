using easyTodo.App.Services;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Tests;

public sealed class TaskReminderCleanupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void Completed_task_drops_its_due_and_overdue_notifications_only()
    {
        var completedId = Guid.NewGuid();
        var activeId = Guid.NewGuid();
        var tasks = new[]
        {
            Task(completedId, TaskStatus.Completed, Now, Now),
            Task(activeId, TaskStatus.Active, Now.AddHours(1), Now.AddHours(1)),
        };
        var due = Notification(NotificationKind.TodoDue, completedId, ReminderNotifications.SourceKey(tasks[0]));
        var overdue = Notification(NotificationKind.Overdue, completedId, $"{completedId:N}@{Now:O}");
        var sameTaskError = Notification(NotificationKind.SoftwareError, completedId, null);
        var otherDue = Notification(NotificationKind.TodoDue, activeId, ReminderNotifications.SourceKey(tasks[1]));

        var stale = TaskReminderCleanup.StaleNotificationIds([due, overdue, sameTaskError, otherDue], tasks);

        stale.ShouldBe(new HashSet<Guid> { due.Id, overdue.Id });
    }

    [Fact]
    public void Active_task_keeps_current_occurrence_and_drops_previous_occurrence_after_rollover()
    {
        var taskId = Guid.NewGuid();
        var firstDue = Now;
        var firstReminder = Now.AddMinutes(-5);
        var rolled = Task(taskId, TaskStatus.Active, firstDue.AddDays(1), firstReminder.AddDays(1));
        var due = Notification(NotificationKind.TodoDue, taskId, $"{taskId:N}@{firstReminder:O}");
        var overdue = Notification(NotificationKind.Overdue, taskId, $"{taskId:N}@{firstDue:O}");

        var beforeRoll = Task(taskId, TaskStatus.Active, firstDue, firstReminder);
        TaskReminderCleanup.StaleNotificationIds([due, overdue], [beforeRoll]).ShouldBeEmpty();

        var afterRoll = TaskReminderCleanup.StaleNotificationIds([due, overdue], [rolled]);
        afterRoll.ShouldBe(new HashSet<Guid> { due.Id, overdue.Id });
    }

    [Fact]
    public void Missing_source_key_keeps_notification_until_task_completes()
    {
        var taskId = Guid.NewGuid();
        var legacy = Notification(NotificationKind.TodoDue, taskId, null);

        TaskReminderCleanup.StaleNotificationIds([legacy], [Task(taskId, TaskStatus.Active, Now, Now)])
            .ShouldBeEmpty();
        TaskReminderCleanup.StaleNotificationIds([legacy], [Task(taskId, TaskStatus.Completed, Now, Now)])
            .ShouldBe(new HashSet<Guid> { legacy.Id });
    }

    [Fact]
    public void Non_reminder_notifications_and_missing_tasks_are_ignored()
    {
        var taskId = Guid.NewGuid();
        var error = Notification(NotificationKind.SoftwareError, taskId, $"{taskId:N}@{Now:O}");
        var orphan = Notification(NotificationKind.TodoDue, Guid.NewGuid(), null);

        TaskReminderCleanup.StaleNotificationIds([error, orphan], [Task(taskId, TaskStatus.Completed, Now, Now)])
            .ShouldBeEmpty();
    }

    private static TodoTask Task(Guid id, TaskStatus status, DateTimeOffset dueAt, DateTimeOffset reminderAt) => new()
    {
        Id = id,
        Title = "写周报",
        Status = status,
        DueAt = dueAt,
        ReminderAt = reminderAt,
        UpdatedAt = Now,
        DeviceId = "test",
    };

    private static AppNotification Notification(NotificationKind kind, Guid taskId, string? sourceKey) =>
        new(Guid.NewGuid(), kind, "通知", "写周报", Now, false, taskId, sourceKey, null);
}
