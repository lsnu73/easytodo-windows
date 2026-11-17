using System.Text.RegularExpressions;

namespace easyTodo.Core.TimeParsing;

/// <summary>
/// 中文时间词规则表（开发文档 6.2）：正则 + 语义动作。纯数据 + 小函数，可独立单测。
/// </summary>
public static class TimeRules
{
    /// <summary>相对日：文本 → 相对今天的天数偏移。</summary>
    public static readonly (string Pattern, int Offset)[] RelativeDays =
    [
        ("大后天", 3),
        ("后天", 2),
        ("明天|明日", 1),
        ("今天|今日", 0),
        ("昨天", -1),
        ("前天", -2),
    ];

    /// <summary>重复规则词。</summary>
    public static readonly (string Pattern, RecurrenceHint Rule)[] RecurrenceWords =
    [
        ("每天|每日", RecurrenceHint.Daily),
        ("每周", RecurrenceHint.Weekly),
        ("每月", RecurrenceHint.Monthly),
        ("每年", RecurrenceHint.Yearly),
        ("只?工作日", RecurrenceHint.WorkdaysOnly),
        ("只?节假日", RecurrenceHint.HolidaysOnly),
    ];

    /// <summary>周几 → 周序号（周一=0 … 周日=6）。</summary>
    public static readonly Dictionary<char, int> WeekdayIndex = new()
    {
        ['一'] = 0, ['二'] = 1, ['三'] = 2, ['四'] = 3, ['五'] = 4, ['六'] = 5, ['日'] = 6, ['天'] = 6,
    };

    /// <summary>时段词 → 12→24h 换算动作；null 表示不换算。</summary>
    public static readonly Dictionary<string, int?> DayPart = new()
    {
        ["早上"] = null, ["上午"] = null, ["中午"] = 12, ["下午"] = 12, ["晚上"] = 12,
    };

    /// <summary>相对日正则（按 RelativeDays 顺序匹配）。</summary>
    public static Regex RelativeDayRegex { get; } = new(@"(大后天|后天|明天|明日|今天|今日|昨天|前天)", RegexOptions.Compiled);

    /// <summary>下周X。</summary>
    public static Regex NextWeekRegex { get; } = new(@"下周([一二三四五六日天])", RegexOptions.Compiled);

    /// <summary>这周末 / 周末。</summary>
    public static Regex WeekendRegex { get; } = new(@"(这)?周末", RegexOptions.Compiled);

    /// <summary>周X / 星期X（无"下周"前缀，默认取未来最近）。</summary>
    public static Regex WeekdayRegex { get; } = new(@"(?:周|星期)([一二三四五六日天])", RegexOptions.Compiled);

    /// <summary>M月D日 / M月D号 / M-D。</summary>
    public static Regex AbsoluteDateRegex { get; } = new(@"(\d{1,2})月(\d{1,2})[日号]?|(\d{1,2})-(\d{1,2})", RegexOptions.Compiled);

    /// <summary>时刻：时段词 + 数字时钟；H点(半|M分)；H:MM。</summary>
    public static Regex ClockRegex { get; } =
        new(@"(早上|上午|中午|下午|晚上)?\s*(\d{1,2})\s*[点时:：]\s*(半|(\d{1,2})\s*分?)?|中午", RegexOptions.Compiled);

    /// <summary>提醒词（优先级从具体到泛化，先命中先用）。</summary>
    public static readonly (Regex Pattern, Func<Match, ReminderHint> Hint)[] ReminderHints =
    [
        (new Regex(@"提前\s*5\s*分钟|提前\s*五\s*分钟", RegexOptions.Compiled), _ => ReminderHint.Before5Minutes),
        (new Regex(@"提前\s*(?:1|一)\s*(?:小时|个小时)", RegexOptions.Compiled), _ => ReminderHint.Before1Hour),
        (new Regex(@"提前\s*(\d+)\s*(分钟|小时|天)", RegexOptions.Compiled),
            m => new ReminderHint(true, int.Parse(m.Groups[1].Value),
                m.Groups[2].Value switch { "分钟" => CustomUnit.Minute, "小时" => CustomUnit.Hour, _ => CustomUnit.Day })),
        (new Regex(@"提醒(我)?(准时)?", RegexOptions.Compiled), _ => ReminderHint.OnTime),
    ];

    /// <summary>时段词正则（供"中午"单独命中）。</summary>
    public static Regex DayPartRegex { get; } = new(@"早上|上午|中午|下午|晚上", RegexOptions.Compiled);

    /// <summary>12→24h：下午/晚上 H<12 → H+12；中午 → 12。</summary>
    public static int To24Hour(string? dayPart, int hour)
    {
        if (dayPart == "中午") return 12;
        if ((dayPart == "下午" || dayPart == "晚上") && hour < 12) return hour + 12;
        return hour;
    }
}
