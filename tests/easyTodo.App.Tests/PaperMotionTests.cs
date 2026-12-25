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

    [Fact]
    public void Animation_speed_keeps_only_off_and_full_modes()
    {
        System.Enum.GetValues<AnimationSpeed>().ShouldBe([AnimationSpeed.Off, AnimationSpeed.Full]);

        var previous = PaperMotion.Speed;
        try
        {
            PaperMotion.Speed = AnimationSpeed.Off;
            PaperMotion.CurrentDuration.ShouldBe(TimeSpan.Zero);
            PaperMotion.Speed = AnimationSpeed.Full;
            PaperMotion.CurrentDuration.ShouldBe(TimeSpan.FromMilliseconds(300));
        }
        finally
        {
            PaperMotion.Speed = previous;
        }
    }

    [Fact]
    public void Settings_fade_in_and_out_use_the_same_duration()
    {
        var previous = PaperMotion.Speed;
        try
        {
            PaperMotion.Speed = AnimationSpeed.Full;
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
                fadeIn.Duration.ShouldBe(TimeSpan.FromMilliseconds(300));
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
