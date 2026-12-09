using easyTodo.App.Infrastructure;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Tests;

public sealed class TaskSearchOrderTests
{
    private static TodoTask Task(
        string title,
        TaskStatus status = TaskStatus.Active,
        DateTimeOffset? dueAt = null,
        int updatedMinutesAgo = 0) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Status = status,
        DueAt = dueAt,
        UpdatedAt = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero).AddMinutes(-updatedMinutesAgo),
        DeviceId = "test",
    };

    [Fact]
    public void Active_tasks_sort_before_completed_ones()
    {
        var completed = Task("写周报", TaskStatus.Completed, new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero));
        var active = Task("写周报", TaskStatus.Active);

        TaskSearchOrder.Sort([completed, active])[0].ShouldBe(active);
    }

    [Fact]
    public void Sooner_due_tasks_sort_first_and_undated_ones_last()
    {
        var undated = Task("未定时");
        var later = Task("后天", dueAt: new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
        var sooner = Task("今天", dueAt: new DateTimeOffset(2026, 12, 9, 18, 0, 0, TimeSpan.Zero));

        var sorted = TaskSearchOrder.Sort([undated, later, sooner]);

        sorted.Select(t => t.Title).ShouldBe(["今天", "后天", "未定时"]);
    }

    [Fact]
    public void Equally_dated_tasks_fall_back_to_most_recently_updated()
    {
        var due = new DateTimeOffset(2026, 12, 9, 18, 0, 0, TimeSpan.Zero);
        var stale = Task("旧", dueAt: due, updatedMinutesAgo: 30);
        var fresh = Task("新", dueAt: due, updatedMinutesAgo: 1);

        TaskSearchOrder.Sort([stale, fresh])[0].ShouldBe(fresh);
    }

    [Fact]
    public void Title_match_ignores_case_and_empty_query_matches_everything()
    {
        var task = Task("Buy MILK");

        TaskSearchOrder.MatchesTitle(task, "milk").ShouldBeTrue();
        TaskSearchOrder.MatchesTitle(task, "面包").ShouldBeFalse();
        TaskSearchOrder.MatchesTitle(task, string.Empty).ShouldBeTrue();
    }
}
