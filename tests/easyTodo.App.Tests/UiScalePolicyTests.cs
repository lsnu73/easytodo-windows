using easyTodo.App.Infrastructure;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class UiScalePolicyTests
{
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(-100, 800, 1)]
    [InlineData(1024, 768, 1)]
    [InlineData(1280, 720, 1)]
    [InlineData(1280, 800, 1)]
    [InlineData(2000, 600, 1)]
    [InlineData(1920, 1080, 1.5)]
    [InlineData(2048, 1280, 1.6)]
    [InlineData(2560, 1600, 2)]
    [InlineData(3840, 2160, 3)]
    [InlineData(8000, 4500, 4)]
    public void Computes_scale_from_design_baseline(double width, double height, double expected)
    {
        UiScalePolicy.Compute(width, height).ShouldBe(expected, 0.0001);
    }

    [Fact]
    public void Same_physical_resolution_keeps_scale_regardless_of_windows_display_scaling()
    {
        var at100Percent = UiScalePolicy.Compute(1920, 1080);
        var at150Percent = UiScalePolicy.Compute(1280, 720);

        at100Percent.ShouldBe(1.5, 0.0001);
        (at100Percent * 1.0).ShouldBe(at150Percent * 1.5, 0.0001);
    }
}
