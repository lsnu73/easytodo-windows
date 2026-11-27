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
