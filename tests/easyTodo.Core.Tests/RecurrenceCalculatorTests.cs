using easyTodo.Core.Models;
using easyTodo.Core.Scheduling;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests;

/// <summary>RecurrenceCalculator.OccursOn：日历未来虚拟展开的发生日判定（任务4）。</summary>
public class RecurrenceCalculatorTests
{
    private static DateTimeOffset At(int y, int m, int d) =>
        new(new DateTime(y, m, d, 10, 0, 0), TimeSpan.FromHours(8));

    private static bool OccursOn(DateTimeOffset baseTime, RecurrenceRule rule, DateOnly date) =>
        RecurrenceCalculator.OccursOn(baseTime, rule, date, HolidayCalendar.Builtin);

    [Fact]
    public void Daily_matches_each_subsequent_day_but_not_base_or_past()
    {
        var baseTime = At(2026, 11, 19); // 周四
        OccursOn(baseTime, RecurrenceRule.Daily, new(2026, 11, 20)).ShouldBeTrue();
        OccursOn(baseTime, RecurrenceRule.Daily, new(2026, 12, 31)).ShouldBeTrue();
        OccursOn(baseTime, RecurrenceRule.Daily, new(2026, 11, 19)).ShouldBeFalse(); // base 当日本身不算
        OccursOn(baseTime, RecurrenceRule.Daily, new(2026, 11, 18)).ShouldBeFalse(); // 过去不算
    }

    [Fact]
    public void Workdays_only_skips_weekend_and_holiday_but_respects_adjusted_workday()
    {
        // 周五 2026-11-20 起：跳过周六日 → 周一 11-23 发生
        OccursOn(At(2026, 11, 20), RecurrenceRule.WorkdaysOnly, new(2026, 11, 21)).ShouldBeFalse();
        OccursOn(At(2026, 11, 20), RecurrenceRule.WorkdaysOnly, new(2026, 11, 22)).ShouldBeFalse();
        OccursOn(At(2026, 11, 20), RecurrenceRule.WorkdaysOnly, new(2026, 11, 23)).ShouldBeTrue();

        // 春节假期（2026-02-15~23）不算工作日；02-14 是周六但为官方调休上班日 → 发生
        OccursOn(At(2026, 2, 13), RecurrenceRule.WorkdaysOnly, new(2026, 2, 14)).ShouldBeTrue();
        OccursOn(At(2026, 2, 13), RecurrenceRule.WorkdaysOnly, new(2026, 2, 16)).ShouldBeFalse();
        OccursOn(At(2026, 2, 13), RecurrenceRule.WorkdaysOnly, new(2026, 2, 24)).ShouldBeTrue();
    }

    [Fact]
    public void Holidays_only_matches_official_rest_days()
    {
        OccursOn(At(2026, 1, 1), RecurrenceRule.HolidaysOnly, new(2026, 1, 2)).ShouldBeTrue();
        OccursOn(At(2026, 1, 1), RecurrenceRule.HolidaysOnly, new(2026, 1, 5)).ShouldBeFalse(); // 周一工作日
        OccursOn(At(2026, 10, 1), RecurrenceRule.HolidaysOnly, new(2026, 10, 7)).ShouldBeTrue();
        OccursOn(At(2026, 10, 1), RecurrenceRule.HolidaysOnly, new(2026, 10, 10)).ShouldBeFalse(); // 调休上班日
    }
}
