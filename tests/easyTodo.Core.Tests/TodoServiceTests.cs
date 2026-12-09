using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Scheduling;
using easyTodo.Core.Storage;
using easyTodo.Core.Sync;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core.Tests;

/// <summary>TodoService：增删改查 / 五视图 / 完成滚动 / 级联墓碑（开发文档 5、7.1、10.4）。</summary>
public class TodoServiceTests : IDisposable
{
    private readonly string _dir;
    private readonly FakeTimeProvider _clock;
    private readonly TodoService _service;

    public TodoServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "easytodo-tests-" + Guid.NewGuid().ToString("N"));
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.FromHours(8))); // 周三
        _clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8"));
        _service = new TodoService(new JsonFileStore(Path.Combine(_dir, "tasks.json")), _clock, "test-device");
    }

    public void Dispose() => TryDelete(_dir);

    private static void TryDelete(string path)
    {
        try { Directory.Delete(path, true); } catch (IOException) { }
    }

    [Fact]
    public async Task Save_failure_keeps_memory_change_and_next_success_persists_it()
    {
        var task = await _service.AddAsync("before", null);
        var tmpPath = Path.Combine(_dir, "tasks.json.tmp");
        Directory.CreateDirectory(tmpPath);

        var error = await Record.ExceptionAsync(() => _service.UpdateAsync(task.Id, t => t.Title = "after"));
        Directory.Delete(tmpPath);

        error.ShouldNotBeNull();
        _service.All().Single().Title.ShouldBe("after");
        await _service.UpdateAsync(task.Id, t => t.Title = "final");
        var reloaded = new TodoService(new JsonFileStore(Path.Combine(_dir, "tasks.json")), _clock, "test-device");
        reloaded.All().Single().Title.ShouldBe("final");
    }

    [Fact]
    public async Task Add_sets_defaults_and_marks_device()
    {
        var task = await _service.AddAsync("  给绿萝浇水  ", _clock.GetLocalNow().AddHours(2));

        task.Title.ShouldBe("给绿萝浇水");
        task.Status.ShouldBe(TaskStatus.Active);
        task.DeviceId.ShouldBe("test-device");
        task.Reminder!.Mode.ShouldBe(ReminderMode.OnTime);
        task.ReminderAt.ShouldNotBeNull();
        task.UpdatedAt.ShouldBe(_clock.GetLocalNow());
        task.ParentTaskId.ShouldBeNull();
    }

    [Fact]
    public async Task Add_stores_details_note()
    {
        var task = await _service.AddAsync("准备分享会", null, note: "先写大纲，再整理参考资料");

        task.Note.ShouldBe("先写大纲，再整理参考资料");
        _service.All().Single(t => t.Id == task.Id).Note.ShouldBe("先写大纲，再整理参考资料");
    }

    [Fact]
    public async Task Add_without_due_has_no_reminder()
    {
        var task = await _service.AddAsync("买食材", null);
        task.Reminder.ShouldBeNull();
        task.ReminderAt.ShouldBeNull();
    }

    [Fact]
    public async Task Add_with_empty_title_falls_back()
    {
        var task = await _service.AddAsync("   ", null);
        task.Title.ShouldBe("（无标题）");
    }

    [Fact]
    public async Task Update_mutates_and_recomputes_reminder_at()
    {
        var task = await _service.AddAsync("牙医复诊", null);
        var due = _clock.GetLocalNow().AddDays(1).AddHours(5);

        await _service.UpdateAsync(task.Id, t =>
        {
            t.DueAt = due;
            t.Reminder = new ReminderRule(ReminderMode.Before1Hour);
        });

        var updated = _service.All().Single(t => t.Id == task.Id);
        updated.DueAt.ShouldBe(due);
        updated.ReminderAt.ShouldBe(due.AddHours(-1));
    }

    [Fact]
    public async Task Snooze_reminder_adds_time_without_recomputing_rule()
    {
        var due = _clock.GetLocalNow().AddHours(1);
        var task = await _service.AddAsync("牙医复诊", due);
        var reminderAt = task.ReminderAt!.Value;

        await _service.SnoozeReminderAsync(task.Id, TimeSpan.FromMinutes(15));

        var updated = _service.All().Single(t => t.Id == task.Id);
        updated.ReminderAt.ShouldBe(reminderAt.AddMinutes(15));
        updated.DueAt.ShouldBe(due);
        updated.Reminder.ShouldBe(task.Reminder);
        var reloaded = new TodoService(new JsonFileStore(Path.Combine(_dir, "tasks.json")), _clock, "test-device");
        reloaded.All().Single(t => t.Id == task.Id).ReminderAt.ShouldBe(reminderAt.AddMinutes(15));
    }

    [Fact]
    public async Task Complete_simple_task_marks_completed()
    {
        var task = await _service.AddAsync("读完第 6 章", null);
        await _service.CompleteAsync(task.Id);
        _service.All().Single(t => t.Id == task.Id).Status.ShouldBe(TaskStatus.Completed);
    }

    [Fact]
    public async Task Complete_daily_task_rolls_to_next_day_and_stays_active()
    {
        var due = new DateTimeOffset(2026, 11, 18, 8, 30, 0, TimeSpan.FromHours(8));
        var task = await _service.AddAsync("晨跑 5 公里", due);
        await _service.UpdateAsync(task.Id, t => t.Recurrence = RecurrenceRule.Daily);

        await _service.CompleteAsync(task.Id);

        var rolled = _service.All().Single(t => t.Id == task.Id);
        rolled.Status.ShouldBe(TaskStatus.Active);
        rolled.DueAt.ShouldBe(due.AddDays(1));
        rolled.ReminderAt.ShouldBe(due.AddDays(1));
    }

    [Fact]
    public async Task Complete_workdays_task_skips_weekend()
    {
        // 2026-11-18 是周三：完成后应滚到周四 11-19
        var due = new DateTimeOffset(2026, 11, 18, 19, 0, 0, TimeSpan.FromHours(8));
        var task = await _service.AddAsync("健身房 · 背部训练", due);
        await _service.UpdateAsync(task.Id, t => t.Recurrence = RecurrenceRule.WorkdaysOnly);

        await _service.CompleteAsync(task.Id);

        _service.All().Single(t => t.Id == task.Id).DueAt.ShouldBe(due.AddDays(1));
    }

    [Fact]
    public async Task Complete_friday_workdays_task_rolls_to_monday()
    {
        // 2026-11-20 是周五：只工作日 → 下周一 11-23
        var due = new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.FromHours(8));
        var task = await _service.AddAsync("工作日任务", due);
        await _service.UpdateAsync(task.Id, t => t.Recurrence = RecurrenceRule.WorkdaysOnly);

        await _service.CompleteAsync(task.Id);

        _service.All().Single(t => t.Id == task.Id).DueAt.ShouldBe(due.AddDays(3));
    }

    [Fact]
    public async Task Complete_monthly_task_clamps_month_end()
    {
        // 1/31 每月 → 2/28
        var due = new DateTimeOffset(2027, 1, 31, 9, 0, 0, TimeSpan.FromHours(8));
        var task = await _service.AddAsync("月度报销", due);
        await _service.UpdateAsync(task.Id, t => t.Recurrence = RecurrenceRule.Monthly);

        await _service.CompleteAsync(task.Id);

        var rolled = _service.All().Single(t => t.Id == task.Id).DueAt!.Value;
        rolled.Month.ShouldBe(2);
        rolled.Day.ShouldBe(28);
    }

    [Fact]
    public async Task Skip_occurrence_advances_and_stays_active()
    {
        // 「仅删除当前这一条」= 跳过本次：DueAt 推进到下一次，任务保留继续重复
        var due = new DateTimeOffset(2026, 11, 18, 8, 30, 0, TimeSpan.FromHours(8));
        var task = await _service.AddAsync("每日打卡", due);
        await _service.UpdateAsync(task.Id, t => t.Recurrence = RecurrenceRule.Daily);

        var skipped = await _service.SkipOccurrenceAsync(task.Id);

        skipped.ShouldBeTrue();
        var rolled = _service.All().Single(t => t.Id == task.Id);
        rolled.Status.ShouldBe(TaskStatus.Active);
        rolled.Recurrence.ShouldBe(RecurrenceRule.Daily);
        rolled.DueAt.ShouldBe(due.AddDays(1));
        rolled.ReminderAt.ShouldBe(due.AddDays(1));
        rolled.DeletedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Skip_returns_false_for_non_recurring()
    {
        // 非重复任务无可跳过实例 → false 且任务保留（App 层据此回退整条删除）
        var task = await _service.AddAsync("一次性任务", null);

        var skipped = await _service.SkipOccurrenceAsync(task.Id);

        skipped.ShouldBeFalse();
        var kept = _service.All().Single(t => t.Id == task.Id);
        kept.DeletedAt.ShouldBeNull();
        kept.Recurrence.ShouldBe(RecurrenceRule.None);
    }

    [Fact]
    public async Task Stop_recurrence_keeps_current_instance()
    {
        // 「删除未来所有的待办」= 保留当前实例，仅终止重复
        var due = new DateTimeOffset(2026, 11, 18, 8, 30, 0, TimeSpan.FromHours(8));
        var task = await _service.AddAsync("每日打卡", due);
        await _service.UpdateAsync(task.Id, t => t.Recurrence = RecurrenceRule.Daily);

        await _service.StopRecurrenceAsync(task.Id);

        var stopped = _service.All().Single(t => t.Id == task.Id);
        stopped.Recurrence.ShouldBe(RecurrenceRule.None);
        stopped.DueAt.ShouldBe(due);
        stopped.Status.ShouldBe(TaskStatus.Active);
        stopped.DeletedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Delete_marks_tombstone_and_cascades_descendants()
    {
        var parent = await _service.AddAsync("准备分享会", null);
        var child = await _service.AddAsync("写大纲", null, parent.Id);

        await _service.DeleteAsync(parent.Id);

        var p = _service.All().Single(t => t.Id == parent.Id);
        var c = _service.All().Single(t => t.Id == child.Id);
        p.DeletedAt.ShouldNotBeNull();
        c.DeletedAt.ShouldNotBeNull();
        _service.Query(TaskViewFilter.Deleted).ShouldContain(p);
        _service.Query(TaskViewFilter.Deleted).ShouldContain(c);
    }

    [Fact]
    public async Task Restore_clears_tombstone()
    {
        var task = await _service.AddAsync("误删", null);
        await _service.DeleteAsync(task.Id);
        await _service.RestoreAsync(task.Id);
        var restored = _service.All().Single(t => t.Id == task.Id);
        restored.DeletedAt.ShouldBeNull();
    }

    [Fact]
    public async Task SetParent_rejects_cycle_and_self_reference()
    {
        var a = await _service.AddAsync("A", null);
        var b = await _service.AddAsync("B", null, a.Id);

        // B → A 会成环（A 已是 B 的父）
        await Should.ThrowAsync<InvalidOperationException>(() => _service.SetParentAsync(a.Id, b.Id));
        // 自引用
        await Should.ThrowAsync<InvalidOperationException>(() => _service.SetParentAsync(a.Id, a.Id));
        // 正常设置
        await _service.SetParentAsync(b.Id, null);
        _service.All().Single(t => t.Id == b.Id).ParentTaskId.ShouldBeNull();
    }

    [Fact]
    public void Query_undated_collects_active_without_due()
    {
        // 「未定时」纸收集没有指定时间的活动待办；今天纸不再含未定时活动任务
        var undated = _service.AddAsync("随时做", null).GetAwaiter().GetResult();
        var tomorrow = _service.AddAsync("明天的", _clock.GetLocalNow().AddDays(1)).GetAwaiter().GetResult();
        var doneUndated = _service.AddAsync("完成的随时", null).GetAwaiter().GetResult();
        _service.CompleteAsync(doneUndated.Id).Wait();

        var undatedView = _service.Query(TaskViewFilter.Undated);
        undatedView.ShouldContain(undated);
        undatedView.ShouldNotContain(tomorrow);
        undatedView.ShouldNotContain(doneUndated);

        var today = _service.Query(TaskViewFilter.Today);
        today.ShouldNotContain(undated);
        today.ShouldNotContain(tomorrow);
    }

    [Fact]
    public void Query_today_completed_attribution()
    {
        // 已完成归属：今天到期/未定时/未来提前完成 → 今天；截止日在过去 → 该历史日（不进今天）
        var doneToday = _service.AddAsync("今天完成", _clock.GetLocalNow()).GetAwaiter().GetResult();
        var doneFuture = _service.AddAsync("未来提前完成", _clock.GetLocalNow().AddDays(3)).GetAwaiter().GetResult();
        var donePast = _service.AddAsync("历史完成", _clock.GetLocalNow().AddDays(-2)).GetAwaiter().GetResult();
        var doneUndated = _service.AddAsync("随时完成", null).GetAwaiter().GetResult();
        foreach (var t in new[] { doneToday, doneFuture, donePast, doneUndated })
            _service.CompleteAsync(t.Id).Wait();

        var today = _service.Query(TaskViewFilter.Today);
        today.ShouldContain(doneToday);
        today.ShouldContain(doneFuture);
        today.ShouldContain(doneUndated);
        today.ShouldNotContain(donePast);
    }

    [Fact]
    public void Query_excludes_deleted()
    {
        var gone = _service.AddAsync("已删除", _clock.GetLocalNow()).GetAwaiter().GetResult();
        _service.DeleteAsync(gone.Id).Wait();

        _service.Query(TaskViewFilter.Today).ShouldNotContain(t => t.Id == gone.Id);
        _service.Query(TaskViewFilter.Deleted).ShouldContain(t => t.Id == gone.Id);
    }

    [Fact]
    public async Task Query_next7days_sorted_by_due()
    {
        var later = await _service.AddAsync("三天后", _clock.GetLocalNow().AddDays(3));
        var sooner = await _service.AddAsync("一天后", _clock.GetLocalNow().AddDays(1));

        var week = _service.Query(TaskViewFilter.Next7Days).ToList();

        week.IndexOf(week.Single(t => t.Id == sooner.Id)).ShouldBeLessThan(week.IndexOf(week.Single(t => t.Id == later.Id)));
    }

    [Fact]
    public async Task Data_survives_service_restart()
    {
        var task = await _service.AddAsync("重启不丢", null);

        var fresh = new TodoService(new JsonFileStore(Path.Combine(_dir, "tasks.json")), _clock, "test-device");
        var loaded = fresh.All().Single(t => t.Id == task.Id);
        loaded.Title.ShouldBe("重启不丢");
    }

    // ===== 前置要求写路径（2026-11-21 任务3：分步任务前置要求 DAG）=====

    /// <summary>截图核对用例的 TodoService 搭建：1(Active) → 5,3,2（父1的子步骤）→ 4（前置边 4:{5,3,2}）。</summary>
    private async Task<(TodoTask One, TodoTask Five, TodoTask Three, TodoTask Two, TodoTask Four)> AddDiamondAsync()
    {
        var one = await _service.AddAsync("1 装修书房", null);
        var five = await _service.AddAsync("5 量尺寸", null, one.Id, TaskKind.Step);
        var three = await _service.AddAsync("3 买板材", null, one.Id, TaskKind.Step);
        var two = await _service.AddAsync("2 打柜子", null, one.Id, TaskKind.Step);
        var four = await _service.AddAsync("4 刷漆", null, one.Id, TaskKind.Step);
        await _service.SetPrerequisitesAsync(four.Id, [five.Id, three.Id, two.Id]);
        return (one, five, three, two, four);
    }

    /// <summary>TasksChangedMessage 捕获器（弱引用 messenger，测试结束后 unregister）。</summary>
    internal sealed class BroadcastCatcher : IRecipient<TasksChangedMessage>
    {
        public int Count { get; private set; }
        public void Receive(TasksChangedMessage message) => Count++;
        public int Take() => Count;
    }

    [Fact]
    public async Task SetPrerequisites_persists_broadcasts_and_refreshes_lww()
    {
        var (_, five, three, two, four) = await AddDiamondAsync();

        // 重新指定为 {2,5}（顺序可换；重复项由校验拒绝，服务层去重保序仅作防御）
        _clock.Advance(TimeSpan.FromMinutes(5));
        await _service.SetPrerequisitesAsync(four.Id, [two.Id, five.Id]);

        var stored = _service.All().Single(t => t.Id == four.Id);
        stored.PrerequisiteIds.ShouldBe(new[] { two.Id, five.Id }); // 保序写入
        stored.UpdatedAt.ShouldBe(_clock.GetLocalNow());
        stored.DeviceId.ShouldBe("test-device");

        // 落盘：新实例重读文件
        var fresh = new TodoService(new JsonFileStore(Path.Combine(_dir, "tasks.json")), _clock, "test-device");
        fresh.All().Single(t => t.Id == four.Id).PrerequisiteIds.ShouldBe(new[] { two.Id, five.Id });

        // 广播：TasksChangedMessage（INV-001）
        var catcher = new BroadcastCatcher();
        WeakReferenceMessenger.Default.Register<TasksChangedMessage>(catcher);
        try
        {
            await _service.SetPrerequisitesAsync(four.Id, [three.Id]);
            catcher.Take().ShouldBe(1);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<TasksChangedMessage>(catcher);
        }
    }

    [Fact]
    public async Task SetPrerequisites_can_clear_all_prerequisites()
    {
        var (_, _, _, _, four) = await AddDiamondAsync();
        await _service.SetPrerequisitesAsync(four.Id, []);
        _service.All().Single(t => t.Id == four.Id).PrerequisiteIds.ShouldBe([]);
    }

    [Fact]
    public async Task SetPrerequisites_rejects_invalid_configurations()
    {
        var (one, five, three, two, four) = await AddDiamondAsync();

        // 自前置 → 环
        await Should.ThrowAsync<InvalidOperationException>(() => _service.SetPrerequisitesAsync(four.Id, [four.Id]));
        // A→B 已存在（four:{five,three,two}），反向 three:{four} → 成环
        await Should.ThrowAsync<InvalidOperationException>(() => _service.SetPrerequisitesAsync(three.Id, [four.Id]));
        // 跨父前置（2026-11-21 放宽：合法，画布跨树连线共用此写路径；整体替换为 {5,他}）
        var otherParent = await _service.AddAsync("别的项目", null);
        var foreignStep = await _service.AddAsync("别家步骤", null, otherParent.Id, TaskKind.Step);
        await _service.SetPrerequisitesAsync(four.Id, [five.Id, foreignStep.Id]);
        _service.All().Single(t => t.Id == four.Id).PrerequisiteIds.ShouldBe(new[] { five.Id, foreignStep.Id });
        // 已删除前置
        await _service.DeleteAsync(two.Id);
        await Should.ThrowAsync<InvalidOperationException>(() => _service.SetPrerequisitesAsync(four.Id, [two.Id]));
        // 父任务本身作前置（非 Step）→ 放宽后合法（整体替换为 {1}）
        await _service.SetPrerequisitesAsync(four.Id, [one.Id]);
        _service.All().Single(t => t.Id == four.Id).PrerequisiteIds.ShouldBe(new[] { one.Id });
        // 目标任务不存在
        await Should.ThrowAsync<KeyNotFoundException>(() => _service.SetPrerequisitesAsync(Guid.NewGuid(), []));

        // 非法配置绝不落盘：four 的前置仍是最后一次合法写入 {1}
        _service.All().Single(t => t.Id == four.Id).PrerequisiteIds.ShouldBe(new[] { one.Id });
    }

    [Fact]
    public async Task CompleteWithPrerequisites_completes_whole_closure()
    {
        var (one, five, three, two, four) = await AddDiamondAsync();
        _clock.Advance(TimeSpan.FromMinutes(1));

        // 闭包 = 前置传递闭包 {5,3,2} ∪ 父祖先链 {1} ∪ 自身 {4} → 全部完成
        var completed = await _service.CompleteWithPrerequisitesAsync(four.Id);

        completed.ShouldBe(5);
        foreach (var t in new[] { one, five, three, two, four })
            _service.All().Single(x => x.Id == t.Id).Status.ShouldBe(TaskStatus.Completed);
    }

    [Fact]
    public async Task CompleteWithPrerequisites_skips_already_completed()
    {
        var (_, five, three, two, four) = await AddDiamondAsync();
        await _service.CompleteAsync(five.Id); // 5 已完成
        _clock.Advance(TimeSpan.FromMinutes(1));

        var completed = await _service.CompleteWithPrerequisitesAsync(four.Id);

        completed.ShouldBe(4); // 3,2,1,4 完成；5 跳过
        _service.All().Single(t => t.Id == five.Id).Status.ShouldBe(TaskStatus.Completed);
    }

    [Fact]
    public async Task CompleteWithPrerequisites_unknown_task_throws()
    {
        await Should.ThrowAsync<KeyNotFoundException>(() => _service.CompleteWithPrerequisitesAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Delete_cleans_dangling_prerequisite_references()
    {
        var (_, five, three, two, four) = await AddDiamondAsync();
        _clock.Advance(TimeSpan.FromMinutes(3));

        await _service.DeleteAsync(three.Id); // 删除中间步骤

        // 4 的前置里 3 的残留被清理（写路径顺带清理，读路径无需防御幽灵 id）
        var stored = _service.All().Single(t => t.Id == four.Id);
        stored.PrerequisiteIds.ShouldBe(new[] { five.Id, two.Id });
        stored.UpdatedAt.ShouldBe(_clock.GetLocalNow()); // 清理也刷 LWW
        // 落盘确认
        var fresh = new TodoService(new JsonFileStore(Path.Combine(_dir, "tasks.json")), _clock, "test-device");
        fresh.All().Single(t => t.Id == four.Id).PrerequisiteIds.ShouldBe(new[] { five.Id, two.Id });
    }

    [Fact]
    public async Task Delete_with_dependents_returns_root_first_and_tombstones_closure()
    {
        var first = await _service.AddAsync("前置", null);
        var second = await _service.AddAsync("当前", null);
        var third = await _service.AddAsync("后置", null);
        await _service.SetPrerequisitesAsync(second.Id, [first.Id]);
        await _service.SetPrerequisitesAsync(third.Id, [second.Id]);

        var deleted = await _service.DeleteAsync(second.Id, includeDependents: true);

        // 撤销按返回集合整批恢复：根任务排首位，随后是传递后置
        deleted.ShouldBe(new[] { second.Id, third.Id });
        _service.All().Single(t => t.Id == second.Id).DeletedAt.ShouldNotBeNull();
        _service.All().Single(t => t.Id == third.Id).DeletedAt.ShouldNotBeNull();
        _service.All().Single(t => t.Id == first.Id).DeletedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Delete_cascade_preserves_intra_subtree_prerequisites_for_restore()
    {
        var (one, five, three, two, four) = await AddDiamondAsync();

        await _service.DeleteAsync(one.Id); // 级联墓碑整棵子树

        // 删除集内部相互引用保留：整棵子树从回收站恢复后前置边原样复原（INV-006 墓碑可恢复）
        _service.All().Single(t => t.Id == four.Id).PrerequisiteIds.ShouldBe(new[] { five.Id, three.Id, two.Id });

        foreach (var t in new[] { one, five, three, two, four })
            await _service.RestoreAsync(t.Id);
        _service.All().Single(t => t.Id == four.Id).PrerequisiteIds.ShouldBe(new[] { five.Id, three.Id, two.Id });
    }

    [Fact]
    public void Old_file_without_prerequisite_field_converges()
    {
        // 旧版 tasks.json 没有 prerequisiteIds 字段：收敛加载取空列表，不崩不丢任务（INV-002）
        var id = Guid.NewGuid();
        var json = """
            {
              "schemaVersion": 2,
              "tasks": [
                {
                  "Id": "ID_PLACEHOLDER",
                  "Title": "旧版任务",
                  "Status": "Active",
                  "UpdatedAt": "2026-01-01T08:00:00+08:00",
                  "DeviceId": "old-device"
                }
              ]
            }
            """.Replace("ID_PLACEHOLDER", id.ToString());
        File.WriteAllText(Path.Combine(_dir, "tasks.json"), json);

        var fresh = new TodoService(new JsonFileStore(Path.Combine(_dir, "tasks.json")), _clock, "test-device");
        var loaded = fresh.All().Single(t => t.Id == id);
        loaded.Title.ShouldBe("旧版任务");
        loaded.PrerequisiteIds.ShouldBe([]);
    }
}

// FakeTimeProvider 来自 Microsoft.Extensions.TimeProvider.Testing（开发文档 16：注入时钟）
