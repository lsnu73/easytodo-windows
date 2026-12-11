using easyTodo.App.ViewModels;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Tests;

public sealed class TaskListViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0,
        TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 27, 12, 0, 0)));

    [Fact]
    public async Task TasksDueOn_shows_only_current_actionable_task_in_prerequisite_chain()
    {
        var today = Now.LocalDateTime.Date;
        var first = NewTask("第一步", today, 9);
        var second = NewTask("第二步", today, 10);
        var third = NewTask("第三步", today, 11);
        second.PrerequisiteIds.Add(first.Id);
        third.PrerequisiteIds.Add(second.Id);
        var (vm, service) = NewViewModel(first, second, third);

        vm.TasksDueOn(today).Where(t => t.Status == TaskStatus.Active).Select(t => t.Title).ShouldBe(["第一步"]);

        await service.CompleteAsync(first.Id);

        vm.TasksDueOn(today).Where(t => t.Status == TaskStatus.Active).Select(t => t.Title).ShouldBe(["第二步"]);
    }

    [Fact]
    public void TasksDueOn_folds_parent_step_group_to_current_step()
    {
        var today = Now.LocalDateTime.Date;
        var parent = NewTask("分步任务", today, 9);
        var first = NewTask("第一步", today, 9, parent.Id, TaskKind.Step);
        var second = NewTask("第二步", today, 10, parent.Id, TaskKind.Step);
        var third = NewTask("第三步", today, 11, parent.Id, TaskKind.Step);
        first.Status = TaskStatus.Completed;
        var (vm, _) = NewViewModel(parent, first, second, third);

        vm.TasksDueOn(today).Select(t => t.Title).ShouldBe(["第二步"]);
    }

    [Fact]
    public async Task AddFromDraft_stores_title_details_and_schedule_fields()
    {
        var today = Now.LocalDateTime.Date;
        var due = new DateTimeOffset(today.Year, today.Month, today.Day, 15, 0, 0, Now.Offset);
        var reminder = new ReminderRule(ReminderMode.Custom, TimeSpan.FromMinutes(15));
        var draft = new NewTaskDraft("准备分享会", "先写大纲，再整理参考资料", due, reminder, RecurrenceRule.Weekly);
        var (vm, service) = NewViewModel();

        await vm.AddFromDraftAsync(draft);

        var task = service.All().Single();
        task.Title.ShouldBe("准备分享会");
        task.Note.ShouldBe("先写大纲，再整理参考资料");
        task.DueAt.ShouldBe(due);
        task.Reminder.ShouldBe(reminder);
        task.Recurrence.ShouldBe(RecurrenceRule.Weekly);
    }

    [Fact]
    public void Chips_render_due_in_local_time_for_utc_offset_records()
    {
        var localDue = new DateTimeOffset(2026, 11, 27, 11, 11, 0, Now.Offset);
        var task = new TodoTask
        {
            Id = Guid.NewGuid(),
            Title = "提交问题清单",
            DueAt = localDue.ToUniversalTime(),
            Status = TaskStatus.Active,
            UpdatedAt = Now,
            DeviceId = "test",
        };

        var item = new TaskItemViewModel(task);
        item.RefreshChips(Now, "test");

        item.Chips.Single(chip => chip.Kind is "time" or "timeod").Text.ShouldBe("11:11");
    }

    [Fact]
    public void Week_group_label_uses_local_date_when_record_offset_is_utc()
    {
        var localDue = new DateTimeOffset(2026, 11, 29, 4, 0, 0, Now.Offset);
        var task = new TodoTask
        {
            Id = Guid.NewGuid(),
            Title = "跨日任务",
            DueAt = localDue.ToUniversalTime(),
            Status = TaskStatus.Active,
            UpdatedAt = Now,
            DeviceId = "test",
        };
        var (vm, _) = NewViewModel(task);

        vm.CurrentView = SheetViewId.Week;
        vm.Refresh();

        vm.Items.Single(item => item.Task.Id == task.Id).WeekGroup.ShouldBe("11/29 周日");
    }

    [Fact]
    public void Week_virtual_occurrence_keeps_local_clock_time()
    {
        var localDue = new DateTimeOffset(2026, 11, 27, 23, 30, 0, Now.Offset);
        var task = new TodoTask
        {
            Id = Guid.NewGuid(),
            Title = "夜间重复",
            DueAt = localDue.ToUniversalTime(),
            Recurrence = RecurrenceRule.Daily,
            Status = TaskStatus.Active,
            UpdatedAt = Now,
            DeviceId = "test",
        };
        var (vm, _) = NewViewModel(task);

        vm.CurrentView = SheetViewId.Week;
        vm.Refresh();

        var tomorrow = vm.Items.Single(item => item.Task.Id == task.Id && item.WeekGroup == "明天");
        tomorrow.Chips.Single(chip => chip.Kind is "time" or "timeod").Text.ShouldBe("11/28 23:30");
    }

    [Fact]
    public async Task ClearDeleted_removes_all_tombstones_and_reports_count()
    {
        var first = NewTask("一", Now.LocalDateTime.Date, 9);
        var second = NewTask("二", Now.LocalDateTime.Date, 10);
        var (vm, service) = NewViewModel(first, second);
        await service.DeleteAsync(first.Id);
        await service.DeleteAsync(second.Id);

        await vm.ClearDeletedAsync();

        service.All().ShouldBeEmpty();
        vm.SnackText.ShouldBe("已清空 2 项已删除任务");
    }

    [Fact]
    public async Task Delete_with_dependents_and_undo_restores_whole_batch()
    {
        var first = NewTask("前置", Now.LocalDateTime.Date, 9);
        var second = NewTask("当前", Now.LocalDateTime.Date, 10);
        var third = NewTask("后置", Now.LocalDateTime.Date, 11);
        second.PrerequisiteIds.Add(first.Id);
        third.PrerequisiteIds.Add(second.Id);
        var (vm, service) = NewViewModel(first, second, third);

        var deleted = await vm.DeleteAsync(second.Id, includeDependents: true);
        deleted.ShouldBe(new[] { second.Id, third.Id });

        // 撤销整批：当前待办与后置待办一起回到活动列表
        await vm.RestoreAsync(deleted);

        foreach (var id in deleted)
            service.All().Single(t => t.Id == id).DeletedAt.ShouldBeNull();
        vm.SnackText.ShouldBe("已恢复");
    }

    [Fact]
    public void Today_groups_past_due_active_task_into_overdue_collection()
    {
        var today = Now.LocalDateTime.Date;
        var overdue = NewTask("早会", today, 9);   // 09:00 早于固定时钟 12:00
        var upcoming = NewTask("午后", today, 15);
        var done = NewTask("已办", today, 10);
        done.Status = TaskStatus.Completed;
        var (vm, _) = NewViewModel(overdue, upcoming, done);

        vm.CurrentView = SheetViewId.Today;
        vm.Refresh();

        vm.OverdueItems.Select(item => item.Task.Id).ShouldBe([overdue.Id]);
        vm.Items.Select(item => item.Task.Id).ShouldBe([upcoming.Id]);
        vm.CompletedItems.Select(item => item.Task.Id).ShouldBe([done.Id]);
        vm.Items.Single().Chips.Single(chip => chip.Kind == "time").Kind.ShouldBe("time");
    }

    private static (TaskListViewModel Vm, TodoService Service) NewViewModel(params TodoTask[] tasks)
    {
        var store = new MemoryStore(tasks);
        var clock = new FixedTimeProvider(Now);
        var service = new TodoService(store, clock);
        return (new TaskListViewModel(service, clock), service);
    }

    private static TodoTask NewTask(string title, DateTime day, int hour, Guid? parentId = null, TaskKind kind = TaskKind.Link)
    {
        var due = new DateTimeOffset(day.Year, day.Month, day.Day, hour, 0, 0, Now.Offset);
        return new TodoTask
        {
            Id = Guid.NewGuid(),
            Title = title,
            ParentTaskId = parentId,
            Kind = kind,
            DueAt = due,
            Status = TaskStatus.Active,
            UpdatedAt = Now,
            DeviceId = "test",
        };
    }

    private sealed class MemoryStore(IReadOnlyList<TodoTask> tasks) : ITodoStore
    {
        public event EventHandler<TaskSaveFailure>? SaveFailed { add { } remove { } }

        public IReadOnlyList<TodoTask> LoadAll() => tasks;

        public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default) => Task.FromResult(tasks);

        public Task SaveAsync(IReadOnlyList<TodoTask> updated, CancellationToken ct = default)
        {
            tasks = updated;
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.UtcDateTime;
    }
}
