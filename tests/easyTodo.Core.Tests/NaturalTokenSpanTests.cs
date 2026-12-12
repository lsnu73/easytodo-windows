using easyTodo.Core.TimeParsing;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests;

/// <summary>解析命中词的位置记录（输入区分色高亮的数据来源）与分段消重（纯函数）。</summary>
public class NaturalTokenSpanTests
{
    // 2026-11-18 是周三，10:00 +08:00
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 10, 0, 0, TimeSpan.FromHours(8));

    private static NaturalTimeResult P(string input) => NaturalTimeParser.Parse(input, Now);

    [Fact]
    public void Requirement_example_frames_time_and_reminder_separately()
    {
        const string input = "今天下午5点出去吃饭，提前5分钟";
        var tokens = P(input).Tokens;

        tokens.Count.ShouldBe(2);
        tokens[0].Kind.ShouldBe(NaturalTokenKind.Time);
        tokens[0].Start.ShouldBe(0);
        input.Substring(tokens[0].Start, tokens[0].Length).ShouldBe("今天下午5点");
        tokens[1].Kind.ShouldBe(NaturalTokenKind.Reminder);
        input.Substring(tokens[1].Start, tokens[1].Length).ShouldBe("提前5分钟");
    }

    [Fact]
    public void Plain_text_of_requirement_example_is_the_future_title()
    {
        const string input = "今天下午5点出去吃饭，提前5分钟";
        NaturalTextSegments.PlainText(input, P(input).Tokens).ShouldBe("出去吃饭，");
    }

    [Fact]
    public void Adjacent_same_kind_tokens_merge_into_one_box()
    {
        // 「明天」相对日 + 「下午3点」时刻 → 一整段「明天下午3点」
        var tokens = P("明天下午3点开会").Tokens;
        tokens.Count.ShouldBe(1);
        tokens[0].Kind.ShouldBe(NaturalTokenKind.Time);
        tokens[0].Start.ShouldBe(0);
        tokens[0].Length.ShouldBe(6);
    }

    [Fact]
    public void Different_kinds_stay_separate()
    {
        const string input = "每天给绿萝浇水 提前5分钟";
        var tokens = P(input).Tokens;
        tokens.Count.ShouldBe(2);
        tokens[0].Kind.ShouldBe(NaturalTokenKind.Recurrence);
        input.Substring(tokens[0].Start, tokens[0].Length).ShouldBe("每天");
        tokens[1].Kind.ShouldBe(NaturalTokenKind.Reminder);
        input.Substring(tokens[1].Start, tokens[1].Length).ShouldBe("提前5分钟");
    }

    [Fact]
    public void Token_positions_are_relative_to_original_input_with_leading_spaces()
    {
        const string input = "  明天下午3点开会 提前10分钟";
        var tokens = P(input).Tokens;
        tokens.Count.ShouldBe(2);
        input.Substring(tokens[0].Start, tokens[0].Length).ShouldBe("明天下午3点");
        tokens[0].Start.ShouldBe(2);
        input.Substring(tokens[1].Start, tokens[1].Length).ShouldBe("提前10分钟");
    }

    [Fact]
    public void Weekly_weekday_overlap_keeps_recurrence_and_time_in_segments()
    {
        const string input = "每周三下午4点值日";
        var segments = NaturalTextSegments.Build(input, P(input).Tokens);

        segments.Count.ShouldBe(3);
        segments[0].ShouldBe(new NaturalTextSegments.Segment("每周", NaturalTokenKind.Recurrence));
        segments[1].Kind.ShouldBe(NaturalTokenKind.Time);
        input.ShouldContain(segments[1].Text);
        segments[2].ShouldBe(new NaturalTextSegments.Segment("值日", null));
        NaturalTextSegments.PlainText(input, P(input).Tokens).ShouldBe("值日");
    }

    [Fact]
    public void Not_recognized_input_has_no_tokens()
    {
        P("给绿萝浇水").Tokens.ShouldBeEmpty();
        P("").Tokens.ShouldBeEmpty();
    }

    [Fact]
    public void Segments_cover_the_whole_text_and_earlier_token_wins_overlap()
    {
        const string text = "abcdef";
        var segments = NaturalTextSegments.Build(text,
        [
            new NaturalTokenSpan(1, 3, NaturalTokenKind.Time),
            new NaturalTokenSpan(0, 2, NaturalTokenKind.Reminder),
        ]);

        segments.ShouldBe(
        [
            new NaturalTextSegments.Segment("ab", NaturalTokenKind.Reminder),
            new NaturalTextSegments.Segment("cd", NaturalTokenKind.Time),
            new NaturalTextSegments.Segment("ef", null),
        ]);
        NaturalTextSegments.PlainText(text,
        [
            new NaturalTokenSpan(1, 3, NaturalTokenKind.Time),
            new NaturalTokenSpan(0, 2, NaturalTokenKind.Reminder),
        ]).ShouldBe("ef");
    }

    [Fact]
    public void Out_of_range_tokens_are_dropped()
    {
        const string text = "abcd";
        var segments = NaturalTextSegments.Build(text,
        [
            new NaturalTokenSpan(4, 10, NaturalTokenKind.Time),
            new NaturalTokenSpan(-2, 0, NaturalTokenKind.Reminder),
        ]);

        segments.ShouldBe([new NaturalTextSegments.Segment("abcd", null)]);
    }

    [Fact]
    public void Empty_text_builds_no_segments()
    {
        NaturalTextSegments.Build("", [new NaturalTokenSpan(0, 1, NaturalTokenKind.Time)]).ShouldBeEmpty();
    }

    [Fact]
    public void Time_span_keeps_parse_result_intact()
    {
        // 记录位置不得改变解析语义：同一句仍然解析出 17:00 与 5 分钟提醒
        var parsed = P("今天下午5点出去吃饭，提前5分钟");
        parsed.Time!.Value.Hour.ShouldBe(17);
        parsed.CleanedText.ShouldBe("出去吃饭，");
        parsed.Reminder.ShouldNotBeNull();
        parsed.Reminder!.CustomAmount.ShouldBe(5);
    }

    [Fact]
    public void Moment_plus_festival_tokens_stay_adjacent_single_time_box()
    {
        const string input = "春节下午3点拜年";
        var tokens = P(input).Tokens;
        tokens.Count.ShouldBe(1);
        tokens[0].Kind.ShouldBe(NaturalTokenKind.Time);
        input.Substring(tokens[0].Start, tokens[0].Length).ShouldBe("春节下午3点");
    }
}
