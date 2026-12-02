using easyTodo.Core.Models;
using easyTodo.Sync.Protocol;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core.Tests;

/// <summary>LastWriteWinsResolver：并发时序 / 平局拆分 / 墓碑 / 级联（开发文档 12.5、16 节）。</summary>
public class LastWriteWinsResolverTests
{
    private static TodoTask Task(string device, DateTimeOffset updated, DateTimeOffset? deleted = null, Guid? parent = null) => new()
    {
        Id = Guid.NewGuid(),
        Title = "任务-" + device,
        ParentTaskId = parent,
        UpdatedAt = updated,
        DeviceId = device,
        DeletedAt = deleted,
        Status = TaskStatus.Active,
    };

    private static readonly DateTimeOffset T1 = new(2026, 11, 18, 10, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset T2 = T1.AddMinutes(5);

    [Fact]
    public void Newer_updated_at_wins()
    {
        var existing = Task("A", T1);
        var incoming = Task("B", T2);

        LastWriteWinsResolver.Compare(existing, incoming).ShouldBe(LastWriteWinsResolver.Outcome.IncomingWins);
        LastWriteWinsResolver.Compare(incoming, existing).ShouldBe(LastWriteWinsResolver.Outcome.ExistingWins);
    }

    [Fact]
    public void Tie_breaks_by_device_id_ordinal()
    {
        var existing = Task("AAA", T1);
        var incoming = Task("BBB", T1); // 同刻，DeviceId 大者胜

        LastWriteWinsResolver.Compare(existing, incoming).ShouldBe(LastWriteWinsResolver.Outcome.IncomingWins);
        LastWriteWinsResolver.Compare(incoming, existing).ShouldBe(LastWriteWinsResolver.Outcome.ExistingWins);
    }

    [Fact]
    public void Same_time_same_device_tie_keeps_existing()
    {
        var existing = Task("A", T1);
        var incoming = Task("A", T1);

        LastWriteWinsResolver.Compare(existing, incoming).ShouldBe(LastWriteWinsResolver.Outcome.ExistingWins);
    }

    [Fact]
    public void Apply_changes_assigns_monotonic_revision()
    {
        var authoritative = new List<TodoTask> { Task("A", T1) };
        var newOnes = new[] { Task("B", T1), Task("C", T1) };

        var (applied, _, merged, newRevision) = LastWriteWinsResolver.ApplyChanges(authoritative, newOnes, 5);

        applied.Count.ShouldBe(2);
        newRevision.ShouldBe(7);
        merged.Count.ShouldBe(3);
        merged.Select(t => t.Revision).ShouldBeUnique();
    }

    [Fact]
    public void Apply_changes_rejects_older_incoming()
    {
        // "older" 拒绝仅针对同 Id 冲突；不同 Id 的旧任务是新任务，按设计直接应用
        var authoritative = new List<TodoTask> { Task("A", T2) };
        var older = authoritative[0] with { UpdatedAt = T1, DeviceId = "A" };

        var (applied, rejected, _, _) = LastWriteWinsResolver.ApplyChanges(authoritative, [older], 1);

        applied.ShouldBeEmpty();
        rejected.ShouldContain(r => r.Reason == "older");
    }

    [Fact]
    public void Tombstone_wins_with_newer_timestamp()
    {
        var live = Task("A", T1);
        var tombstone = Task("B", T2, deleted: T2); // 墓碑参与同样 LWW

        var (applied, _, merged, _) = LastWriteWinsResolver.ApplyChanges([live], [tombstone], 1);

        applied.Count.ShouldBe(1);
        merged.Single(t => t.Id == tombstone.Id).DeletedAt.ShouldNotBeNull();
    }

    [Fact]
    public void Parent_tombstone_cascades_to_descendants()
    {
        var parent = Task("A", T1);
        var child = Task("B", T1, parent: parent.Id);
        var grandchild = Task("C", T1, parent: child.Id);
        var tombstone = Task("X", T2, deleted: T2);
        tombstone = tombstone with { Id = parent.Id }; // 与 parent 同 id 的墓碑版本

        var (_, _, merged, _) = LastWriteWinsResolver.ApplyChanges([parent, child, grandchild], [tombstone], 1);

        merged.Single(t => t.Id == child.Id).DeletedAt.ShouldNotBeNull();
        merged.Single(t => t.Id == grandchild.Id).DeletedAt.ShouldNotBeNull();
    }
}
