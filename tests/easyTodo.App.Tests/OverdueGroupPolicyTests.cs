using easyTodo.App.ViewModels;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Tests;

public sealed class OverdueGroupPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void Header_is_overdue() => OverdueGroupPolicy.Header.ShouldBe("逾期");

    [Theory]
    [InlineData(-1, true, false, true)]   // 活动任务时间已过 → 归入逾期
    [InlineData(1, true, false, false)]   // 仍未到时间
    [InlineData(0, true, false, false)]   // 正好到点不算逾期
    [InlineData(-1, false, false, false)] // 已完成不归入
    [InlineData(-1, true, true, false)]   // 已删除不归入
    public void Belongs_follows_active_and_past_due(int dueOffsetMinutes, bool active, bool deleted, bool expected)
    {
        var due = Now.AddMinutes(dueOffsetMinutes);
        var status = active ? TaskStatus.Active : TaskStatus.Completed;

        OverdueGroupPolicy.Belongs(due, status, deleted, Now).ShouldBe(expected);
    }

    [Fact]
    public void Undated_task_is_not_overdue()
    {
        OverdueGroupPolicy.Belongs(null, TaskStatus.Active, deleted: false, Now).ShouldBeFalse();
    }
}