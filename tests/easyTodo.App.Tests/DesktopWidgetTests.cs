using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using easyTodo.App.Services;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class DesktopWidgetTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0,
        TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 27, 12, 0, 0)));

    [Fact]
    public void Foreground_log_sentence_is_human_readable_chinese()
    {
        var desktop = ForegroundWatcher.DescribeForeground("explorer", "Shell_TrayWnd", true);
        desktop.ShouldContain("explorer");
        desktop.ShouldContain("Shell_TrayWnd");
        desktop.ShouldContain("属于桌面层");
        desktop.ShouldNotContain("hwnd=");
        desktop.ShouldNotContain("isDesktop=");
        ForegroundWatcher.DescribeForeground("chrome", "Chrome_WidgetWin_1", false).ShouldContain("属于普通应用");
        ForegroundWatcher.DescribeForeground("", "", true).ShouldContain("未知进程");
        ForegroundWatcher.DescribeForeground("explorer", "", true).ShouldNotContain("窗口类");
    }

    [Fact]
    public void Task_rows_show_due_time_and_relative_reminder_without_clock_time()
    {
        WpfTestRunner.Run(() =>
        {
            var tasks = new[]
            {
                CreateTask("吃饭", 13, 0, 13, 0),
                CreateTask("睡觉", 15, 0, 14, 45),
                CreateTask("延后", 16, 0, 16, 15),
                CreateTask("仅到期", 17, 0),
            };
            using var scope = new WidgetScope(tasks);
            var window = scope.CreateWindow();
            window.Show();
            window.UpdateLayout();

            var list = (ItemsControl)window.FindName("TaskList");
            var rows = ((IEnumerable)list.ItemsSource).Cast<object>().ToArray();
            var metas = rows.Select(row => row.GetType().GetProperty("Meta")!.GetValue(row) as string).ToArray();

            metas.ShouldBe(["13:00 · 准时", "15:00 · 提前15分钟", "16:00 · 延后15分钟", "17:00"]);
            string.Join("|", metas).ShouldNotContain("提醒 13:00");
            string.Join("|", metas).ShouldNotContain("14:45");
        });
    }

    [Fact]
    public void Task_layout_is_single_horizontal_paper_rows_with_hover_and_header_divider()
    {
        WpfTestRunner.Run(() =>
        {
            var tasks = new[] { CreateTask("吃饭", 13, 0, 13, 0), CreateTask("睡觉", 15, 0, 14, 45) };
            using var scope = new WidgetScope(tasks);
            var window = scope.CreateWindow();
            window.Show();
            window.UpdateLayout();

            var header = (FrameworkElement)window.FindName("HeaderBar");
            var divider = (Border)window.FindName("HeaderDivider");
            var list = (ItemsControl)window.FindName("TaskList");
            var row = FindVisualChild<Border>(list.ItemContainerGenerator.ContainerFromIndex(0)!, "TaskRow")!;

            divider.ActualHeight.ShouldBe(1);
            Grid.GetRow(divider).ShouldBe(1);
            var dividerBottom = divider.TranslatePoint(new Point(0, divider.ActualHeight), list).Y;
            var rowTop = row.TranslatePoint(new Point(0, 0), list).Y;
            rowTop.ShouldBe(dividerBottom, $"first row top {rowTop}, divider bottom {dividerBottom}, header {header.ActualHeight}, list {list.ActualHeight}");
            divider.TranslatePoint(new Point(0, divider.ActualHeight), header).Y
                .ShouldBeGreaterThanOrEqualTo(header.ActualHeight - 0.5);

            row.MinHeight.ShouldBe(42);
            row.BorderThickness.Bottom.ShouldBe(1);
            row.Padding.Left.ShouldBe(8);
            var hover = row.Style.Triggers.OfType<Trigger>()
                .Single(trigger => trigger.Property == UIElement.IsMouseOverProperty && (bool)trigger.Value);
            var backgroundSetter = hover.Setters.OfType<Setter>()
                .Single(setter => setter.Property == Border.BackgroundProperty);
            ((int)((SolidColorBrush)backgroundSetter.Value).Color.A).ShouldBeGreaterThan(0);

            var grid = (Grid)row.Child;
            grid.ColumnDefinitions.Count.ShouldBe(2);
            grid.RowDefinitions.Count.ShouldBe(0);
            var title = FindVisualChild<TextBlock>(row, text => text.Text == "吃饭")!;
            var meta = FindVisualChild<TextBlock>(row, text => text.Text == "13:00 · 准时")!;
            Grid.GetColumn(title).ShouldBe(0);
            Grid.GetColumn(meta).ShouldBe(1);
            Grid.GetRow(title).ShouldBe(Grid.GetRow(meta));
        });
    }

    [Fact]
    public void Header_buttons_touch_card_border_and_each_other()
    {
        WpfTestRunner.Run(() =>
        {
            using var scope = new WidgetScope([CreateTask("吃饭", 13, 0, 13, 0)]);
            var window = scope.CreateWindow();
            window.Show();
            window.UpdateLayout();

            var card = (Border)window.FindName("RootCard");
            var header = (FrameworkElement)window.FindName("HeaderBar");
            var minimize = (Button)window.FindName("MinimizeButton");
            var pin = (Button)window.FindName("PinButton");
            var pinRight = pin.TranslatePoint(new Point(pin.ActualWidth, pin.ActualHeight / 2), card);
            var pinLeft = pin.TranslatePoint(new Point(0, pin.ActualHeight / 2), card);
            var minimizeRight = minimize.TranslatePoint(new Point(minimize.ActualWidth, minimize.ActualHeight / 2), card);
            var buttonTop = pin.TranslatePoint(new Point(pin.ActualWidth / 2, 0), card);

            card.Padding.ShouldBe(new Thickness(0));
            header.ActualHeight.ShouldBe(33);
            minimize.ActualHeight.ShouldBe(33);
            pin.ActualHeight.ShouldBe(33);
            Math.Abs(pinRight.X - (card.ActualWidth - card.BorderThickness.Right)).ShouldBeLessThan(0.5);
            Math.Abs(buttonTop.Y - card.BorderThickness.Top).ShouldBeLessThan(0.5);
            Math.Abs(minimizeRight.X - pinLeft.X).ShouldBeLessThan(0.5);
            minimize.Margin.ShouldBe(new Thickness(0));
            pin.Margin.ShouldBe(new Thickness(0));
        });
    }

    [Fact]
    public void Widget_settings_default_to_enabled_and_desktop_only()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-widget-settings-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
            settings.Settings.WidgetEnabled.ShouldBeTrue();
            settings.Settings.WidgetShowInOtherApps.ShouldBeFalse();
            settings.Settings.WidgetPinned.ShouldBeFalse();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Legacy_widget_visibility_settings_migrate_to_display_scope()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-widget-settings-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "settings.json");
        try
        {
            File.WriteAllText(file, """{"WidgetPinned":true,"WidgetHideWhenOtherAppActive":true}""");
            var migrated = new SettingsStore(file).Settings;
            migrated.WidgetShowInOtherApps.ShouldBeTrue();
            migrated.WidgetPinned.ShouldBeTrue();

            File.WriteAllText(file, """{"WidgetPinned":false,"WidgetHideWhenOtherAppActive":false}""");
            new SettingsStore(file).Settings.WidgetShowInOtherApps.ShouldBeTrue();

            File.WriteAllText(file, """{"WidgetPinned":true,"WidgetShowInOtherApps":false}""");
            new SettingsStore(file).Settings.WidgetShowInOtherApps.ShouldBeFalse();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Widget_window_topmost_follows_pin_setting()
    {
        WpfTestRunner.Run(() =>
        {
            using var scope = new WidgetScope([CreateTask("吃饭", 13, 0, 13, 0)]);
            scope.Settings.Settings.WidgetPinned = true;
            var window = scope.CreateWindow();
            window.Show();
            window.UpdateLayout();
            window.Topmost.ShouldBeTrue();
        });
    }

    [Fact]
    public void Visibility_service_creates_and_closes_widget_from_enabled_setting()
    {
        WpfTestRunner.Run(() =>
        {
            using var scope = new WidgetScope([CreateTask("吃饭", 13, 0, 13, 0)]);
            scope.Settings.Settings.WidgetEnabled = false;
            using var watcher = new ForegroundWatcher();
            var service = new WidgetVisibilityService(scope.Settings, scope.Service, watcher);
            try
            {
                service.Start();
                GetWidget(service).ShouldBeNull();

                scope.Settings.Settings.WidgetEnabled = true;
                scope.Settings.Settings.WidgetShowInOtherApps = true;
                scope.Settings.Settings.WidgetPinned = true;
                service.Refresh();
                GetWidget(service).ShouldNotBeNull();
                GetWidget(service)!.Topmost.ShouldBeTrue();

                scope.Settings.Settings.WidgetEnabled = false;
                service.Refresh();
                GetWidget(service).ShouldBeNull();
            }
            finally
            {
                scope.Settings.Settings.WidgetEnabled = false;
                service.Refresh();
            }
        });
    }

    private static DesktopWidgetWindow? GetWidget(WidgetVisibilityService service)
        => (DesktopWidgetWindow?)typeof(WidgetVisibilityService)
            .GetField("_widget", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(service);

    private static TodoTask CreateTask(string title, int dueHour, int dueMinute, int? reminderHour = null, int? reminderMinute = null)
    {
        var due = new DateTimeOffset(Now.Year, Now.Month, Now.Day, dueHour, dueMinute, 0, Now.Offset);
        return new TodoTask
        {
            Id = Guid.NewGuid(),
            Title = title,
            DueAt = due,
            ReminderAt = reminderHour is { } hour && reminderMinute is { } minute
                ? new DateTimeOffset(Now.Year, Now.Month, Now.Day, hour, minute, 0, Now.Offset)
                : null,
            Status = TaskStatus.Active,
            UpdatedAt = Now,
            DeviceId = "test",
        };
    }

    private static T? FindVisualChild<T>(DependencyObject root, string name) where T : FrameworkElement
        => FindVisualChild<T>(root, element => element.Name == name);

    private static T? FindVisualChild<T>(DependencyObject root, Func<T, bool> predicate) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && predicate(match)) return match;
            if (FindVisualChild(child, predicate) is { } found) return found;
        }
        return null;
    }

    private sealed class WidgetScope : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "easyTodo-widget-tests", Guid.NewGuid().ToString("N"));
        private readonly SettingsStore _settings;
        private readonly List<DesktopWidgetWindow> _windows = [];

        public WidgetScope(IReadOnlyList<TodoTask> tasks)
        {
            Directory.CreateDirectory(_directory);
            var store = new MemoryStore(tasks);
            var clock = new FixedTimeProvider(Now);
            _settings = new SettingsStore(Path.Combine(_directory, "settings.json"));
            Service = new TodoService(store, clock);
        }

        public TodoService Service { get; }
        public SettingsStore Settings => _settings;

        public DesktopWidgetWindow CreateWindow()
        {
            var window = new DesktopWidgetWindow(_settings, Service, new FixedTimeProvider(Now));
            _windows.Add(window);
            return window;
        }

        public void Dispose()
        {
            foreach (var window in _windows) window.Close();
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class MemoryStore(IReadOnlyList<TodoTask> tasks) : ITodoStore
    {
        public event EventHandler<TaskSaveFailure>? SaveFailed { add { } remove { } }

        public IReadOnlyList<TodoTask> LoadAll() => tasks;

        public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default) => Task.FromResult(tasks);

        public Task SaveAsync(IReadOnlyList<TodoTask> updated, CancellationToken ct = default)
        {
            tasks = updated;
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.UtcDateTime;
    }
}
