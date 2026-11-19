using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Scheduling;
using easyTodo.Core.Storage;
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
        // 「删除未来所有的代办」= 保留当前实例，仅终止重复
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
        // 「未定时」纸收集没有指定时间的活动代办；今天纸不再含未定时活动任务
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
}

// FakeTimeProvider 来自 Microsoft.Extensions.TimeProvider.Testing（开发文档 16：注入时钟）
