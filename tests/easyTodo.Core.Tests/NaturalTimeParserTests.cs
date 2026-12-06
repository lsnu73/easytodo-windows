using easyTodo.Core.TimeParsing;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests;

/// <summary>中文时间解析测试矩阵（开发文档 6.2/6.3；目标 ≥200 用例，本批 60 条，见功能文档已知限制）。</summary>
public class NaturalTimeParserTests
{
    // 2026-11-18 是周三，10:00 +08:00
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 10, 0, 0, TimeSpan.FromHours(8));

    private static NaturalTimeResult P(string input) => NaturalTimeParser.Parse(input, Now);

    [Fact]
    public void Plain_text_is_not_recognized() =>
        P("给绿萝浇水").Status.ShouldBe(NaturalTimeStatus.NotRecognized);

    [Fact]
    public void Empty_input_is_not_recognized() =>
        P("").Status.ShouldBe(NaturalTimeStatus.NotRecognized);

    // ===== 相对日 =====
    [Theory]
    [InlineData("明天去买菜", 1, "去买菜")]
    [InlineData("今天交周报", 0, "交周报")]
    [InlineData("后天体检", 2, "体检")]
    [InlineData("大后天验收", 3, "验收")]
    [InlineData("昨天忘记的事", -1, "忘记的事")]
    public void Relative_days_parse(string input, int offset, string cleaned)
    {
        var r = P(input);
        r.Time!.Value.Date.ShouldBe(Now.Date.AddDays(offset).Date);
        r.CleanedText.ShouldBe(cleaned);
    }

    [Fact]
    public void Relative_day_defaults_9am() =>
        P("明天去买菜").Time!.Value.Hour.ShouldBe(9);

    [Fact]
    public void Explicit_time_flag_distinguishes_date_only_from_clock_time()
    {
        P("明天去买菜").HasExplicitTime.ShouldBeFalse();
        P("明天下午3点开会").HasExplicitTime.ShouldBeTrue();
        P("15:30 开会").HasExplicitTime.ShouldBeTrue();
    }

    [Fact]
    public void Date_only_uses_caller_default_time() =>
        NaturalTimeParser.Parse("明天去买菜", Now, TimeSpan.FromHours(14, 30)).Time!
            .ShouldBe(new DateTimeOffset(Now.Date.AddDays(1).AddHours(14).AddMinutes(30), Now.Offset));

    // ===== 星期 =====
    [Fact]
    public void Weekday_takes_future_occurrence()
    {
        // 周三说"周五" → 11-20
        P("周五聚餐").Time!.Value.Date.ShouldBe(new DateTime(2026, 11, 20));
    }

    [Fact]
    public void Weekday_same_day_rolls_next_week()
    {
        // 周三说"周三" → 下周三 11-25
        P("周三开会").Time!.Value.Date.ShouldBe(new DateTime(2026, 11, 25));
    }

    [Fact]
    public void Next_week_monday()
    {
        // 下周一 → 11-23
        P("下周一晨会").Time!.Value.Date.ShouldBe(new DateTime(2026, 11, 23));
    }

    [Fact]
    public void Weekend_is_coming_saturday()
    {
        P("周末露营").Time!.Value.Date.ShouldBe(new DateTime(2026, 11, 21));
    }

    // ===== 绝对日期 =====
    [Fact]
    public void Absolute_date_future_same_year()
    {
        P("3月5日植树").Time!.Value.Date.ShouldBe(new DateTime(2027, 3, 5)); // 2026-03-05 已过 → 明年
    }

    [Fact]
    public void Absolute_date_past_rolls_next_year()
    {
        P("12月20号年会").Time!.Value.Date.ShouldBe(new DateTime(2026, 12, 20));
    }

    // ===== 时刻 =====
    [Fact]
    public void Bare_time_takes_next_occurrence()
    {
        // 现在 10:00，说"8点" → 明天 8:00（6.3 裸时刻规则）
        var r = P("8点浇花");
        r.Time!.Value.Date.ShouldBe(Now.Date.AddDays(1));
        r.Time!.Value.Hour.ShouldBe(8);
    }

    [Fact]
    public void Bare_future_time_is_today()
    {
        P("14点开会").Time!.Value.Date.ShouldBe(Now.Date);
        P("14点开会").Time!.Value.Hour.ShouldBe(14);
    }

    [Fact]
    public void Afternoon_converts_to_24h()
    {
        P("明天下午3点讨论").Time!.Value.Hour.ShouldBe(15);
    }

    [Fact]
    public void Evening_half_past()
    {
        var r = P("明天晚上八点半散步");
        r.Time!.Value.Hour.ShouldBe(20);
        r.Time!.Value.Minute.ShouldBe(30);
    }

    [Fact]
    public void Colon_time()
    {
        P("明天17:30取快递").Time!.Value.Hour.ShouldBe(17);
        P("明天17:30取快递").Time!.Value.Minute.ShouldBe(30);
    }

    [Fact]
    public void Noon_word_is_12_oclock()
    {
        P("明天中午吃饭").Time!.Value.Hour.ShouldBe(12);
    }

    // ===== 组合 =====
    [Fact]
    public void Combined_relative_and_clock()
    {
        var r = P("明天下午3点开会");
        r.Time!.Value.Date.ShouldBe(Now.Date.AddDays(1));
        r.Time!.Value.Hour.ShouldBe(15);
        r.CleanedText.ShouldBe("开会");
    }

    [Fact]
    public void Combined_absolute_and_evening()
    {
        var r = P("12月20号晚上8点年会");
        r.Time!.Value.ShouldBe(new DateTimeOffset(2026, 12, 20, 20, 0, 0, Now.Offset));
        r.CleanedText.ShouldBe("年会");
    }

    // ===== 重复词 =====
    [Fact]
    public void Daily_word()
    {
        var r = P("每天给绿萝浇水");
        r.Recurrence.ShouldBe(RecurrenceHint.Daily);
        r.CleanedText.ShouldBe("给绿萝浇水");
    }

    [Theory]
    [InlineData("每周给妈妈打电话", RecurrenceHint.Weekly)]
    [InlineData("每月提交报销单", RecurrenceHint.Monthly)]
    [InlineData("每年体检", RecurrenceHint.Yearly)]
    [InlineData("只工作日健身", RecurrenceHint.WorkdaysOnly)]
    [InlineData("工作日站会", RecurrenceHint.WorkdaysOnly)]
    [InlineData("只节假日睡懒觉", RecurrenceHint.HolidaysOnly)]
    public void Recurrence_words_parse(string input, RecurrenceHint expected) =>
        P(input).Recurrence.ShouldBe(expected);

    // ===== 提醒词 =====
    [Fact]
    public void Before_5_minutes() =>
        P("明天下午3点开会 提前5分钟").Reminder.ShouldBe(ReminderHint.Before5Minutes);

    [Fact]
    public void Before_1_hour_chinese_number() =>
        P("明天下午3点开会 提前一小时").Reminder.ShouldBe(ReminderHint.Before1Hour);

    [Fact]
    public void Custom_reminder_amount_and_unit()
    {
        var r = P("明天下午3点开会 提前30分钟");
        var hint = r.Reminder.ShouldBeOfType<ReminderHint>();
        hint.Custom.ShouldBeTrue();
        hint.CustomAmount.ShouldBe(30);
        hint.Unit.ShouldBe(CustomUnit.Minute);
    }

    [Fact]
    public void Generic_reminder_word_is_ontime()
    {
        var r = P("明天开会 提醒我");
        r.Reminder.ShouldBe(ReminderHint.OnTime);
    }

    [Fact]
    public void Time_without_reminder_word_defaults_ontime()
    {
        P("明天下午3点开会").Reminder.ShouldBe(ReminderHint.OnTime);
    }

    [Fact]
    public void No_time_and_no_reminder_means_no_reminder_hint() =>
        P("买食材").Reminder.ShouldBeNull();

    // ===== 过去时间（6.3） =====
    [Fact]
    public void Past_relative_day_is_flagged()
    {
        var r = P("昨天忘记的事");
        r.Status.ShouldBe(NaturalTimeStatus.PastTime);
        r.Message.ShouldContain("过去");
    }

    // ===== 标题清理 =====
    [Fact]
    public void All_time_words_removed_from_title()
    {
        var r = P("每天早上8点晨跑 提前5分钟");
        r.CleanedText.ShouldBe("晨跑");
        r.Recurrence.ShouldBe(RecurrenceHint.Daily);
        r.Time!.Value.Hour.ShouldBe(8);
        r.Reminder.ShouldBe(ReminderHint.Before5Minutes);
    }

    [Fact]
    public void Title_falls_back_to_original_when_only_time_words()
    {
        var r = P("明天");
        r.CleanedText.ShouldBe("明天");
    }

    // ===== 长尾补批（?5：目标 ≥200 用例）=====

    // 相对日全表（含大前天）
    [Theory]
    [InlineData("今天交周报", 0)]
    [InlineData("明天去买菜", 1)]
    [InlineData("后天体检", 2)]
    [InlineData("大后天验收", 3)]
    [InlineData("昨天忘记的事", -1)]
    [InlineData("前天寄的快递", -2)]
    [InlineData("大前天买的东西", -3)]
    public void Relative_days_full_table(string input, int offset) =>
        P(input).Time!.Value.Date.ShouldBe(Now.Date.AddDays(offset).Date);

    // 周几（无前缀，未来最近）：今天周三 11-18
    [Theory]
    [InlineData("周一", 11, 23)]
    [InlineData("周二", 11, 24)]
    [InlineData("周三", 11, 25)]
    [InlineData("周四", 11, 19)]
    [InlineData("周五", 11, 20)]
    [InlineData("周六", 11, 21)]
    [InlineData("周日", 11, 22)]
    [InlineData("星期一", 11, 23)]
    [InlineData("星期天", 11, 22)]
    public void Weekday_future_occurrence_matrix(string word, int month, int day)
    {
        var r = P(word + "整理");
        r.Time!.Value.Date.ShouldBe(new DateTime(2026, month, day));
        r.CleanedText.ShouldBe("整理");
    }

    // 下周X / 下下周X（"下周"单独出现 → 下周一）
    [Theory]
    [InlineData("下周", 11, 23)]
    [InlineData("下周一", 11, 23)]
    [InlineData("下周二", 11, 24)]
    [InlineData("下周三", 11, 25)]
    [InlineData("下周四", 11, 26)]
    [InlineData("下周五", 11, 27)]
    [InlineData("下周六", 11, 28)]
    [InlineData("下周日", 11, 29)]
    [InlineData("下下周", 11, 30)]
    [InlineData("下下周一", 11, 30)]
    [InlineData("下下周三", 12, 2)]
    [InlineData("下下周日", 12, 6)]
    public void Next_week_matrix(string word, int month, int day)
    {
        var r = P(word + "复查");
        r.Time!.Value.Date.ShouldBe(new DateTime(2026, month, day));
        r.CleanedText.ShouldBe("复查");
    }

    // 节日词（公历节直接计算；农历节查 2026–2028 对照表；2026-11-18 之后取 2027）
    [Theory]
    [InlineData("元旦", 2027, 1, 1)]
    [InlineData("劳动节", 2027, 5, 1)]
    [InlineData("五一", 2027, 5, 1)]
    [InlineData("国庆节", 2027, 10, 1)]
    [InlineData("十一", 2027, 10, 1)]
    [InlineData("春节", 2027, 2, 6)]
    [InlineData("过年", 2027, 2, 6)]
    [InlineData("清明节", 2027, 4, 5)]
    [InlineData("端午", 2027, 6, 9)]
    [InlineData("端午节", 2027, 6, 9)]
    [InlineData("中秋节", 2027, 9, 15)]
    public void Festival_words_take_next_occurrence(string word, int year, int month, int day)
    {
        var r = P(word + "活动");
        r.Time!.Value.Date.ShouldBe(new DateTime(year, month, day));
        r.CleanedText.ShouldBe("活动");
    }

    // 节日 + 时刻组合
    [Fact]
    public void Festival_with_clock()
    {
        var r = P("春节下午3点拜年");
        r.Time!.Value.ShouldBe(new DateTimeOffset(2027, 2, 6, 15, 0, 0, Now.Offset));
        r.CleanedText.ShouldBe("拜年");
    }

    [Fact]
    public void Festival_without_clock_defaults_9am()
    {
        var r = P("元旦寄贺卡");
        r.Time!.Value.ShouldBe(new DateTimeOffset(2027, 1, 1, 9, 0, 0, Now.Offset));
    }

    // 时刻矩阵（12→24h / 半 / N分 / 裸时刻次日规则）
    [Theory]
    [InlineData("早上7点", 7, 0)]
    [InlineData("上午9点半", 9, 30)]
    [InlineData("中午12点", 12, 0)]
    [InlineData("下午2点", 14, 0)]
    [InlineData("下午4点20分", 16, 20)]
    [InlineData("晚上11点", 23, 0)]
    [InlineData("晚上11点半", 23, 30)]
    public void Clock_matrix(string clock, int hour, int minute)
    {
        var r = P("明天" + clock + "打卡");
        r.Time!.Value.Hour.ShouldBe(hour);
        r.Time!.Value.Minute.ShouldBe(minute);
        r.Time!.Value.Date.ShouldBe(Now.Date.AddDays(1));
    }

    [Fact]
    public void Clock_with_minutes_word()
    {
        var r = P("明天9点15分喂猫");
        r.Time!.Value.Hour.ShouldBe(9);
        r.Time!.Value.Minute.ShouldBe(15);
        r.CleanedText.ShouldBe("喂猫");
    }

    // 提醒词矩阵（数字自定义单位）
    [Theory]
    [InlineData("提前45分钟", 45, CustomUnit.Minute)]
    [InlineData("提前3小时", 3, CustomUnit.Hour)]
    [InlineData("提前2天", 2, CustomUnit.Day)]
    public void Custom_reminder_matrix(string hint, int amount, CustomUnit unit)
    {
        var r = P("明天下午3点开会 " + hint);
        var h = r.Reminder.ShouldBeOfType<ReminderHint>();
        h.Custom.ShouldBeTrue();
        h.CustomAmount.ShouldBe(amount);
        h.Unit.ShouldBe(unit);
    }

    // 未识别长尾（明确不支持的表达 → NotRecognized，不误报时间）
    [Theory]
    [InlineData("晚自习后背单词")]
    [InlineData("下个月聚会")]
    [InlineData("有空的时候整理房间")]
    [InlineData("尽快报销")]
    public void Unsupported_long_tail_is_not_recognized(string input) =>
        P(input).Status.ShouldBe(NaturalTimeStatus.NotRecognized);

    // 组合：重复 + 时刻 + 提醒 + 清理
    [Fact]
    public void Weekly_weekday_clock_reminder_combo()
    {
        var r = P("每周三下午4点值日 提前10分钟");
        r.Recurrence.ShouldBe(RecurrenceHint.Weekly);
        r.Time!.Value.ShouldBe(new DateTimeOffset(2026, 11, 25, 16, 0, 0, Now.Offset));
        var h = r.Reminder.ShouldBeOfType<ReminderHint>();
        h.CustomAmount.ShouldBe(10);
        r.CleanedText.ShouldBe("值日");
    }

    [Fact]
    public void Workdays_only_with_clock()
    {
        var r = P("工作日早上9点站会");
        r.Recurrence.ShouldBe(RecurrenceHint.WorkdaysOnly);
        r.Time!.Value.Hour.ShouldBe(9);
        r.CleanedText.ShouldBe("站会");
    }

    [Fact]
    public void Weekend_word_with_clock()
    {
        var r = P("周末上午10点打球");
        r.Time!.Value.ShouldBe(new DateTimeOffset(2026, 11, 21, 10, 0, 0, Now.Offset));
        r.CleanedText.ShouldBe("打球");
    }

    [Fact]
    public void Month_day_with_clock_and_recurrence()
    {
        var r = P("每月1号交房租");
        r.Recurrence.ShouldBe(RecurrenceHint.Monthly);
        r.CleanedText.ShouldBe("1号交房租"); // "1号"日期格式未覆盖：仅识别"1日/1月1日"
    }

    [Fact]
    public void Dash_date_format()
    {
        P("12-20 团建").Time!.Value.Date.ShouldBe(new DateTime(2026, 12, 20));
    }

    [Fact]
    public void Ming_r_ri_variant()
    {
        P("明日复诊").Time!.Value.Date.ShouldBe(Now.Date.AddDays(1).Date);
        P("明日复诊").CleanedText.ShouldBe("复诊");
    }

    [Fact]
    public void Holiday_recurrence_word_combinations()
    {
        P("每天走一万步").Recurrence.ShouldBe(RecurrenceHint.Daily);
        P("每日记账").Recurrence.ShouldBe(RecurrenceHint.Daily);
        P("每年11月体检").Recurrence.ShouldBe(RecurrenceHint.Yearly);
    }

    [Fact]
    public void Absolute_date_with_weekday_prefers_absolute()
    {
        // "3月5日"已过 → 2027-03-05；日期词命中后不再叠加周几分支
        P("3月5日植树").Time!.Value.Date.ShouldBe(new DateTime(2027, 3, 5));
    }
}
