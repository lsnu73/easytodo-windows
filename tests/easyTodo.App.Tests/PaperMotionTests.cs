using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using easyTodo.App.Infrastructure;
using easyTodo.App.Views;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public class PaperMotionTests
{
    [Fact]
    public void Standard_duration_matches_todo_sheet_switch_speed()
    {
        PaperMotion.StandardDuration.ShouldBe(TimeSpan.FromMilliseconds(300));
    }

    [Theory]
    [InlineData(AnimationSpeed.Full, 300)]
    [InlineData(AnimationSpeed.Fast, 150)]
    public void Settings_fade_in_and_out_use_the_same_duration(AnimationSpeed speed, int expectedMs)
    {
        var previous = PaperMotion.Speed;
        try
        {
            PaperMotion.Speed = speed;
            WpfTestRunner.Run(() =>
            {
                var target = new Border();
                var fadeIn = new DoubleAnimation();
                var fadeOut = new DoubleAnimation();
                var animateOpacity = typeof(SettingsDocumentsOverlay).GetMethod(
                    "AnimateOpacity", BindingFlags.Static | BindingFlags.NonPublic)!;

                animateOpacity.Invoke(null, [target, 1d, fadeIn]);
                animateOpacity.Invoke(null, [target, 0d, fadeOut]);

                fadeIn.To.ShouldBe(1);
                fadeOut.To.ShouldBe(0);
                fadeIn.Duration.ShouldBe(TimeSpan.FromMilliseconds(expectedMs));
                fadeOut.Duration.ShouldBe(fadeIn.Duration);
                fadeIn.BeginTime.ShouldBe(TimeSpan.Zero);
                fadeOut.BeginTime.ShouldBe(TimeSpan.Zero);
            });
        }
        finally
        {
            PaperMotion.Speed = previous;
        }
    }
}
