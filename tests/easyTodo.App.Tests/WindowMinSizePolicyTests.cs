using easyTodo.App.Infrastructure;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class WindowMinSizePolicyTests
{
    [Theory]
    [InlineData(2560, 1552, 365.5, 500.5)]
    [InlineData(1280, 800, 365.5, 500.5)]
    [InlineData(1280, 752, 365.5, 500.5)]
    [InlineData(1024, 728, 365.5, 500.5)]
    [InlineData(400, 300, 360, 300)]
    [InlineData(300, 400, 300, 360)]
    [InlineData(0, 0, 365.5, 500.5)]
    public void Clamps_requested_minimum_to_screen_work_area(
        double workWidth, double workHeight, double expectedWidth, double expectedHeight)
    {
        var (width, height) = WindowMinSizePolicy.Compute(workWidth, workHeight);
        width.ShouldBe(expectedWidth);
        height.ShouldBe(expectedHeight);
        if (workWidth > 0 && workHeight > 0)
        {
            width.ShouldBeLessThanOrEqualTo(workWidth);
            height.ShouldBeLessThanOrEqualTo(workHeight);
        }
    }
}
