using easyTodo.App.Ai;
using easyTodo.Core.Models;
using easyTodo.Core.TimeParsing;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

public sealed class AiReminderPolicyTests
{
    private static readonly DateTimeOffset Due = new(2026, 12, 14, 15, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void Defaults_to_on_time_when_user_states_no_reminder()
    {
        AiReminderPolicy.Resolve(null, Due).ShouldBe(new ReminderRule(ReminderMode.OnTime));
    }

    [Fact]
    public void No_reminder_without_a_due_time()
    {
        AiReminderPolicy.Resolve(null, null).ShouldBeNull();
    }

    [Fact]
    public void Explicit_fixed_reminders_win_over_the_default()
    {
        AiReminderPolicy.Resolve(ReminderHint.Before5Minutes, Due)
            .ShouldBe(new ReminderRule(ReminderMode.Before5Minutes));
        AiReminderPolicy.Resolve(ReminderHint.Before1Hour, Due)
            .ShouldBe(new ReminderRule(ReminderMode.Before1Hour));
    }

    [Fact]
    public void Explicit_custom_offset_is_preserved()
    {
        var hint = new ReminderHint(Custom: true, CustomAmount: 15, Unit: CustomUnit.Minute);
        AiReminderPolicy.Resolve(hint, Due)
            .ShouldBe(new ReminderRule(ReminderMode.Custom, TimeSpan.FromMinutes(15)));
    }

    [Fact]
    public void Explicit_on_time_is_kept_even_without_a_due_time()
    {
        AiReminderPolicy.Resolve(ReminderHint.OnTime, null)
            .ShouldBe(new ReminderRule(ReminderMode.OnTime));
    }

    [Fact]
    public void Explicit_reminder_is_kept_when_only_a_reminder_word_matched()
    {
        AiReminderPolicy.Resolve(ReminderHint.Before5Minutes, null)
            .ShouldBe(new ReminderRule(ReminderMode.Before5Minutes));
    }
}
