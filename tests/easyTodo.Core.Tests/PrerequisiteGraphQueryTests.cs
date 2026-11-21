using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core.Tests;

/// <summary>PrerequisiteGraph：「等 N 项」计数 / 「解锁 N 项」/ 前置可做判定 / 子步骤拓扑行序。</summary>
public class PrerequisiteGraphQueryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 21, 9, 0, 0, TimeSpan.FromHours(8));

    private static TodoTask Make(string title, DateTimeOffset updatedAt,
        Guid? parentId = null, TaskKind kind = TaskKind.Link,
        TaskStatus status = TaskStatus.Active, DateTimeOffset? deletedAt = null,
        List<Guid>? prerequisiteIds = null) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        ParentTaskId = parentId,
        Kind = kind,
        Status = status,
        DeletedAt = deletedAt,
        UpdatedAt = updatedAt,
        DeviceId = "test-device",
        PrerequisiteIds = prerequisiteIds ?? [],
    };

    /// <summary>截图核对用例：1(Active) → 5,3,2（父1的子步骤，按 UpdatedAt 升序）→ 4（前置边 4:{5,3,2}）。</summary>
    private static (TodoTask One, TodoTask Five, TodoTask Three, TodoTask Two, TodoTask Four, TodoTask[] All) Diamond()
    {
        var one = Make("1 装修书房", T0.AddMinutes(1));
        var five = Make("5 量尺寸", T0.AddMinutes(2), one.Id, TaskKind.Step);
        var three = Make("3 买板材", T0.AddMinutes(3), one.Id, TaskKind.Step);
        var two = Make("2 打柜子", T0.AddMinutes(4), one.Id, TaskKind.Step);
        var four = Make("4 刷漆", T0.AddMinutes(5), one.Id, TaskKind.Step, prerequisiteIds: [five.Id, three.Id, two.Id]);
        return (one, five, three, two, four, [one, five, three, two, four]);
    }

    // ===== 「等 N 项」计数（截图用例核对 + 参考图深链口径）=====

    [Fact]
    public void Screenshot_case_counts()
    {
        var (one, five, three, two, four, all) = Diamond();

        // 4 等 4 项：5,3,2（直接前置）+ 父祖先链 1；5/3/2 各等 1（父 1）
        PrerequisiteGraph.IncompletePrerequisiteCount(all, four.Id).ShouldBe(4);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, five.Id).ShouldBe(1);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, three.Id).ShouldBe(1);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, two.Id).ShouldBe(1);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, one.Id).ShouldBe(0); // 根任务无前置无父

        // 1 解锁 3：直接子步骤 5,3,2 都无前置
        PrerequisiteGraph.UnlockableChildCount(one, all).ShouldBe(3);
    }

    [Fact]
    public void Deep_chain_counts_direct_prerequisites_not_closure()
    {
        // 参考图场景（2026-11-21）：全顶层任务，前置边 1→{4,3,2}、{4,3,2}→5。
        // 5 等 3 项（直接前置 4,3,2）而非 4（闭包会把 1 传递计入）——钉死「只数直接前置」口径
        var one = Make("1", T0.AddMinutes(1));
        var four = Make("4", T0.AddMinutes(2), prerequisiteIds: [one.Id]);
        var three = Make("3", T0.AddMinutes(3), prerequisiteIds: [one.Id]);
        var two = Make("2", T0.AddMinutes(4), prerequisiteIds: [one.Id]);
        var five = Make("5", T0.AddMinutes(5), prerequisiteIds: [four.Id, three.Id, two.Id]);
        var all = new[] { one, four, three, two, five };

        PrerequisiteGraph.IncompletePrerequisiteCount(all, one.Id).ShouldBe(0);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, four.Id).ShouldBe(1);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, three.Id).ShouldBe(1);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, two.Id).ShouldBe(1);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, five.Id).ShouldBe(3);

        // 完成 1 后：4/3/2 等 0，5 仍等 3（直接前置都未完成）
        one.Status = TaskStatus.Completed;
        PrerequisiteGraph.IncompletePrerequisiteCount(all, four.Id).ShouldBe(0);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, five.Id).ShouldBe(3);
    }

    [Fact]
    public void Partial_completion_changes_counts()
    {
        var (one, five, three, two, four, all) = Diamond();
        five.Status = TaskStatus.Completed; // 完成 5

        // 4 的等 N 从 4 → 3（5 完成不再计入；3,2,1 仍 Active）
        PrerequisiteGraph.IncompletePrerequisiteCount(all, four.Id).ShouldBe(3);
        // 解锁数仍 3（5,3,2 均无前置，「解锁」只看前置不看自身状态）
        PrerequisiteGraph.UnlockableChildCount(one, all).ShouldBe(3);

        three.Status = TaskStatus.Completed;
        two.Status = TaskStatus.Completed;
        // 5,3,2 全完成 → 4 解锁（解锁数 4）；4 只剩父 1 未完成
        PrerequisiteGraph.UnlockableChildCount(one, all).ShouldBe(4);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, four.Id).ShouldBe(1);
    }

    [Fact]
    public void Completed_parent_lowers_child_counts()
    {
        var (one, five, _, _, four, all) = Diamond();
        one.Status = TaskStatus.Completed; // 父 1 完成

        // 5 的等 N 从 1 → 0；4 的等 N 从 4 → 3（只剩 5,3,2——5 未完成）
        PrerequisiteGraph.IncompletePrerequisiteCount(all, five.Id).ShouldBe(0);
        PrerequisiteGraph.IncompletePrerequisiteCount(all, four.Id).ShouldBe(3);
    }

    [Fact]
    public void Deleted_or_missing_prerequisites_do_not_count_or_block()
    {
        var (one, five, _, _, four, all) = Diamond();
        five.DeletedAt = T0.AddMinutes(9); // 5 成墓碑
        four.PrerequisiteIds = [five.Id, Guid.NewGuid()]; // 墓碑 + 缺失 id

        // 墓碑/缺失不计入等 N（4 只剩父 1）；解锁判定视为满足
        PrerequisiteGraph.IncompletePrerequisiteCount(all, four.Id).ShouldBe(1);
        PrerequisiteGraph.HasBlockingPrerequisites(all, four).ShouldBeFalse();
    }

    // ===== 前置可做判定 =====

    [Fact]
    public void Step_actionable_requires_completed_parent_and_prerequisites()
    {
        var (one, five, three, two, four, all) = Diamond();

        // 默认：父 Active + 前置 Active → 不可做
        PrerequisiteGraph.IsStepActionable(four, one, all).ShouldBeFalse();

        // 前置全完成但父未完成 → 不可做
        five.Status = TaskStatus.Completed;
        three.Status = TaskStatus.Completed;
        two.Status = TaskStatus.Completed;
        PrerequisiteGraph.IsStepActionable(four, one, all).ShouldBeFalse();

        // 父完成但前置 Active → 不可做
        five.Status = TaskStatus.Active;
        three.Status = TaskStatus.Active;
        two.Status = TaskStatus.Active;
        one.Status = TaskStatus.Completed;
        PrerequisiteGraph.IsStepActionable(four, one, all).ShouldBeFalse();

        // 父完成 + 前置全完成 → 可做
        five.Status = TaskStatus.Completed;
        three.Status = TaskStatus.Completed;
        two.Status = TaskStatus.Completed;
        PrerequisiteGraph.IsStepActionable(four, one, all).ShouldBeTrue();
    }

    [Fact]
    public void Missing_or_deleted_prerequisite_does_not_block_actionable()
    {
        var (one, five, _, _, four, all) = Diamond();
        var dead = Make("已删步骤", T0.AddMinutes(6), one.Id, TaskKind.Step, deletedAt: T0.AddMinutes(9));
        four.PrerequisiteIds = [five.Id, dead.Id, Guid.NewGuid()]; // 墓碑 + 缺失 + 存活的 5

        five.Status = TaskStatus.Completed;
        one.Status = TaskStatus.Completed;
        PrerequisiteGraph.IsStepActionable(four, one, all.Append(dead).ToArray()).ShouldBeTrue();
    }

    [Fact]
    public void Actionable_without_parent_reference_treats_parent_condition_satisfied()
    {
        // 防御：parent 传 null（未解析）→ 父条件视为满足，只看前置
        var (_, five, three, two, four, all) = Diamond();
        five.Status = TaskStatus.Completed;
        three.Status = TaskStatus.Completed;
        two.Status = TaskStatus.Completed;
        PrerequisiteGraph.IsStepActionable(four, null, all).ShouldBeTrue();
    }

    // ===== 子步骤拓扑行序 =====

    [Fact]
    public void Topological_order_without_prerequisites_follows_updated_at()
    {
        var one = Make("1", T0);
        var a = Make("A", T0.AddMinutes(3), one.Id, TaskKind.Step);
        var b = Make("B", T0.AddMinutes(1), one.Id, TaskKind.Step);
        var c = Make("C", T0.AddMinutes(2), one.Id, TaskKind.Step);

        var order = PrerequisiteGraph.TopologicalOrderChildren(one, [one, a, b, c]);
        order.Select(t => t.Id).ShouldBe([b.Id, c.Id, a.Id]); // UpdatedAt 升序
    }

    [Fact]
    public void Topological_order_screenshot_case_layers_prerequisites_last()
    {
        var (one, five, three, two, four, all) = Diamond();

        var order = PrerequisiteGraph.TopologicalOrderChildren(one, all);
        order.Select(t => t.Id).ShouldBe([five.Id, three.Id, two.Id, four.Id]); // 子层 5,3,2 按 UpdatedAt，4 最后；根 1 不参与
    }

    [Fact]
    public void Topological_order_is_completion_aware()
    {
        // W@1:{Y}、X@2（无前置）、Y@3（无前置）——W 的 UpdatedAt 比 Y 早
        var parent = Make("父", T0);
        var y = Make("Y", T0.AddMinutes(3), parent.Id, TaskKind.Step);
        var w = Make("W", T0.AddMinutes(1), parent.Id, TaskKind.Step, prerequisiteIds: [y.Id]);
        var x = Make("X", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        var all = new[] { parent, w, x, y };

        // 全 Active：层 0 = X,Y；层 1 = W（被 Y 挡住，压到最后）
        PrerequisiteGraph.TopologicalOrderChildren(parent, all).Select(t => t.Id)
            .ShouldBe([x.Id, y.Id, w.Id]);

        // 完成 Y → W 的前置全完成，浮到层 0（按 UpdatedAt 排在最前）；纯边序 Kahn 不会这样排
        y.Status = TaskStatus.Completed;
        PrerequisiteGraph.TopologicalOrderChildren(parent, all).Select(t => t.Id)
            .ShouldBe([w.Id, x.Id, y.Id]);
    }

    [Fact]
    public void Topological_order_converges_on_dirty_cycle_data()
    {
        // 脏数据环（绕过校验手造）：A:{B}, B:{A}，加正常步骤 C —— 收敛输出不崩、不死循环
        var parent = Make("父", T0);
        var a = Make("A", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var b = Make("B", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        var c = Make("C", T0.AddMinutes(3), parent.Id, TaskKind.Step);
        a.PrerequisiteIds = [b.Id];
        b.PrerequisiteIds = [a.Id];

        var order = PrerequisiteGraph.TopologicalOrderChildren(parent, [parent, a, b, c]);
        order.Count.ShouldBe(3); // 全部输出
        order[0].Id.ShouldBe(c.Id); // C 无阻塞先出；A/B 环兜底按 UpdatedAt 追加在后
        order.Select(t => t.Id).ShouldBe([c.Id, a.Id, b.Id]);
    }
}
