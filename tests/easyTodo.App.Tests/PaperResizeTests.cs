using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using easyTodo.App.Views;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class PaperResizeTests
{
    [Fact]
    public void Paper_shadows_refresh_once_after_resize_settles()
    {
        WpfTestRunner.Run(() =>
        {
            var sheet = new SheetView { Width = 320, Height = 420 };
            sheet.ApplyTone("today");
            var day = new DaySheet { Width = 300, Height = 400 };
            var detail = new DetailSheet { Width = 340, Height = 440 };
            var chain = new ChainCanvasSheet { Width = 360, Height = 460 };
            var window = new Window
            {
                Content = new Grid { Children = { sheet, day, detail, chain } },
                Width = 500,
                Height = 600,
                ShowActivated = false,
            };
            window.Show();
            try
            {
                FrameworkElement[] papers = [sheet, day, detail, chain];
                window.UpdateLayout();
                WaitForShadows();
                var previous = papers.Select(paper => ShadowOf(paper).Source).ToArray();

                foreach (var paper in papers)
                {
                    paper.Width += 30;
                    paper.Height += 20;
                }
                window.UpdateLayout();

                papers.Select(paper => ShadowOf(paper).Source).ShouldBe(previous);
                WaitForShadows();
                foreach (var (paper, oldShadow) in papers.Zip(previous))
                {
                    var image = ShadowOf(paper);
                    image.Source.ShouldNotBeSameAs(oldShadow);
                    var bitmap = (BitmapSource)image.Source;
                    bitmap.PixelWidth.ShouldBeGreaterThan(((BitmapSource)oldShadow).PixelWidth);
                    bitmap.PixelHeight.ShouldBeGreaterThan(((BitmapSource)oldShadow).PixelHeight);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Image ShadowOf(FrameworkElement paper) =>
        (Image)paper.FindName("ShadowImage");

    private static void WaitForShadows()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
