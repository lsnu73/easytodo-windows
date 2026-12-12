using System.Text.RegularExpressions;
using easyTodo.Core.Models;

namespace easyTodo.Core.TimeParsing;

/// <summary>
/// 中文自然语言时间解析（开发文档第 6 章，纯函数）：
/// Parse(文本, 当前时刻) → 结果。可独立单测。
/// 规则覆盖：相对日 / 星期 / 绝对日期 / 时刻 / 组合 + 重复词 + 提醒词（交互模型建任务管线）。
/// 命中词同时按类别记录在原始文本中的位置（Tokens），供输入区分色高亮。
/// </summary>
public static class NaturalTimeParser
{
    public static NaturalTimeResult Parse(string input, DateTimeOffset now)
        => Parse(input, now, new TimeSpan(9, 0, 0));

    public static NaturalTimeResult Parse(string input, DateTimeOffset now, TimeSpan dateOnlyTime)
    {
        var remainder = input.Trim();
        if (remainder.Length == 0)
            return new NaturalTimeResult(null, null, NaturalTimeStatus.NotRecognized, "没有输入")
            {
                CleanedText = string.Empty,
            };

        // origin[i] = remainder 第 i 个字符在原始输入中的索引；每次剔除同步删掉对应项，
        // 命中词才能映射回用户实际输入的文本（高亮要画在原文上，而不是剔除后的中间串上）。
        var leading = 0;
        while (leading < input.Length && char.IsWhiteSpace(input[leading])) leading++;
        var origin = new List<int>(remainder.Length);
        for (var i = 0; i < remainder.Length; i++) origin.Add(leading + i);
        var tokens = new List<NaturalTokenSpan>();

        void Take(int index, int length, NaturalTokenKind kind)
        {
            if (length <= 0) return;
            var from = origin[index];
            var to = origin[index + length - 1] + 1;
            tokens.Add(new NaturalTokenSpan(from, to - from, kind));
            remainder = remainder.Remove(index, length);
            origin.RemoveRange(index, length);
        }

        var matched = new List<string>();
        DateTimeOffset? time = null;
        var sawExplicitDate = false;
        ReminderHint? reminder = null;
        var recurrence = RecurrenceHint.None;
        var hasExplicitTime = false;

        // 1. 重复词（每天 / 只工作日 …）；"每周三"复合形态 → "每周"记为 Weekly，保留"周三"给周几分支
        foreach (var (pattern, rule) in TimeRules.RecurrenceWords)
        {
            var m = Regex.Match(remainder, pattern);
            if (m.Success)
            {
                recurrence = rule;
                if (m.Value == "每周" && m.Index + m.Length < remainder.Length &&
                    TimeRules.WeekdayIndex.ContainsKey(remainder[m.Index + m.Length]))
                {
                    // 合成的"周"映射回原文里那个"周"，后续周几分支命中时不会把"每周"算成时间词
                    var from = origin[m.Index];
                    var to = origin[m.Index + m.Length - 1] + 1;
                    var keptOrigin = origin[m.Index + 1];
                    tokens.Add(new NaturalTokenSpan(from, to - from, NaturalTokenKind.Recurrence));
                    remainder = remainder.Remove(m.Index, m.Length).Insert(m.Index, "周");
                    origin.RemoveRange(m.Index, m.Length);
                    origin.Insert(m.Index, keptOrigin);
                }
                else
                {
                    Take(m.Index, m.Length, NaturalTokenKind.Recurrence);
                }
                matched.Add(m.Value);
                break;
            }
        }

        // 2. 提醒词：提前5分钟 / 提前1小时 / 提前N单位 / 提醒（具体优先于泛化）
        foreach (var (regex, hint) in TimeRules.ReminderHints)
        {
            var m = regex.Match(remainder);
            if (!m.Success) continue;
            reminder = hint(m);
            Take(m.Index, m.Length, NaturalTokenKind.Reminder);
            matched.Add(m.Value);
            break;
        }

        // 3. 相对日（大后天 / 后天 / 明天 / 今天 / 昨天 / 前天）
        var dayOffset = 0;
        var relativeDay = 0;
        var hasRelativeDay = false;
        foreach (var (pattern, offset) in TimeRules.RelativeDays)
        {
            var m = Regex.Match(remainder, pattern);
            if (!m.Success) continue;
            dayOffset = offset;
            relativeDay = offset;
            hasRelativeDay = true;
            Take(m.Index, m.Length, NaturalTokenKind.Time);
            matched.Add(m.Value);
            sawExplicitDate = true;
            break;
        }

        // 4. 节日词 / 下（下）周X / 周末 / 周X（相对日未命中时；默认取未来最近，开发文档 6.2）
        if (!hasRelativeDay)
        {
            var festival = TimeRules.FestivalWords
                .Select(f => (f.Resolver, Match: f.Pattern.Match(remainder)))
                .FirstOrDefault(f => f.Match.Success);
            var nextWeek = TimeRules.NextWeekRegex.Match(remainder);
            var weekend = TimeRules.WeekendRegex.Match(remainder);
            var weekday = TimeRules.WeekdayRegex.Match(remainder);

            if (festival.Match is { } fm && fm.Success && festival.Resolver(now) is { } fDate)
            {
                // 节日按绝对日期处理：后续时刻命中时并入该日期，未命中使用调用方提供的默认时刻
                time = fDate;
                Take(fm.Index, fm.Length, NaturalTokenKind.Time);
                matched.Add(fm.Value);
                sawExplicitDate = true;
            }
            else if (nextWeek.Success)
            {
                var weeks = nextWeek.Groups[1].Value == "下下" ? 2 : 1;
                var mondayOfThisWeek = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
                if (nextWeek.Groups[2].Success)
                {
                    var w = TimeRules.WeekdayIndex[nextWeek.Groups[2].Value[0]];
                    dayOffset = (mondayOfThisWeek.AddDays(7 * weeks + w) - now.Date).Days;
                }
                else
                {
                    // "下周"单独出现 → 下周一
                    dayOffset = (mondayOfThisWeek.AddDays(7 * weeks) - now.Date).Days;
                }
                Take(nextWeek.Index, nextWeek.Length, NaturalTokenKind.Time);
                matched.Add(nextWeek.Value);
                sawExplicitDate = true;
            }
            else if (weekend.Success)
            {
                var delta = ((DayOfWeek.Saturday - now.DayOfWeek) + 7) % 7;
                if (delta == 0) delta = 7;
                dayOffset = delta;
                Take(weekend.Index, weekend.Length, NaturalTokenKind.Time);
                matched.Add(weekend.Value);
                sawExplicitDate = true;
            }
            else if (weekday.Success)
            {
                var w = TimeRules.WeekdayIndex[weekday.Groups[1].Value[0]];
                var delta = (w - ((int)now.DayOfWeek + 6) % 7 + 7) % 7;
                if (delta == 0) delta = 7;
                dayOffset = delta;
                Take(weekday.Index, weekday.Length, NaturalTokenKind.Time);
                matched.Add(weekday.Value);
                sawExplicitDate = true;
            }
        }

        // 5. 绝对日期（M月D日 / M-D）：年份省略取未来最近一次（开发文档 6.2）
        var absDate = TimeRules.AbsoluteDateRegex.Match(remainder);
        if (absDate.Success && !sawExplicitDate)
        {
            var month = absDate.Groups[1].Success ? int.Parse(absDate.Groups[1].Value) : int.Parse(absDate.Groups[3].Value);
            var day = absDate.Groups[2].Success ? int.Parse(absDate.Groups[2].Value) : int.Parse(absDate.Groups[4].Value);
            if (month is < 1 or > 12 || day is < 1 or > 31)
                return Fail(input, remainder, "日期数字超出范围");

            var candidate = new DateTimeOffset(now.Year, month, day, 0, 0, 0, now.Offset);
            if (candidate.Date < now.Date) candidate = candidate.AddYears(1);
            time = candidate;
            Take(absDate.Index, absDate.Length, NaturalTokenKind.Time);
            matched.Add(absDate.Value);
            sawExplicitDate = true;
        }

        // 6. 时刻（时段词 + H点M分 / H:MM / 孤立"中午"= 12:00）
        var clock = TimeRules.ClockRegex.Match(remainder);
        if (clock.Success && (clock.Groups[2].Success || clock.Value == "中午"))
        {
            hasExplicitTime = true;
            int hour;
            int minute;
            if (clock.Groups[2].Success)
            {
                hour = TimeRules.ParseNum(clock.Groups[2].Value);
                minute = clock.Groups[3].Success
                    ? (clock.Groups[3].Value == "半" ? 30 : TimeRules.ParseNum(clock.Groups[4].Value))
                    : 0;
                hour = TimeRules.To24Hour(clock.Groups[1].Value, hour);
                if (hour is < 0 or > 23 || minute is < 0 or > 59)
                    return Fail(input, remainder, "时刻数字超出范围");
            }
            else
            {
                hour = 12;
                minute = 0;
            }

            if (time is { } abs)
            {
                // 绝对日期 + 时刻（3月5号晚上8点）
                time = new DateTimeOffset(abs.Year, abs.Month, abs.Day, hour, minute, 0, now.Offset);
            }
            else
            {
                var baseDate = now.Date.AddDays(dayOffset);
                time = new DateTimeOffset(baseDate.Year, baseDate.Month, baseDate.Day, hour, minute, 0, now.Offset);
                // 裸时刻（无任何日期词）→ 取今天起下一个到来的时刻，可能是明天（开发文档 6.3）
                if (!sawExplicitDate && time <= now) time = time!.Value.AddDays(1);
            }

            Take(clock.Index, clock.Length, NaturalTokenKind.Time);
            matched.Add(clock.Value);
        }
        else if (time is { } absOnly)
        {
            // 只有绝对日期没有时刻 → 使用调用方提供的默认时刻（旧入口为 09:00，输入区传入当前时刻）
            time = new DateTimeOffset(absOnly.Year, absOnly.Month, absOnly.Day, dateOnlyTime.Hours, dateOnlyTime.Minutes, 0, now.Offset);
        }
        else if (sawExplicitDate)
        {
            var baseDate = now.Date.AddDays(dayOffset);
            time = new DateTimeOffset(baseDate.Year, baseDate.Month, baseDate.Day, dateOnlyTime.Hours, dateOnlyTime.Minutes, 0, now.Offset);
        }

        var cleaned = Regex.Replace(remainder, @"\s+", " ").Trim();

        if (time is null && reminder is null && recurrence == RecurrenceHint.None)
            return new NaturalTimeResult(null, null, NaturalTimeStatus.NotRecognized, null)
            {
                CleanedText = cleaned.Length > 0 ? cleaned : input.Trim(),
                Tokens = MergeTokens(tokens),
            };

        // 过去判定（开发文档 6.3：返回 PastTime，UI 弹确认，不静默丢弃）
        var status = NaturalTimeStatus.Parsed;
        string? message = null;
        if (time is { } t && t < now)
        {
            status = NaturalTimeStatus.PastTime;
            message = "时间在过去，是否设为下周同时刻？";
        }

        return new NaturalTimeResult(time, matched.Count > 0 ? string.Join(" ", matched) : null, status, message)
        {
            CleanedText = cleaned.Length > 0 ? cleaned : input.Trim(),
            Reminder = reminder ?? (time is null ? null : ReminderHint.OnTime),
            Recurrence = recurrence,
            HasExplicitTime = hasExplicitTime,
            Tokens = MergeTokens(tokens),
        };
    }

    /// <summary>相邻同类命中词合并成一个框（「今天」+「下午5点」→ 一整段时间），跨类不合并。</summary>
    private static IReadOnlyList<NaturalTokenSpan> MergeTokens(List<NaturalTokenSpan> tokens)
    {
        var merged = new List<NaturalTokenSpan>(tokens.Count);
        foreach (var token in tokens.OrderBy(token => token.Start))
        {
            if (merged.Count > 0 && merged[^1].Kind == token.Kind && token.Start <= merged[^1].End)
            {
                var last = merged[^1];
                merged[^1] = new NaturalTokenSpan(
                    last.Start, Math.Max(last.End, token.End) - last.Start, last.Kind);
                continue;
            }
            merged.Add(token);
        }
        return merged;
    }

    private static NaturalTimeResult Fail(string input, string remainder, string message) =>
        new(null, null, NaturalTimeStatus.NotRecognized, message)
        {
            CleanedText = remainder.Trim(),
        };
}
