using easyTodo.App.Services;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Tests;

public sealed class DueNotificationDelayTests
{
    private static readonly DateTimeOffset ReminderAt = new(2026, 12, 11, 9, 0, 0, TimeSpan.FromHours(8));

    private static TodoTask Task() => new()
    {
        Id = Guid.NewGuid(),
        Title = "写周报",
        DeviceId = "test",
        Status = TaskStatus.Active,
        ReminderAt = ReminderAt,
    };

    [Fact]
    public void Delay_is_five_minutes() => DueNotificationDelay.Delay.ShouldBe(TimeSpan.FromMinutes(5));

    [Fact]
    public void Publishes_when_task_still_active_and_reminder_time_unchanged()
    {
        var task = Task();
        DueNotificationDelay.ShouldPublish(task, task).ShouldBeTrue();
    }

    [Fact]
    public void Skips_when_task_completed()
    {
        var task = Task();
        DueNotificationDelay.ShouldPublish(task, task with { Status = TaskStatus.Completed }).ShouldBeFalse();
    }

    [Fact]
    public void Skips_when_task_deleted()
    {
        var task = Task();
        DueNotificationDelay.ShouldPublish(task, task with { DeletedAt = ReminderAt.AddMinutes(1) }).ShouldBeFalse();
    }

    [Fact]
    public void Skips_when_reminder_was_snoozed()
    {
        var task = Task();
        DueNotificationDelay.ShouldPublish(task, task with { ReminderAt = ReminderAt.AddMinutes(15) }).ShouldBeFalse();
    }

    [Fact]
    public void Skips_when_task_no_longer_exists()
    {
        DueNotificationDelay.ShouldPublish(Task(), null).ShouldBeFalse();
    }
}