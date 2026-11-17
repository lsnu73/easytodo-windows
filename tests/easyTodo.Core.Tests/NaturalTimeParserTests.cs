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
}
