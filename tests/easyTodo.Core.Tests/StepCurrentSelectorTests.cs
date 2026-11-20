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
        TaskStatus status = TaskStatus.Active, DateTimeOffset? deletedAt = null) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        ParentTaskId = parentId,
        Kind = kind,
        Status = status,
        DeletedAt = deletedAt,
        UpdatedAt = updatedAt,
        DeviceId = "test-device",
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
}
