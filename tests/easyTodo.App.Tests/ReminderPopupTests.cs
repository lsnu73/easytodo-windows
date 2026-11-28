using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using easyTodo.App.Services;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class ReminderPopupTests
{
    [Fact]
    public void Sound_plays_once_for_new_reminders_and_not_for_empty_or_duplicate_batches()
    {
        WpfTestRunner.Run(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "easyTodo-reminder-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            ReminderPopupWindow? popup = null;
            try
            {
                var service = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")));
                var scheduler = new ReminderScheduler(service, Path.Combine(dir, "reminder-state.json"));
                var sounds = 0;
                popup = new ReminderPopupWindow(service, scheduler, () => sounds++);
                popup.ShowActivated = false;
                popup.Left = -10000;
                popup.Top = -10000;
                var first = new TodoTask { Id = Guid.NewGuid(), Title = "第一条", DeviceId = "test", ReminderAt = DateTimeOffset.Now };

                popup.AddRange([]);
                sounds.ShouldBe(0);
                popup.IsVisible.ShouldBeFalse();

                popup.AddRange([first]);
                sounds.ShouldBe(1);
                popup.IsVisible.ShouldBeTrue();

                popup.AddRange([first]);
                sounds.ShouldBe(1);

                popup.AddRange([first with { Id = Guid.NewGuid(), Title = "第二条" }]);
                sounds.ShouldBe(1);
                typeof(ReminderPopupWindow).GetField("_current", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(popup, null);
                typeof(ReminderPopupWindow).GetMethod("ShowNext", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(popup, null);
                sounds.ShouldBe(2);
            }
            finally
            {
                popup?.Close();
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void Core_text_is_larger_and_stamp_is_centered_on_title()
    {
        WpfTestRunner.Run(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "easyTodo-reminder-layout-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            ReminderPopupWindow? popup = null;
            try
            {
                var service = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")));
                var scheduler = new ReminderScheduler(service, Path.Combine(dir, "reminder-state.json"));
                popup = new ReminderPopupWindow(service, scheduler, () => { });
                var title = (TextBlock)popup.FindName("TaskTitle");
                var time = (TextBlock)popup.FindName("DueTimeText");
                var seal = (Grid)popup.FindName("SealStamp");
                var postmark = (FrameworkElement)popup.FindName("PostmarkCanvas");

                title.FontSize.ShouldBe(16.5);
                time.FontSize.ShouldBe(12);
                popup.Resources.Contains("AirmailStripes").ShouldBeFalse();
                postmark.Opacity.ShouldBeLessThanOrEqualTo(0.6);
                var typeLabel = (TextBlock)popup.FindName("NotificationTypeLabel");
                typeLabel.FontSize.ShouldBeLessThan(title.FontSize);
                typeLabel.Text.ShouldBe("待办到期");
                ((RotateTransform)typeLabel.RenderTransform).Angle.ShouldBe(-90);
                Assert.Equal(12, Canvas.GetLeft(typeLabel) + typeLabel.Width / 2, 2);

                var sealCenterX = Canvas.GetLeft(seal) + seal.Width / 2;
                var sealCenterY = Canvas.GetTop(seal) + seal.Height / 2;
                sealCenterX.ShouldBeGreaterThanOrEqualTo(Canvas.GetLeft(title));
                sealCenterX.ShouldBeLessThanOrEqualTo(Canvas.GetLeft(title) + title.Width);
                sealCenterY.ShouldBeGreaterThanOrEqualTo(Canvas.GetTop(title));
                sealCenterY.ShouldBeLessThanOrEqualTo(Canvas.GetTop(title) + title.MaxHeight);
            }
            finally
            {
                popup?.Close();
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
    }

}
