using easyTodo.App.Infrastructure;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class DialWheelTests
{
    [Theory]
    [InlineData(0, 24, 120, 1)]
    [InlineData(23, 24, 120, 0)]
    [InlineData(0, 24, -120, 23)]
    [InlineData(59, 60, 120, 0)]
    [InlineData(0, 60, -120, 59)]
    [InlineData(12, 24, 0, 12)]
    [InlineData(12, 0, 120, 12)]
    public void Wheel_scrolls_one_step_and_wraps_around(int value, int total, int wheelDelta, int expected)
    {
        DialWheel.NextValue(value, total, wheelDelta).ShouldBe(expected);
    }
}
