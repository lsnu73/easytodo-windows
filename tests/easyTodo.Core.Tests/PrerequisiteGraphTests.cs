using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core.Tests;

/// <summary>PrerequisiteGraph：前置要求 DAG 的写校验（2026-11-21 放宽：不限同父/Kind/有父）与传递闭包查询。</summary>
public class PrerequisiteGraphTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 21, 9, 0, 0, TimeSpan.FromHours(8));

    /// <summary>TodoTask 是 record 且 Id/Title/DeviceId 为 required——测试统一补齐构造。</summary>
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

    /// <summary>截图核对用例：1(Active) → 5,3,2（父1的子步骤，无前置边）→ 4（前置边 4:{5,3,2}）。</summary>
    private static (TodoTask One, TodoTask Five, TodoTask Three, TodoTask Two, TodoTask Four, TodoTask[] All) Diamond()
    {
        var one = Make("1 装修书房", T0.AddMinutes(1));
        var five = Make("5 量尺寸", T0.AddMinutes(2), one.Id, TaskKind.Step);
        var three = Make("3 买板材", T0.AddMinutes(3), one.Id, TaskKind.Step);
        var two = Make("2 打柜子", T0.AddMinutes(4), one.Id, TaskKind.Step);
        var four = Make("4 刷漆", T0.AddMinutes(5), one.Id, TaskKind.Step);
        return (one, five, three, two, four, [one, five, three, two, four]);
    }

    // ===== 校验九连 =====

    [Fact]
    public void Valid_diamond_prerequisites_pass()
    {
        var (_, five, three, two, four, all) = Diamond();
        PrerequisiteGraph.ValidateSetPrerequisites(all, four.Id, [five.Id, three.Id, two.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.None);
    }

    [Fact]
    public void Self_prerequisite_rejected()
    {
        var (_, _, _, _, four, all) = Diamond();
        PrerequisiteGraph.ValidateSetPrerequisites(all, four.Id, [four.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.SelfReference);
    }

    [Fact]
    public void Duplicate_prerequisite_rejected()
    {
        var (_, five, _, _, four, all) = Diamond();
        PrerequisiteGraph.ValidateSetPrerequisites(all, four.Id, [five.Id, five.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.Duplicate);
    }

    [Fact]
    public void Missing_prerequisite_rejected()
    {
        var (_, _, _, _, four, all) = Diamond();
        PrerequisiteGraph.ValidateSetPrerequisites(all, four.Id, [Guid.NewGuid()])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.PrerequisiteMissing);
    }

    [Fact]
    public void Deleted_prerequisite_rejected()
    {
        var (one, five, _, _, four, all) = Diamond();
        var tombstone = Make("已删步骤", T0.AddMinutes(6), one.Id, TaskKind.Step, deletedAt: T0.AddMinutes(9));
        var withTombstone = all.Append(tombstone).ToArray();

        PrerequisiteGraph.ValidateSetPrerequisites(withTombstone, four.Id, [five.Id, tombstone.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.PrerequisiteDeleted);
    }

    [Fact]
    public void Cross_parent_prerequisite_allowed_since_canvas_relaxation()
    {
        var (_, five, _, _, four, all) = Diamond();
        var otherParent = Make("别的项目", T0.AddMinutes(1));
        var foreignStep = Make("别家步骤", T0.AddMinutes(2), otherParent.Id, TaskKind.Step);
        var withForeign = all.Append(otherParent).Append(foreignStep).ToArray();

        // 2026-11-21 画布化放宽：跨父前置合法（画布是跨树 DAG 编辑面）
        PrerequisiteGraph.ValidateSetPrerequisites(withForeign, four.Id, [five.Id, foreignStep.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.None);
    }

    [Fact]
    public void Non_step_and_parent_prerequisites_allowed_since_canvas_relaxation()
    {
        var (one, _, _, _, four, all) = Diamond();
        var linkSibling = Make("画布链节点", T0.AddMinutes(6), one.Id, TaskKind.Link); // 同父但 Kind=Link
        var withLink = all.Append(linkSibling).ToArray();

        // Kind=Link 的兄弟可以作前置（画布卡片默认 Kind=Link）
        PrerequisiteGraph.ValidateSetPrerequisites(withLink, four.Id, [linkSibling.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.None);
        // 父任务本身可以作前置
        PrerequisiteGraph.ValidateSetPrerequisites(withLink, four.Id, [one.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.None);
        // 父任务本身（Kind=Link）也可以作为目标设置前置
        PrerequisiteGraph.ValidateSetPrerequisites(withLink, one.Id, [four.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.None);
    }

    [Fact]
    public void Top_level_target_without_parent_allowed()
    {
        var (_, five, _, _, _, all) = Diamond();
        // 顶层任务（无父）可以设置前置——画布摆放的任务多为顶层
        var rootTask = Make("顶层任务", T0.AddMinutes(1));
        var withRoot = all.Append(rootTask).ToArray();
        PrerequisiteGraph.ValidateSetPrerequisites(withRoot, rootTask.Id, [five.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.None);
    }

    [Fact]
    public void Flat_canvas_dag_scenario_valid()
    {
        // 参考图场景（2026-11-21）：全顶层 Link 任务，1→{4,3,2}→5 六条前置边全部合法
        var one = Make("1", T0.AddMinutes(1));
        var four = Make("4", T0.AddMinutes(2), prerequisiteIds: [one.Id]);
        var three = Make("3", T0.AddMinutes(3), prerequisiteIds: [one.Id]);
        var two = Make("2", T0.AddMinutes(4), prerequisiteIds: [one.Id]);
        var five = Make("5", T0.AddMinutes(5), prerequisiteIds: [four.Id, three.Id, two.Id]);
        var all = new[] { one, four, three, two, five };

        foreach (var (target, prereqs) in new[] { (four, new[] { one.Id }), (three, new[] { one.Id }), (two, new[] { one.Id }), (five, new[] { four.Id, three.Id, two.Id }) })
            PrerequisiteGraph.ValidateSetPrerequisites(all, target.Id, prereqs)
                .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.None);

        // 反向回边 1:{5} → 成环
        PrerequisiteGraph.ValidateSetPrerequisites(all, one.Id, [five.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.Cycle);
    }

    [Fact]
    public void Two_node_cycle_rejected()
    {
        var (one, five, three, _, _, _) = Diamond();
        five.PrerequisiteIds = [three.Id]; // 5 已前置 3
        // 3 再前置 5 → A→B→A 成环
        PrerequisiteGraph.ValidateSetPrerequisites([one, five, three], three.Id, [five.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.Cycle);
    }

    [Fact]
    public void Long_chain_back_edge_rejected()
    {
        var (one, five, three, two, four, _) = Diamond();
        // 既有链 4→2→3→5（4 前置 2，2 前置 3，3 前置 5），再让 5 前置 4 → 长链回环
        four.PrerequisiteIds = [two.Id];
        two.PrerequisiteIds = [three.Id];
        three.PrerequisiteIds = [five.Id];

        PrerequisiteGraph.ValidateSetPrerequisites([one, five, three, two, four], five.Id, [four.Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.Cycle);
    }

    [Fact]
    public void Over_deep_chain_defensively_rejected_as_cycle()
    {
        // 70 个兄弟步骤串成合法长链 t1←t2←…←t70；超过 MaxDepth=64 的链防御性按环拒绝（与 ValidateSetParent 同口径）
        var parent = Make("深链父", T0);
        var chain = Enumerable.Range(1, 70)
            .Select(i => Make($"t{i}", T0.AddMinutes(i), parent.Id, TaskKind.Step))
            .ToArray();
        for (var i = 1; i < chain.Length; i++)
            chain[i].PrerequisiteIds = [chain[i - 1].Id];

        var tasks = chain.Append(parent).ToArray();
        var last = chain[^1];
        last.PrerequisiteIds = []; // 待写入的新边：t70 前置 t69
        PrerequisiteGraph.ValidateSetPrerequisites(tasks, last.Id, [chain[^2].Id])
            .ShouldBe(PrerequisiteGraph.SetPrerequisitesError.Cycle);
    }

    // ===== 传递闭包 =====

    [Fact]
    public void Transitive_prerequisites_collect_whole_closure_in_dfs_order()
    {
        var (_, five, three, two, four, all) = Diamond();
        four.PrerequisiteIds = [five.Id, three.Id, two.Id];
        two.PrerequisiteIds = [five.Id]; // 2 前置 5 → 4 的闭包含 5,3,2（5 只出现一次）

        var closure = PrerequisiteGraph.TransitivePrerequisites(all, four.Id);
        closure.ShouldBe([five.Id, three.Id, two.Id]); // DFS 前序，前置列表顺序优先；闭包不含父任务（父链走 AncestorIds）
    }

    [Fact]
    public void Transitive_prerequisites_traverse_through_deleted_but_can_filter()
    {
        var (one, five, three, _, _, _) = Diamond();
        five.DeletedAt = T0.AddMinutes(9); // 5 成墓碑，但它仍前置 3
        five.PrerequisiteIds = [three.Id];
        var target = Make("6", T0.AddMinutes(5), one.Id, TaskKind.Step, prerequisiteIds: [five.Id]);
        var tasks = new[] { one, five, three, target };

        // 默认过滤墓碑：只剩 3
        PrerequisiteGraph.TransitivePrerequisites(tasks, target.Id)
            .ShouldBe([three.Id]);
        // 保留原始引用（诊断/同步视角）：墓碑本身也出现
        PrerequisiteGraph.TransitivePrerequisites(tasks, target.Id, includeUnavailable: true)
            .ShouldBe([five.Id, three.Id]);
    }

    [Fact]
    public void Transitive_prerequisites_survive_dirty_cycle_data()
    {
        // 脏数据环（绕过校验手造）：闭包查询收敛不崩、不重复
        var (one, five, three, _, _, _) = Diamond();
        five.PrerequisiteIds = [three.Id];
        three.PrerequisiteIds = [five.Id];

        var closure = PrerequisiteGraph.TransitivePrerequisites([one, five, three], five.Id);
        closure.Count.ShouldBe(1);
        closure.ShouldContain(three.Id);
    }

    // ===== 反向后置闭包 / 就绪分层（2026-11-21 画布 DAG 投影共用：详情时间线 + 画布背纸）=====

    [Fact]
    public void Transitive_dependents_collect_reverse_closure()
    {
        var (one, five, three, two, four, all) = Diamond();
        four.PrerequisiteIds = [five.Id, three.Id, two.Id]; // 4 前置 {5,3,2}
        // 5 的后置 = {4}；1 无前置边 → 后置空；4 无后置 → 空
        PrerequisiteGraph.TransitiveDependents(all, five.Id).ShouldBe([four.Id]);
        PrerequisiteGraph.TransitiveDependents(all, one.Id).ShouldBe([]);
        PrerequisiteGraph.TransitiveDependents(all, four.Id).ShouldBe([]);
    }

    [Fact]
    public void Transitive_dependents_flat_dag_transitive()
    {
        var one = Make("1", T0.AddMinutes(1));
        var four = Make("4", T0.AddMinutes(2), prerequisiteIds: [one.Id]);
        var three = Make("3", T0.AddMinutes(3), prerequisiteIds: [one.Id]);
        var two = Make("2", T0.AddMinutes(4), prerequisiteIds: [one.Id]);
        var five = Make("5", T0.AddMinutes(5), prerequisiteIds: [four.Id, three.Id, two.Id]);
        var all = new[] { one, four, three, two, five };

        // 1 → {4,3,2} → 5：1 的反向闭包含直接与传递后置（5 以 4 为前置）
        var deps = PrerequisiteGraph.TransitiveDependents(all, one.Id);
        deps.Count.ShouldBe(4);
        deps.ShouldContain(four.Id);
        deps.ShouldContain(three.Id);
        deps.ShouldContain(two.Id);
        deps.ShouldContain(five.Id);
        PrerequisiteGraph.TransitiveDependents(all, four.Id).ShouldBe([five.Id]);
    }

    [Fact]
    public void Layer_topological_order_layers_by_readiness()
    {
        var one = Make("1", T0.AddMinutes(1));
        var four = Make("4", T0.AddMinutes(2), prerequisiteIds: [one.Id]);
        var three = Make("3", T0.AddMinutes(3), prerequisiteIds: [one.Id]);
        var two = Make("2", T0.AddMinutes(4), prerequisiteIds: [one.Id]);
        var five = Make("5", T0.AddMinutes(5), prerequisiteIds: [four.Id, three.Id, two.Id]);
        var all = new[] { one, four, three, two, five };

        var layers = PrerequisiteGraph.LayerTopologicalOrder(all);
        layers.Count.ShouldBe(3);
        layers[0].Select(t => t.Id).ShouldBe([one.Id]);
        layers[1].Select(t => t.Id).ShouldBe([four.Id, three.Id, two.Id]); // 层内 UpdatedAt 升序
        layers[2].Select(t => t.Id).ShouldBe([five.Id]);
    }

    [Fact]
    public void Layer_topological_order_ignores_out_of_set_prerequisites()
    {
        // 集合只有 {4,5}：5 的前置 1 在集合外 → 不参与排序，5 与 4 同层（与 TopologicalOrderChildren.Ready 同口径）
        var one = Make("1", T0);
        var four = Make("4", T0.AddMinutes(1));
        var five = Make("5", T0.AddMinutes(2), prerequisiteIds: [one.Id]);
        var layers = PrerequisiteGraph.LayerTopologicalOrder(new[] { four, five });
        layers.Count.ShouldBe(1);
        layers[0].Select(t => t.Id).ShouldBe([four.Id, five.Id]);
    }

    [Fact]
    public void Layer_topological_order_converges_on_dirty_cycle()
    {
        // 脏数据环（绕过校验手造）：收敛输出不崩、不死循环
        var a = Make("A", T0.AddMinutes(1));
        var b = Make("B", T0.AddMinutes(2));
        a.PrerequisiteIds = [b.Id];
        b.PrerequisiteIds = [a.Id];
        var layers = PrerequisiteGraph.LayerTopologicalOrder(new[] { a, b });
        layers.Count.ShouldBe(1);
        layers[0].Count.ShouldBe(2);
    }

    [Fact]
    public void Connected_component_collects_both_directions()
    {
        // 线性链 A→B→C→D：从任一成员出发都收整族（2026-11-22 详情 DAG 时间线/列表序号/画布放置共用口径）
        var a = Make("A", T0.AddMinutes(1));
        var b = Make("B", T0.AddMinutes(2));
        var c = Make("C", T0.AddMinutes(3));
        var d = Make("D", T0.AddMinutes(4));
        a.PrerequisiteIds = [];
        b.PrerequisiteIds = [a.Id];
        c.PrerequisiteIds = [b.Id];
        d.PrerequisiteIds = [c.Id];
        var outsider = Make("无关", T0.AddMinutes(5));
        var tasks = new[] { a, b, c, d, outsider };

        foreach (var seed in new[] { a.Id, b.Id, c.Id, d.Id })
        {
            var comp = PrerequisiteGraph.ConnectedComponent(tasks, seed);
            comp.Count.ShouldBe(4);
            comp.ShouldContain(a.Id);
            comp.ShouldContain(b.Id);
            comp.ShouldContain(c.Id);
            comp.ShouldContain(d.Id);
            comp.ShouldNotContain(outsider.Id);
        }
    }

    [Fact]
    public void Connected_component_skips_tombstones_and_singletons()
    {
        // 墓碑/缺失前置不进族；无任何前置边的任务族=自身
        var a = Make("A", T0);
        var dead = Make("墓碑", T0);
        dead.DeletedAt = T0;
        a.PrerequisiteIds = [dead.Id];
        var solo = Make("孤立", T0);
        var tasks = new[] { a, dead, solo };

        PrerequisiteGraph.ConnectedComponent(tasks, a.Id).ShouldBe([a.Id]);
        PrerequisiteGraph.ConnectedComponent(tasks, solo.Id).ShouldBe([solo.Id]);
    }

    [Fact]
    public void Ancestor_chain_walks_to_root()
    {
        var (one, five, _, _, _, _) = Diamond();
        var grand = Make("祖父", T0);
        one.ParentTaskId = grand.Id;
        var tasks = new[] { grand, one, five };

        PrerequisiteGraph.AncestorIds(tasks, five.Id).ShouldBe([one.Id, grand.Id]);
        PrerequisiteGraph.AncestorIds(tasks, one.Id).ShouldBe([grand.Id]);
        PrerequisiteGraph.AncestorIds(tasks, grand.Id).ShouldBe([]);
    }
}
