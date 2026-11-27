using easyTodo.App.Ai;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

public sealed class PromptBuilderTests
{
    [Fact]
    public void Prompt_uses_china_standard_time_for_system_and_current_time()
    {
        var now = new DateTimeOffset(2026, 11, 26, 20, 30, 0, TimeSpan.Zero);

        var (system, user) = PromptBuilder.Build("明天下午三点开会", now);

        system.ShouldContain("东八区");
        system.ShouldContain("UTC+8");
        system.ShouldContain("+08:00");
        user.ShouldContain("当前时间（东八区）");
        user.ShouldContain("2026-11-27 04:30");
        user.ShouldContain("+08:00");
    }

    [Fact]
    public void Prompt_includes_title_and_details_separately()
    {
        var now = new DateTimeOffset(2026, 11, 26, 20, 30, 0, TimeSpan.Zero);

        var (_, user) = PromptBuilder.Build("准备分享会", "先写大纲，再整理参考资料", now);

        user.ShouldContain("任务标题：准备分享会");
        user.ShouldContain("任务细节：先写大纲，再整理参考资料");
    }
}
