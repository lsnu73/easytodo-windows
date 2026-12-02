using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using easyTodo.App.Services;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class NotificationPreviewTests
{
    [Fact]
    public void Render_notification_center_preview()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
            var center = new NotificationCenter();
            var now = TimeProvider.System.GetLocalNow();
            center.Refresh([
                new AppNotification(Guid.NewGuid(), NotificationKind.TodoDue, "准备项目周会", "会议将在 10 分钟后开始。", now.AddMinutes(-1), false, null, null, new NotificationAction("查看代办", NotificationActionKind.OpenTask)),
                new AppNotification(Guid.NewGuid(), NotificationKind.Overdue, "提交报销单", "已过截止时间，仍未完成。", now.AddHours(-2), false, null, null, new NotificationAction("完成代办", NotificationActionKind.CompleteTask)),
                new AppNotification(Guid.NewGuid(), NotificationKind.SoftwareError, "界面操作遇到错误", "详情已写入运行日志。", now.AddHours(-3), true, null, null, null),
                new AppNotification(Guid.NewGuid(), NotificationKind.AiConfiguration, "AI 拆解未能完成", "未配置 AI 厂商，已按本地解析创建。", now.AddHours(-4), false, null, null, new NotificationAction("打开模型设置", NotificationActionKind.OpenAiSettings)),
                new AppNotification(Guid.NewGuid(), NotificationKind.ReminderScan, "提醒扫描异常", "提醒扫描失败，请检查运行日志后重试。", now.AddDays(-1), true, null, null, new NotificationAction("重新扫描", NotificationActionKind.RescanReminders)),
                new AppNotification(Guid.NewGuid(), NotificationKind.Milestone, "本周已完成 12 项", "比上周多 3 项，连续打卡 5 天。", now.AddDays(-2), true, null, null, null),
            ]);
            var window = new Window
            {
                Width = 1260,
                Height = 760,
                Content = center,
                Background = new SolidColorBrush(Color.FromRgb(0x6B, 0x4A, 0x2F)),
                ShowActivated = false,
                WindowStyle = WindowStyle.None,
                Left = -10000,
                Top = -10000,
            };
            window.Show();
            window.UpdateLayout();
            center.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1260, 760, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            bitmap.PixelWidth.ShouldBe(1260);
            if (Environment.GetEnvironmentVariable("EASYTODO_NOTIFICATION_PREVIEW") == "1")
                SavePreview(bitmap, "easyTodo-notification-stack.png");

            var cards = Descendants<NotificationEnvelope>(center).ToArray();
            HoverAt(center, new Point(100, 80));
            center.UpdateLayout();
            var expanded = new RenderTargetBitmap(1260, 760, 96, 96, PixelFormats.Pbgra32);
            expanded.Render(window);
            if (Environment.GetEnvironmentVariable("EASYTODO_NOTIFICATION_PREVIEW") == "1")
                SavePreview(expanded, "easyTodo-notification-expanded.png");

            NotificationLetterWindow? letterWindow = null;
            center.NotificationLetterRequested += (notification, sequence, bounds) =>
            {
                letterWindow = new NotificationLetterWindow(window);
                letterWindow.Open(notification, sequence, bounds);
            };
            cards[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonDownEvent,
            });
            center.UpdateLayout();
            WaitUntil(() => letterWindow?.IsVisible == true);
            letterWindow.ShouldNotBeNull();
            letterWindow.IsVisible.ShouldBeTrue();
            var letter = new RenderTargetBitmap((int)letterWindow.Width, (int)letterWindow.Height, 96, 96, PixelFormats.Pbgra32);
            letter.Render(letterWindow);
            if (Environment.GetEnvironmentVariable("EASYTODO_NOTIFICATION_PREVIEW") == "1")
                SavePreview(letter, "easyTodo-notification-letter.png");
            letterWindow.CloseLetter(false);
            window.Close();

            var dir = Path.Combine(Path.GetTempPath(), "easyTodo-notification-preview", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var service = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")));
                var scheduler = new ReminderScheduler(service, Path.Combine(dir, "reminder-state.json"));
                var popup = new ReminderPopupWindow(service, scheduler, () => { })
                {
                    ShowActivated = false,
                    Left = -10000,
                    Top = -10000,
                };
                popup.AddRange([new TodoTask
                {
                    Id = Guid.NewGuid(), Title = "准备项目周会", DeviceId = "preview",
                    ReminderAt = now,
                }]);
                popup.UpdateLayout();
                var mail = new RenderTargetBitmap(392, 208, 96, 96, PixelFormats.Pbgra32);
                mail.Render(popup);
                mail.PixelWidth.ShouldBe(392);
                if (Environment.GetEnvironmentVariable("EASYTODO_NOTIFICATION_PREVIEW") == "1")
                    SavePreview(mail, "easyTodo-reminder-preview.png");
                popup.Close();
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    private static void HoverAt(NotificationCenter center, Point point)
    {
        typeof(NotificationCenter)
            .GetMethod("ResolveHover", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(center, [point]);
    }

    private static void WaitUntil(Func<bool> condition, int timeoutMs = 2000)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(10),
        };
        var deadline = Environment.TickCount64 + timeoutMs;
        timer.Tick += (_, _) =>
        {
            if (condition() || Environment.TickCount64 >= deadline)
            {
                timer.Stop();
                frame.Continue = false;
            }
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void SavePreview(BitmapSource bitmap, string fileName)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(Path.GetTempPath(), fileName));
        encoder.Save(stream);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
}
