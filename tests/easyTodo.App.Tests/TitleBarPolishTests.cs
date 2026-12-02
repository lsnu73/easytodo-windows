using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.App;
using easyTodo.App.Ai;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using easyTodo.Core.Sync;
using easyTodo.Sync.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class TitleBarPolishTests
{
    [Fact]
    public void Title_bar_uses_icon_buttons_three_animation_modes_and_micro_radii()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Full;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                host = BuildHost(dir);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);

                var left = (StackPanel)window.FindName("TitleLeftStack");
                left.Children[0].ShouldBeSameAs(window.FindName("SyncChip"));
                Descendants<TextBlock>(left).Any(text => text.Text == "easyTodo").ShouldBeFalse();
                ((Border)window.FindName("SyncChip")).CornerRadius.ShouldBe(new CornerRadius(10));
                ((TitleSearchBox)window.FindName("TitleSearch")).CornerRadius.ShouldBe(new CornerRadius(4));
                // 高 DPI 下布局 rounding 会让实测高度偏离 DIP 标称值（175% 时 26 → 26.29），留 0.5 容差
                ((Border)window.FindName("AnimModeControl")).ActualHeight.ShouldBe(26, .5);
                ((Button)window.FindName("NotificationButton")).ActualHeight.ShouldBe(26, .5);
                var settings = (Button)window.FindName("SettingsButton");
                settings.ActualHeight.ShouldBe(26, .5);
                settings.Content.ShouldBeOfType<Viewbox>();
                ((string)settings.ToolTip!).ShouldContain("设置");
                Descendants<Border>(settings).ShouldContain(border => border.CornerRadius == new CornerRadius(5));

                window.Width = 940;
                window.UpdateLayout();
                PumpDispatcher();
                var titleBar = (FrameworkElement)window.FindName("TitleBar");
                var search = (TitleSearchBox)window.FindName("TitleSearch");
                var searchLeft = search.TranslatePoint(new Point(0, 0), titleBar).X;
                var controlsRight = left.TranslatePoint(new Point(left.ActualWidth, 0), titleBar).X;
                var captionLeft = ((Button)window.FindName("MinButton")).TranslatePoint(new Point(0, 0), titleBar).X;
                searchLeft.ShouldBeGreaterThanOrEqualTo(controlsRight);
                (searchLeft + search.ActualWidth).ShouldBeLessThanOrEqualTo(captionLeft);

                ((Button)window.FindName("AnimFastButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                MainWindow.AnimationMode.ShouldBe(AnimationSpeed.Fast);
                PaperMotion.CurrentDuration.ShouldBe(TimeSpan.FromMilliseconds(150));

                ((Button)window.FindName("AnimOffButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                MainWindow.AnimationMode.ShouldBe(AnimationSpeed.Off);
                MainWindow.AnimationsEnabled.ShouldBeFalse();
                PaperMotion.CurrentDuration.ShouldBe(TimeSpan.Zero);

                ((Button)window.FindName("AnimFullButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                MainWindow.AnimationMode.ShouldBe(AnimationSpeed.Full);
                PaperMotion.CurrentDuration.ShouldBe(PaperMotion.StandardDuration);

                var render = new RenderTargetBitmap((int)titleBar.ActualWidth, (int)titleBar.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                render.Render(titleBar);
                render.PixelWidth.ShouldBeGreaterThan(0);
                if (Environment.GetEnvironmentVariable("EASYTODO_TITLEBAR_PREVIEW") == "1")
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(render));
                    using var stream = File.Create(Path.Combine(Path.GetTempPath(), "easyTodo-titlebar-preview.png"));
                    encoder.Save(stream);
                }
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Notification_center_closes_on_resize_move_settings_and_outside_click()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationsEnabled = false;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                host = BuildHost(dir);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                var notificationButton = (Button)window.FindName("NotificationButton");
                var center = GetField<Popup>(window, "_notificationCenterPopup");

                notificationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                center.IsOpen.ShouldBeTrue();
                window.Width += 20;
                window.UpdateLayout();
                center.IsOpen.ShouldBeFalse();

                notificationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                center.IsOpen.ShouldBeTrue();
                window.Left += 10;
                center.IsOpen.ShouldBeFalse();

                notificationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                center.IsOpen.ShouldBeTrue();
                ((Button)window.FindName("SettingsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                center.IsOpen.ShouldBeFalse();
                GetField<SettingsDocumentsOverlay>(window, "_settingsDocs").IsOpen.ShouldBeTrue();

                notificationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                center.IsOpen.ShouldBeTrue();
                ((Grid)window.FindName("RootGrid")).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                });
                center.IsOpen.ShouldBeFalse();
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Resize_layout_is_immediate_and_does_not_cache_papers()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Full;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                host = BuildHost(dir);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                WaitForAnimationCaches();

                foreach (var width in new[] { 1000.0, 1100.0, 1250.0 })
                {
                    window.Width = width;
                    window.UpdateLayout();
                }
                PumpDispatcher();

                foreach (var name in new[]
                         {
                             "SheetToday", "SheetTomorrow", "SheetWeek", "SheetCalendar",
                             "SheetCanvas", "SheetUndated", "SheetTrash", "DayPaper",
                             "DetailPaper", "NodePaper", "ChainCanvasPaper",
                         })
                {
                    var paper = (FrameworkElement)window.FindName(name);
                    paper.CacheMode.ShouldBeNull();
                    ((IAnimatable)paper).HasAnimatedProperties.ShouldBeFalse();
                }

                var center = (SheetView)window.FindName("SheetToday");
                Canvas.GetLeft(center).ShouldBe(window.ActualWidth / 2 - center.Width / 2, 0.001);
                Canvas.GetTop(center).ShouldBe(window.ActualHeight / 2 - center.Height / 2, 0.001);
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Sync_status_waits_for_real_sync_and_reports_failures()
    {
        WpfTestRunner.Run(() =>
        {
            var dir = TempDir();
            try
            {
                var now = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
                var taskPath = Path.Combine(dir, "tasks.json");
                File.WriteAllText(taskPath, LoadConvergence.SerializeFile([]));
                var vm = new TaskListViewModel(new TodoService(new JsonFileStore(taskPath)), new FixedTimeProvider(now));

                WeakReferenceMessenger.Default.Send(new TasksChangedMessage());
                PumpDispatcher();
                vm.SyncBusy.ShouldBeFalse();
                vm.SyncText.ShouldBe("等待同步");

                vm.UpdateSyncStatus(new SyncStatus(SyncPhase.Online, false, now));
                PumpDispatcher();
                vm.SyncText.ShouldBe($"上次同步 {now.ToLocalTime():HH:mm}");

                vm.UpdateSyncStatus(new SyncStatus(SyncPhase.Offline, false, null));
                PumpDispatcher();
                vm.SyncText.ShouldStartWith("已离线");
            }
            finally { DeleteDir(dir); }
        });
    }

    private static IHost BuildHost(string dir)
    {
        var taskPath = Path.Combine(dir, "tasks.json");
        File.WriteAllText(taskPath, LoadConvergence.SerializeFile([]));
        return new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(TimeProvider.System);
                services.AddSingleton<ITodoStore>(new JsonFileStore(taskPath));
                services.AddSingleton<TodoService>();
                services.AddSingleton(new NotificationService(Path.Combine(dir, "notifications.json")));
                services.AddSingleton(new SettingsStore(Path.Combine(dir, "settings.json")));
                services.AddSingleton(new CanvasLayoutStore(Path.Combine(dir, "canvas-layout.json")));
                services.AddSingleton(new AiConfigFileService(Path.Combine(dir, "providers.json"), _ => new byte[32]));
                services.AddSingleton<AiModelListClient>();
                services.AddSingleton<SettingsViewModel>();
                services.AddSingleton<AiTaskGenerator>();
                services.AddSingleton<HotkeyService>();
                services.AddSingleton<PageNavigationService>();
                services.AddSingleton<TaskListViewModel>();
                services.AddSingleton<CanvasViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();
    }

    private static void PrepareWindow(MainWindow window)
    {
        window.WindowState = WindowState.Normal;
        window.Width = 1200;
        window.Height = 800;
        window.Left = -10000;
        window.Top = -10000;
        window.ShowActivated = false;
        window.Show();
        window.UpdateLayout();
    }

    private static void WaitForAnimationCaches()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(450),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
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

    private static T GetField<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static void PumpDispatcher()
    {
        for (var i = 0; i < 4; i++)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-titlebar-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDir(string dir)
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
