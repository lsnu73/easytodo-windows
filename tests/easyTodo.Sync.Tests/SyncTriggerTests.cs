using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Client;
using easyTodo.Core.Sync;
using Shouldly;
using Xunit;

namespace easyTodo.Sync.Tests;

public sealed class SyncTriggerTests
{
    [Fact]
    public async Task Debounce_defaults_to_thirty_seconds_and_coalesces_changes()
    {
        using var trigger = new SyncTrigger();
        trigger.DebounceMilliseconds.ShouldBe(30_000);
        trigger.DebounceMilliseconds = 120;
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        trigger.SyncRequested += () => requested.TrySetResult();

        WeakReferenceMessenger.Default.Send(new TasksChangedMessage());
        await Task.Delay(60);
        WeakReferenceMessenger.Default.Send(new TasksChangedMessage());
        await Task.Delay(80);

        requested.Task.IsCompleted.ShouldBeFalse();
        var completed = await Task.WhenAny(requested.Task, Task.Delay(TimeSpan.FromSeconds(2)));
        completed.ShouldBeSameAs(requested.Task);
    }
}
