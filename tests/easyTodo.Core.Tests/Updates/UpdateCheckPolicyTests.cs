using easyTodo.Core.Updates;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests.Updates;

public class UpdateCheckPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    [Fact]
    public void Disabled_policy_never_checks()
    {
        UpdateCheckPolicy.ShouldCheck(false, Now, null, Interval).ShouldBeFalse();
    }

    [Fact]
    public void First_run_checks_immediately()
    {
        UpdateCheckPolicy.ShouldCheck(true, Now, null, Interval).ShouldBeTrue();
    }

    [Fact]
    public void Check_inside_interval_is_skipped()
    {
        UpdateCheckPolicy.ShouldCheck(true, Now, Now.AddHours(-23), Interval).ShouldBeFalse();
    }

    [Fact]
    public void Check_at_interval_boundary_runs()
    {
        UpdateCheckPolicy.ShouldCheck(true, Now, Now.AddHours(-24), Interval).ShouldBeTrue();
    }

    [Fact]
    public void Future_timestamp_is_not_treated_as_due()
    {
        UpdateCheckPolicy.ShouldCheck(true, Now, Now.AddMinutes(1), Interval).ShouldBeFalse();
    }
}
