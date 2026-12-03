using easyTodo.App.Ai;
using easyTodo.Core.Models;
using easyTodo.Core.TimeParsing;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

public sealed class AiRecurrencePolicyTests
{
    [Theory]
    [InlineData("daily", RecurrenceRule.Daily)]
    [InlineData("WEEKLY", RecurrenceRule.Weekly)]
    [InlineData("monthly", RecurrenceRule.Monthly)]
    [InlineData("yearly", RecurrenceRule.Yearly)]
    [InlineData("workdays", RecurrenceRule.WorkdaysOnly)]
    [InlineData("holidays", RecurrenceRule.HolidaysOnly)]
    [InlineData("每周", RecurrenceRule.Weekly)]
    public void Uses_valid_model_value(string modelValue, RecurrenceRule expected)
    {
        AiRecurrencePolicy.Resolve(modelValue, RecurrenceHint.None).ShouldBe(expected);
    }

    [Fact]
    public void Explicit_none_is_not_overridden_by_local_hint()
    {
        AiRecurrencePolicy.Resolve("none", RecurrenceHint.Monthly).ShouldBe(RecurrenceRule.None);
    }

    [Fact]
    public void Falls_back_to_local_hint_when_model_value_is_missing()
    {
        AiRecurrencePolicy.Resolve(null, RecurrenceHint.Weekly).ShouldBe(RecurrenceRule.Weekly);
        AiRecurrencePolicy.Resolve("  ", RecurrenceHint.Monthly).ShouldBe(RecurrenceRule.Monthly);
    }

    [Fact]
    public void Falls_back_to_local_hint_when_model_value_is_unknown()
    {
        AiRecurrencePolicy.Resolve("sometimes", RecurrenceHint.Daily).ShouldBe(RecurrenceRule.Daily);
        AiRecurrencePolicy.Resolve("sometimes", RecurrenceHint.None).ShouldBe(RecurrenceRule.None);
    }
}