using easyTodo.App.Views;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class TaskComposerTitleLimitTests
{
    private static readonly string Twenty = new('字', 20);

    [Fact]
    public void Title_at_the_limit_is_kept_as_is()
    {
        var (title, details) = TaskComposerOverlay.SplitOverflow(Twenty, "");

        title.ShouldBe(Twenty);
        details.ShouldBeEmpty();
    }

    [Fact]
    public void Title_shorter_than_the_limit_keeps_existing_details()
    {
        var (title, details) = TaskComposerOverlay.SplitOverflow("买牛奶", "顺路取快递");

        title.ShouldBe("买牛奶");
        details.ShouldBe("顺路取快递");
    }

    [Fact]
    public void Overflow_after_the_twentieth_character_moves_to_details()
    {
        var (title, details) = TaskComposerOverlay.SplitOverflow(Twenty + "这是一段很长的任务细节", "");

        title.ShouldBe(Twenty);
        details.ShouldBe("这是一段很长的任务细节");
    }

    [Fact]
    public void Overflow_appends_to_existing_details_without_losing_text()
    {
        var (title, details) = TaskComposerOverlay.SplitOverflow(Twenty + "语音输入的后半段", "已写好的细节");

        title.ShouldBe(Twenty);
        details.ShouldBe("已写好的细节语音输入的后半段");
    }

    [Fact]
    public void Custom_limit_is_respected()
    {
        var (title, details) = TaskComposerOverlay.SplitOverflow("abcdef", "x", 3);

        title.ShouldBe("abc");
        details.ShouldBe("xdef");
    }
}