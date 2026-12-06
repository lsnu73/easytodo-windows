using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core.Tests;

/// <summary>StepCurrentSelector：分步任务「当前步骤」推导（桌面组件折叠行，②）。</summary>
public class StepCurrentSelectorTests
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

    [Fact]
    public void Parent_without_step_children_returns_null()
    {
        var parent = Make("装修书房", T0);
        var other = Make("独立任务", T0.AddMinutes(1)); // 无父引用，与本任务无关

        StepCurrentSelector.Current(parent, new[] { parent, other }).ShouldBeNull();
    }

    [Fact]
    public void First_active_step_is_current()
    {
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step);

        var current = StepCurrentSelector.Current(parent, new[] { parent, s1, s2 });

        current.ShouldNotBeNull();
        current.Value.Step.ShouldBe(s1); // UpdatedAt 升序首个 Active
        current.Value.Index.ShouldBe(1);
        current.Value.Total.ShouldBe(2);
    }

    [Fact]
    public void Advances_to_next_step_after_earlier_completes()
    {
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step, TaskStatus.Completed);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step);

        var current = StepCurrentSelector.Current(parent, new[] { parent, s1, s2 });
        current.ShouldNotBeNull();

        current.Value.Step.ShouldBe(s2); // 前置完成 → 推进到下一个 Active
        current.Value.Index.ShouldBe(2);
        current.Value.Total.ShouldBe(2);
    }

    [Fact]
    public void All_steps_completed_returns_null()
    {
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step, TaskStatus.Completed);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step, TaskStatus.Completed);

        StepCurrentSelector.Current(parent, new[] { parent, s1, s2 }).ShouldBeNull(); // 父任务按普通行显示
    }

    [Fact]
    public void Link_children_are_ignored()
    {
        var parent = Make("装修书房", T0);
        var link = Make("设计参考图", T0.AddMinutes(1), parent.Id, TaskKind.Link); // 画布链前置，不是步骤
        var step = Make("量尺寸", T0.AddMinutes(2), parent.Id, TaskKind.Step);

        var current = StepCurrentSelector.Current(parent, new[] { parent, link, step });
        current.ShouldNotBeNull();

        current.Value.Step.ShouldBe(step); // Link 不参与排序也不计入总步数
        current.Value.Total.ShouldBe(1);
    }

    [Fact]
    public void Only_link_children_returns_null()
    {
        var parent = Make("装修书房", T0);
        var link = Make("设计参考图", T0.AddMinutes(1), parent.Id, TaskKind.Link);

        StepCurrentSelector.Current(parent, new[] { parent, link }).ShouldBeNull(); // 无 Step 子任务
    }

    [Fact]
    public void Deleted_steps_are_ignored()
    {
        var parent = Make("装修书房", T0);
        var deleted = Make("废弃步骤", T0.AddMinutes(1), parent.Id, TaskKind.Step,
            TaskStatus.Active, T0.AddMinutes(9)); // 已删除（墓碑），不参与
        var active = Make("量尺寸", T0.AddMinutes(2), parent.Id, TaskKind.Step);

        var current = StepCurrentSelector.Current(parent, new[] { parent, deleted, active });
        current.ShouldNotBeNull();

        current.Value.Step.ShouldBe(active);
        current.Value.Index.ShouldBe(1); // 删除步骤不占号
        current.Value.Total.ShouldBe(1); // 删除步骤不计入总步数
    }

    [Fact]
    public void Order_follows_updated_at_ascending_not_creation_order()
    {
        // 创建顺序与 UpdatedAt 顺序相反：步骤顺序只看 UpdatedAt 升序
        var parent = Make("装修书房", T0);
        var createdFirst = Make("先创建但后改", T0.AddMinutes(5), parent.Id, TaskKind.Step);
        var createdSecond = Make("后创建但先改", T0.AddMinutes(1), parent.Id, TaskKind.Step);

        var current = StepCurrentSelector.Current(parent, new[] { parent, createdFirst, createdSecond });
        current.ShouldNotBeNull();

        current.Value.Step.ShouldBe(createdSecond);
        current.Value.Index.ShouldBe(1);
        current.Value.Total.ShouldBe(2);
    }

    [Fact]
    public void Multiple_active_steps_pick_first_active_by_updated_at()
    {
        // 多个步骤同为 Active（乱序完成场景）：UpdatedAt 更早的 Active 步骤是当前步骤
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step, TaskStatus.Completed);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        var s3 = Make("刷漆", T0.AddMinutes(3), parent.Id, TaskKind.Step);

        var current = StepCurrentSelector.Current(parent, new[] { parent, s1, s2, s3 });
        current.ShouldNotBeNull();

        current.Value.Step.ShouldBe(s2);
        current.Value.Index.ShouldBe(2);
        current.Value.Total.ShouldBe(3);
    }

    // ===== 前置门控（2026-11-21 语义升级：首个「前置全完成且 Active」的步骤是当前步骤）=====

    [Fact]
    public void No_prerequisites_behaves_like_legacy()
    {
        // 回归：无前置边时与旧版完全一致——首个 Active 是当前步骤
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step);

        var current = StepCurrentSelector.Current(parent, new[] { parent, s1, s2 });
        current.ShouldNotBeNull();
        current.Value.Step.ShouldBe(s1);
        current.Value.Index.ShouldBe(1);
        current.Value.Total.ShouldBe(2);
    }

    [Fact]
    public void Blocked_step_skips_to_first_unblocked()
    {
        // s1 排最前但被 Active 门卫挡住 → 跳过 s1，首个可做的 gate 成为当前步骤（旧版会选 s1）
        var parent = Make("装修书房", T0);
        var s1 = Make("被挡步骤", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var gate = Make("先做的事", T0.AddMinutes(2), parent.Id, TaskKind.Step); // Active 门卫
        var s2 = Make("可做步骤", T0.AddMinutes(3), parent.Id, TaskKind.Step);
        s1.PrerequisiteIds = [gate.Id];

        var current = StepCurrentSelector.Current(parent, new[] { parent, s1, gate, s2 });
        current.ShouldNotBeNull();

        current.Value.Step.ShouldBe(gate);
        current.Value.Index.ShouldBe(2); // 步号按 UpdatedAt 排序位次
        current.Value.Total.ShouldBe(3);
    }

    [Fact]
    public void Completed_prerequisite_unblocks_step()
    {
        // 门卫完成 → 被前置的 s1 解锁为当前步骤
        var parent = Make("装修书房", T0);
        var gate = Make("先做的事", T0.AddMinutes(1), parent.Id, TaskKind.Step, TaskStatus.Completed);
        var s1 = Make("解锁步骤", T0.AddMinutes(2), parent.Id, TaskKind.Step, prerequisiteIds: [gate.Id]);

        var current = StepCurrentSelector.Current(parent, new[] { parent, gate, s1 });
        current.ShouldNotBeNull();
        current.Value.Step.ShouldBe(s1);
        current.Value.Index.ShouldBe(2);
        current.Value.Total.ShouldBe(2);
    }

    [Fact]
    public void All_blocked_falls_back_to_first_active()
    {
        // 全部 Active 步骤都被前置挡住（脏数据互环，绕过写校验）→ 回退首个 Active（保持旧体验，不空窗）
        var parent = Make("装修书房", T0);
        var s1 = Make("被挡一", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var s2 = Make("被挡二", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        s1.PrerequisiteIds = [s2.Id];
        s2.PrerequisiteIds = [s1.Id];

        var current = StepCurrentSelector.Current(parent, new[] { parent, s1, s2 });
        current.ShouldNotBeNull();
        current.Value.Step.ShouldBe(s1); // 回退首个 Active
        current.Value.Index.ShouldBe(1);
        current.Value.Total.ShouldBe(2);
    }

    [Fact]
    public void Missing_or_deleted_prerequisite_does_not_block()
    {
        // 前置缺失/已删除（墓碑）视为满足，不阻塞
        var parent = Make("装修书房", T0);
        var dead = Make("已删步骤", T0.AddMinutes(1), parent.Id, TaskKind.Step,
            TaskStatus.Active, T0.AddMinutes(9)); // 墓碑门卫
        var s1 = Make("引用墓碑的步骤", T0.AddMinutes(2), parent.Id, TaskKind.Step, prerequisiteIds: [dead.Id, Guid.NewGuid()]);

        var current = StepCurrentSelector.Current(parent, new[] { parent, dead, s1 });
        current.ShouldNotBeNull();
        current.Value.Step.ShouldBe(s1); // 墓碑/缺失前置不挡 → s1 可做
        current.Value.Index.ShouldBe(1); // 墓碑不占号：s1 是过滤后列表的第 1 位
        current.Value.Total.ShouldBe(1); // 墓碑不计入总步数
    }

    // ===== CollapseToCurrentSteps：未定时列表只保留当前步骤 =====

    [Fact]
    public void Collapse_replaces_parent_row_with_current_step_and_hides_later_steps()
    {
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        var all = new[] { parent, s1, s2 };

        var result = StepCurrentSelector.CollapseToCurrentSteps([parent, s1, s2], all);

        result.ToArray().ShouldBe([s1]);
    }

    [Fact]
    public void Collapse_advances_to_next_step_after_current_completes()
    {
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step, TaskStatus.Completed);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        var s3 = Make("刷漆", T0.AddMinutes(3), parent.Id, TaskKind.Step);
        var all = new[] { parent, s1, s2, s3 };

        var result = StepCurrentSelector.CollapseToCurrentSteps([parent, s2, s3], all);

        result.ToArray().ShouldBe([s2]); // 已完成的 s1 不在未定时列表；当前步骤推进到 s2
    }

    [Fact]
    public void Collapse_filters_step_rows_when_parent_is_not_in_rows()
    {
        var parent = Make("装修书房", T0);
        parent.DueAt = T0; // 父任务已定时，不在未定时列表
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        var all = new[] { parent, s1, s2 };

        var result = StepCurrentSelector.CollapseToCurrentSteps([s1, s2], all);

        result.ToArray().ShouldBe([s1]); // 只保留当前步骤，后续步骤隐藏
    }

    [Fact]
    public void Collapse_does_not_inject_a_current_step_that_is_absent_from_rows()
    {
        var parent = Make("装修书房", T0);
        var current = Make("当前步骤（已定时）", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        current.DueAt = T0.AddDays(1);
        var later = Make("后续步骤（未定时）", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        var all = new[] { parent, current, later };

        var result = StepCurrentSelector.CollapseToCurrentSteps([later], all);

        result.ShouldBeEmpty(); // 父任务不在候选中时，不为后续步骤补入已定时的当前步骤
    }

    [Fact]
    public void Collapse_respects_blocking_prerequisites_when_picking_current_step()
    {
        var parent = Make("装修书房", T0);
        var blocked = Make("被挡步骤", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var gate = Make("门卫步骤", T0.AddMinutes(2), parent.Id, TaskKind.Step);
        blocked.PrerequisiteIds = [gate.Id];
        var all = new[] { parent, blocked, gate };

        var result = StepCurrentSelector.CollapseToCurrentSteps([parent, blocked, gate], all);

        result.ToArray().ShouldBe([gate]); // 首个可做步骤是门卫，被挡步骤与更后步骤不显示
    }

    [Fact]
    public void Collapse_keeps_regular_tasks_in_their_original_order()
    {
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step);
        var first = Make("普通任务一", T0.AddMinutes(2));
        var second = Make("普通任务二", T0.AddMinutes(3));
        var all = new[] { parent, s1, first, second };

        var result = StepCurrentSelector.CollapseToCurrentSteps([first, parent, second], all);

        result.ToArray().ShouldBe([first, s1, second]);
    }

    [Fact]
    public void Collapse_keeps_parent_when_all_steps_are_completed()
    {
        var parent = Make("装修书房", T0);
        var s1 = Make("量尺寸", T0.AddMinutes(1), parent.Id, TaskKind.Step, TaskStatus.Completed);
        var s2 = Make("买板材", T0.AddMinutes(2), parent.Id, TaskKind.Step, TaskStatus.Completed);
        var all = new[] { parent, s1, s2 };

        var result = StepCurrentSelector.CollapseToCurrentSteps([parent], all);

        result.ToArray().ShouldBe([parent]); // 没有当前步骤时父任务按普通任务显示
    }
}
