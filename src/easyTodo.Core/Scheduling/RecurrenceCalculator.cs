using easyTodo.Core.Models;

namespace easyTodo.Core.Scheduling;

/// <summary>
/// 重复任务推进（开发文档 10.4，Core 纯函数）：滚动实例模型——
/// 完成当前实例时推导下一次 StartAt/DueAt/ReminderAt（保持时刻与时区偏移），任务回到 Active，一条记录贯穿所有实例。
/// </summary>
public static class RecurrenceCalculator
{
    /// <summary>推进扫描上限（天），超限视为数据异常，停止重复（绝不死循环）。</summary>
    public const int ScanLimitDays = 400;

    /// <summary>
    /// 下一次发生时刻；规则为 None 或推导失败（超限）→ null。baseTime 取 StartAt ?? DueAt ?? current。
    /// </summary>
    public static DateTimeOffset? NextOccurrence(DateTimeOffset baseTime, RecurrenceRule rule, HolidayCalendar calendar)
    {
        switch (rule)
        {
            case RecurrenceRule.None:
                return null;
            case RecurrenceRule.Daily:
                return baseTime.AddDays(1);
            case RecurrenceRule.Weekly:
                return baseTime.AddDays(7);
            case RecurrenceRule.Monthly:
                // AddMonths 对月末自动收敛（1/31 → 2/28）
                return baseTime.AddMonths(1);
            case RecurrenceRule.Yearly:
                // AddYears 对 2/29 → 平年 2/28 自动收敛
                return baseTime.AddYears(1);
            case RecurrenceRule.WorkdaysOnly:
                return AdvanceTo(baseTime, calendar.IsWorkday);
            case RecurrenceRule.HolidaysOnly:
                return AdvanceTo(baseTime, calendar.IsRestDay);
            default:
                return null;
        }
    }

    /// <summary>
    /// date 是否为 baseTime 之后某次规则发生日（日历未来虚拟展开用）。
    /// base 当日本身不算（当前实例由调用方按记录 DueAt 直接匹配）；扫描上限同 ScanLimitDays。
    /// </summary>
    public static bool OccursOn(DateTimeOffset baseTime, RecurrenceRule rule, DateOnly date, HolidayCalendar calendar)
    {
        if (rule == RecurrenceRule.None) return false;
        var cursor = baseTime;
        for (var i = 0; i < ScanLimitDays; i++)
        {
            var next = NextOccurrence(cursor, rule, calendar);
            if (next is null) return false;
            var nextDate = DateOnly.FromDateTime(next.Value.LocalDateTime);
            if (nextDate == date) return true;
            if (nextDate > date) return false;
            cursor = next.Value;
        }
        return false;
    }

    /// <summary>逐日推进到下一个满足条件的日期（从 baseTime 的下一天开始扫），保持时刻与时区偏移。</summary>
    private static DateTimeOffset? AdvanceTo(DateTimeOffset baseTime, Func<DateOnly, bool> predicate)
    {
        var date = DateOnly.FromDateTime(baseTime.LocalDateTime);
        for (var i = 1; i <= ScanLimitDays; i++)
        {
            var candidate = date.AddDays(i);
            if (predicate(candidate))
                // 用 AddDays 保持原时刻与时区偏移（相对天数推进）
                return baseTime.AddDays(i);
        }
        return null; // 超 400 天无命中（数据异常）→ 停止重复
    }
}
