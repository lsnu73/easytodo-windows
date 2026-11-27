using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using easyTodo.App.Views;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class SheetViewAnimationTests
{
    [Fact]
    public void Paper_flips_once_and_restores_transform()
    {
        WpfTestRunner.Run(() =>
        {
            var animationsEnabled = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = true;
            var sheet = new SheetView { Width = 320, Height = 420 };
            var window = new Window { Content = sheet, Width = 500, Height = 600, ShowActivated = false };
            window.Show();
            try
            {
                sheet.ApplyTone("today");
                sheet.UpdateLayout();
                var root = (Grid)sheet.FindName("Root");
                var previousTransform = root.RenderTransform;

                sheet.PlayFlip();

                var flip = root.RenderTransform.ShouldBeOfType<ScaleTransform>();
                flip.ScaleX.ShouldBe(1);
                WaitUntil(() => ReferenceEquals(root.RenderTransform, previousTransform), 1500);
                root.RenderTransform.ShouldBeSameAs(previousTransform);
            }
            finally
            {
                window.Close();
                MainWindow.AnimationsEnabled = animationsEnabled;
            }
        });

        void WaitUntil(Func<bool> condition, int timeoutMilliseconds)
        {
            var frame = new DispatcherFrame();
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            var timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(30),
            };
            timer.Tick += (_, _) =>
            {
                if (!condition() && DateTime.UtcNow < deadline) return;
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
