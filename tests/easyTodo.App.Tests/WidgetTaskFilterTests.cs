using easyTodo.App.Infrastructure;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Tests;

public sealed class WidgetTaskFilterTests
{
    private static readonly DateTime Today = new(2026, 12, 3);

    [Fact]
    public void Keeps_only_active_tasks_due_today()
    {
        var todayMorning = Task("今天上午", new DateTime(2026, 12, 3, 9, 0, 0));
        var todayEvening = Task("今天晚上", new DateTime(2026, 12, 3, 20, 0, 0));
        var candidates = new[]
        {
            todayEvening,
            Task("明天", new DateTime(2026, 12, 4, 9, 0, 0)),
            Task("昨天", new DateTime(2026, 12, 2, 9, 0, 0)),
            todayMorning,
        };

        WidgetTaskFilter.TodayCandidates(candidates, Today).ShouldBe([todayMorning, todayEvening]);
    }

    [Fact]
    public void Excludes_undated_tasks()
    {
        var undated = Task("未定时", null);
        var today = Task("今天", new DateTime(2026, 12, 3, 10, 0, 0));

        WidgetTaskFilter.TodayCandidates([undated, today], Today).ShouldBe([today]);
    }

    [Fact]
    public void Excludes_completed_and_deleted_tasks()
    {
        var completed = Task("已完成", new DateTime(2026, 12, 3, 8, 0, 0), status: TaskStatus.Completed);
        var deleted = Task("已删除", new DateTime(2026, 12, 3, 8, 0, 0), deletedAt: new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        var active = Task("进行中", new DateTime(2026, 12, 3, 8, 0, 0));

        WidgetTaskFilter.TodayCandidates([completed, deleted, active], Today).ShouldBe([active]);
    }

    private static TodoTask Task(string title, DateTime? due, TaskStatus status = TaskStatus.Active, DateTimeOffset? deletedAt = null) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        DueAt = due is { } value ? new DateTimeOffset(value) : null,
        Status = status,
        DeletedAt = deletedAt,
        UpdatedAt = new DateTimeOffset(Today),
        DeviceId = "test",
    };
}