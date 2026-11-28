using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using easyTodo.App;
using easyTodo.App.Ai;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class NotificationTests
{
    [Fact]
    public void Notifications_persist_unread_state_actions_and_mark_all_read()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "notifications.json");
            var service = new NotificationService(path);
            var item = service.Publish(
                NotificationKind.AiConfiguration,
                "AI 拆解未能完成",
                "未配置 AI 厂商",
                action: new NotificationAction("打开模型设置", NotificationActionKind.OpenAiSettings))!;

            service.UnreadCount.ShouldBe(1);
            service.MarkRead(item.Id);
            service.UnreadCount.ShouldBe(0);

            var reloaded = new NotificationService(path);
            var saved = reloaded.Notifications.Single();
            saved.IsRead.ShouldBeTrue();
            saved.Action!.Label.ShouldBe("打开模型设置");
            saved.Action.Kind.ShouldBe(NotificationActionKind.OpenAiSettings);

            reloaded.Publish(NotificationKind.SoftwareError, "错误", "界面异常");
            reloaded.Publish(NotificationKind.Overdue, "过期", "任务未完成");
            reloaded.UnreadCount.ShouldBe(2);
            reloaded.MarkAllRead();
            reloaded.UnreadCount.ShouldBe(0);
            new NotificationService(path).UnreadCount.ShouldBe(0);
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Notifications_keep_exactly_seven_days_and_deduplicate_source_keys()
    {
        var dir = TempDir();
        try
        {
            var now = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
            var clock = new FixedTimeProvider(now);
            var service = new NotificationService(Path.Combine(dir, "notifications.json"), clock);

            service.Publish(NotificationKind.TodoDue, "到期", "任务", sourceKey: "same").ShouldNotBeNull();
            service.Publish(NotificationKind.TodoDue, "重复", "任务", sourceKey: "same").ShouldBeNull();
            service.Publish(NotificationKind.TodoDue, "边界", "任务", occurredAt: now - TimeSpan.FromDays(7)).ShouldNotBeNull();
            service.Publish(NotificationKind.TodoDue, "过旧", "任务", occurredAt: now - TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1))
                .ShouldBeNull();
            service.Notifications.Count.ShouldBe(2);

            clock.Advance(TimeSpan.FromSeconds(1));
            service.PruneExpired();
            service.Notifications.Count.ShouldBe(1);
            service.Notifications[0].Title.ShouldBe("到期");

            clock.Advance(TimeSpan.FromDays(7));
            new NotificationService(Path.Combine(dir, "notifications.json"), clock).Notifications.ShouldBeEmpty();
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "notifications.json")));
            document.RootElement.GetProperty("Notifications").GetArrayLength().ShouldBe(0);
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Corrupt_notification_file_does_not_block_startup_or_future_saves()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "notifications.json");
            File.WriteAllText(path, "{broken");
            var service = new NotificationService(path);
            service.Notifications.ShouldBeEmpty();
            service.Publish(NotificationKind.SoftwareError, "错误", "已恢复");
            new NotificationService(path).Notifications.Count.ShouldBe(1);
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Notification_type_labels_use_formal_wording()
    {
        NewNotification(NotificationKind.TodoDue).TypeLabel.ShouldBe("待办到期");
        NewNotification(NotificationKind.Overdue).TypeLabel.ShouldBe("待办逾期");
        NewNotification(NotificationKind.SoftwareError).TypeLabel.ShouldBe("系统错误");
        NewNotification(NotificationKind.AiConfiguration).TypeLabel.ShouldBe("AI 配置错误");
        NewNotification(NotificationKind.ReminderScan).TypeLabel.ShouldBe("提醒扫描异常");
    }

    [Fact]
    public void Notification_popup_setting_defaults_on_and_roundtrips_off()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "settings.json");
            new SettingsStore(path).Settings.NotificationsShowImmediately.ShouldBeTrue();
            var store = new SettingsStore(path);
            store.Settings.NotificationsShowImmediately = false;
            store.Save();
            new SettingsStore(path).Settings.NotificationsShowImmediately.ShouldBeFalse();
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public async Task Reminder_scan_reports_due_and_overdue_tasks_but_ignores_completed_or_deleted()
    {
        var dir = TempDir();
        try
        {
            var now = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
            var taskPath = Path.Combine(dir, "tasks.json");
            File.WriteAllText(taskPath, LoadConvergence.SerializeFile([
                new TodoTask
                {
                    Id = Guid.NewGuid(), Title = "活动任务", DeviceId = "test",
                    DueAt = now.AddMinutes(-10), ReminderAt = now.AddMinutes(-5),
                },
                new TodoTask
                {
                    Id = Guid.NewGuid(), Title = "无提醒任务", DeviceId = "test",
                    DueAt = now.AddMinutes(-20),
                },
                new TodoTask
                {
                    Id = Guid.NewGuid(), Title = "已完成", DeviceId = "test", Status = TaskStatus.Completed,
                    DueAt = now.AddMinutes(-10), ReminderAt = now.AddMinutes(-5),
                },
                new TodoTask
                {
                    Id = Guid.NewGuid(), Title = "已删除", DeviceId = "test", DeletedAt = now.AddMinutes(-2),
                    DueAt = now.AddMinutes(-10), ReminderAt = now.AddMinutes(-5),
                },
            ]));
            var service = new TodoService(new JsonFileStore(taskPath));
            var scheduler = new ReminderScheduler(service, Path.Combine(dir, "reminder-state.json"), new FixedTimeProvider(now));
            var due = new List<TodoTask>();
            var overdue = new List<TodoTask>();
            scheduler.ReminderDue += due.Add;
            scheduler.TaskOverdue += overdue.Add;

            await scheduler.ScanAsync();
            await scheduler.ScanAsync();

            due.Count.ShouldBe(1);
            due[0].Title.ShouldBe("活动任务");
            overdue.ShouldNotBeEmpty();
            var overdueTitles = overdue.Select(task => task.Title).Distinct().ToArray();
            overdueTitles.Length.ShouldBe(2);
            overdueTitles.ShouldContain("无提醒任务");
            overdueTitles.ShouldContain("活动任务");
            overdue.ShouldAllBe(task => task.Title == "活动任务" || task.Title == "无提醒任务");
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Envelopes_use_distinct_colors_stamps_formal_types_and_larger_content()
    {
        WpfTestRunner.Run(() =>
        {
            var colors = new HashSet<Color>();
            var stamps = new HashSet<string>();
            foreach (var kind in Enum.GetValues<NotificationKind>())
            {
                var notification = NewNotification(kind);
                var card = new NotificationEnvelope();
                card.SetNotification(notification, showCloseButton: true);
                card.Measure(new Size(386, 212));
                card.Arrange(new Rect(0, 0, 386, 212));

                var labels = Descendants<TextBlock>(card).ToArray();
                labels.Any(text => text.Text == notification.TypeLabel).ShouldBeTrue();
                var typeLabel = labels.Single(text => text.Text == notification.TypeLabel);
                var message = labels.Single(text => text.Text == notification.Message);
                var title = labels.Single(text => text.Text == notification.Title);
                typeLabel.FontSize.ShouldBeLessThan(message.FontSize);
                message.FontSize.ShouldBe(12.5);
                title.FontSize.ShouldBe(16.5);
                ((RotateTransform)typeLabel.RenderTransform).Angle.ShouldBe(-90);
                var strip = Descendants<Border>(card).Single(border => Equals(border.Tag, "notification-type-strip"));
                Assert.Equal(12, Canvas.GetLeft(typeLabel) + typeLabel.Width / 2, 2);
                colors.Add(((SolidColorBrush)strip.Background).Color).ShouldBeTrue();
                var edge = Descendants<Border>(card).Single(border => Equals(border.Tag, "notification-edge"));
                edge.Background.ShouldNotBeOfType<DrawingBrush>();
                Descendants<Border>(card).Count(border => Equals(border.Tag, "notification-depth") || Equals(border.Tag, "notification-shadow"))
                    .ShouldBeGreaterThanOrEqualTo(2);
                var stamp = Descendants<Border>(card).Single(border => border.Tag?.ToString()?.StartsWith("notification-stamp:") == true);
                stamps.Add(stamp.Tag!.ToString()!).ShouldBeTrue();
                Descendants<Button>(card).Single(button => Equals(button.Tag, "notification-action"))
                    .Content.ShouldBe("处理");
            }
            colors.Count.ShouldBe(Enum.GetValues<NotificationKind>().Length);
            stamps.Count.ShouldBe(Enum.GetValues<NotificationKind>().Length);
        });
    }

    [Fact]
    public void Center_filters_unread_and_requests_mark_all_read()
    {
        WpfTestRunner.Run(() =>
        {
            var center = new NotificationCenter();
            var first = NewNotification(NotificationKind.TodoDue);
            var second = NewNotification(NotificationKind.SoftwareError);
            center.Refresh([first, second with { IsRead = true }]);
            center.Measure(new Size(410, 560));
            center.Arrange(new Rect(0, 0, 410, 560));
            Descendants<NotificationEnvelope>(center).Count().ShouldBe(2);
            var cards = Descendants<NotificationEnvelope>(center).ToArray();
            cards[0].IsExpanded.ShouldBeFalse();
            cards[1].IsExpanded.ShouldBeFalse();
            cards[^1].Margin.Bottom.ShouldBe(0);
            cards[^1].ActualHeight.ShouldBe(196);
            var firstTop = cards[0].TranslatePoint(new Point(0, 0), center).Y;
            var secondTop = cards[1].TranslatePoint(new Point(0, 0), center).Y;
            Assert.Equal(88, secondTop - firstTop, 2);
            var firstTitle = Descendants<TextBlock>(cards[0]).Single(text => text.Text == first.Title);
            var titleBottom = firstTitle.TranslatePoint(new Point(0, firstTitle.ActualHeight), cards[0]).Y;
            titleBottom.ShouldBeLessThanOrEqualTo(88);

            cards[0].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
            {
                RoutedEvent = UIElement.MouseEnterEvent,
            });
            cards[0].IsExpanded.ShouldBeTrue();
            center.UpdateLayout();
            var expandedSecondTop = cards[1].TranslatePoint(new Point(0, 0), center).Y;
            Assert.Equal(212, expandedSecondTop - firstTop, 2);

            var unread = Descendants<Button>(center).Single(button => button.Content?.ToString()?.StartsWith("未读") == true);
            unread.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Descendants<NotificationEnvelope>(center).Count().ShouldBe(1);

            var requested = false;
            center.MarkAllReadRequested += () => requested = true;
            var markAll = Descendants<Button>(center).Single(button => Equals(button.Content, "全部已读"));
            markAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            requested.ShouldBeTrue();
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Main_window_pops_ai_notification_below_icon_and_action_opens_model_settings(bool animationsEnabled)
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = animationsEnabled;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
                host = BuildHost(dir, settings);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                var notifications = host.Services.GetRequiredService<NotificationService>();
                var item = notifications.Publish(
                    NotificationKind.AiConfiguration, "AI 拆解未能完成", "未配置 AI 厂商",
                    action: new NotificationAction("打开模型设置", NotificationActionKind.OpenAiSettings))!;
                PumpDispatcher();

                var toast = GetField<Popup>(window, "_notificationToastPopup");
                toast.IsOpen.ShouldBeTrue();
                toast.PlacementTarget.ShouldBeSameAs(window.FindName("NotificationButton"));
                toast.VerticalOffset.ShouldBe(6);
                notifications.UnreadCount.ShouldBe(0);
                var card = (NotificationEnvelope)toast.Child!;
                var action = Descendants<Button>(card).Single(button => Equals(button.Tag, "notification-action"));
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpDispatcher();

                notifications.UnreadCount.ShouldBe(0);
                var docs = GetField<SettingsDocumentsOverlay>(window, "_settingsDocs");
                WaitUntil(() =>
                {
                    var front = GetField<FrameworkElement>(docs, "_frontDoc");
                    return front is not null && GetField<SettingsCategory>(front, "Category").Key == "ai";
                });
                docs.IsOpen.ShouldBeTrue();
                docs.ActualWidth.ShouldBeGreaterThan(10);
                var frontDoc = GetField<FrameworkElement>(docs, "_frontDoc");
                GetField<SettingsCategory>(frontDoc, "Category").Key.ShouldBe("ai");
                item.Id.ShouldNotBe(Guid.Empty);
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationsEnabled = animations;
            }
        });
    }

    [Fact]
    public void Ai_notification_during_settings_close_reopens_ai_page()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = true;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                host = BuildHost(dir, new SettingsStore(Path.Combine(dir, "settings.json")));
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                var settingsButton = (Button)window.FindName("SettingsButton");
                settingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var docs = GetField<SettingsDocumentsOverlay>(window, "_settingsDocs");
                WaitUntil(() => !GetField<bool>(docs, "_busy"));
                settingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                docs.IsOpen.ShouldBeFalse();
                GetField<bool>(docs, "_busy").ShouldBeTrue();

                host.Services.GetRequiredService<NotificationService>().Publish(
                    NotificationKind.AiConfiguration, "AI 拆解未能完成", "未配置 AI 厂商",
                    action: new NotificationAction("打开模型设置", NotificationActionKind.OpenAiSettings));
                PumpDispatcher();
                var toast = GetField<Popup>(window, "_notificationToastPopup");
                var card = (NotificationEnvelope)toast.Child!;
                Descendants<Button>(card).Single(button => Equals(button.Tag, "notification-action"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                WaitUntil(() =>
                {
                    if (!docs.IsOpen || GetField<bool>(docs, "_busy")) return false;
                    var front = GetField<FrameworkElement>(docs, "_frontDoc");
                    return front is not null && GetField<SettingsCategory>(front, "Category").Key == "ai";
                });
                docs.IsOpen.ShouldBeTrue();
                var frontDoc = GetField<FrameworkElement>(docs, "_frontDoc");
                GetField<SettingsCategory>(frontDoc, "Category").Key.ShouldBe("ai");
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationsEnabled = animations;
            }
        });
    }

    [Fact]
    public void Silent_or_hidden_notifications_only_increment_unread_badge()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
                settings.Settings.NotificationsShowImmediately = false;
                host = BuildHost(dir, settings);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                var notifications = host.Services.GetRequiredService<NotificationService>();
                var toast = GetField<Popup>(window, "_notificationToastPopup");
                var badge = (Border)window.FindName("NotificationBadge");

                notifications.Publish(NotificationKind.SoftwareError, "错误", "静默通知");
                PumpDispatcher();
                toast.IsOpen.ShouldBeFalse();
                badge.Visibility.ShouldBe(Visibility.Visible);

                settings.Settings.NotificationsShowImmediately = true;
                window.Hide();
                notifications.Publish(NotificationKind.AiConfiguration, "AI", "后台通知");
                PumpDispatcher();
                toast.IsOpen.ShouldBeFalse();
                ((TextBlock)window.FindName("NotificationBadgeText")).Text.ShouldBe("2");

                window.WindowState = WindowState.Normal;
                window.ShowActivated = true;
                window.Show();
                window.ShowActivated = false;
                ((Button)window.FindName("NotificationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var center = GetField<Popup>(window, "_notificationCenterPopup");
                center.IsOpen.ShouldBeTrue();
                notifications.MarkAllRead();
                PumpDispatcher();
                badge.Visibility.ShouldBe(Visibility.Collapsed);
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationsEnabled = animations;
            }
        });
    }

    [Fact]
    public void Overdue_notification_action_completes_the_task()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                var task = new TodoTask
                {
                    Id = Guid.NewGuid(), Title = "过期代办", DeviceId = "test",
                    DueAt = TimeProvider.System.GetLocalNow().AddMinutes(-10),
                };
                host = BuildHost(dir, new SettingsStore(Path.Combine(dir, "settings.json")), [task]);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                var notifications = host.Services.GetRequiredService<NotificationService>();
                notifications.Publish(
                    NotificationKind.Overdue, "代办已过期", "已过截止时间，仍未完成。", task.Id,
                    action: new NotificationAction("完成代办", NotificationActionKind.CompleteTask));
                PumpDispatcher();
                var toast = GetField<Popup>(window, "_notificationToastPopup");
                var card = (NotificationEnvelope)toast.Child!;
                Descendants<Button>(card).Single(button => Equals(button.Tag, "notification-action"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                var service = host.Services.GetRequiredService<TodoService>();
                WaitUntil(() => service.All().Single().Status == TaskStatus.Completed);
                service.All().Single().Status.ShouldBe(TaskStatus.Completed);
                notifications.UnreadCount.ShouldBe(0);
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationsEnabled = animations;
            }
        });
    }

    [Fact]
    public void About_settings_toggle_persists_silent_notification_mode()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                var settingsPath = Path.Combine(dir, "settings.json");
                var settings = new SettingsStore(settingsPath);
                host = BuildHost(dir, settings);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                ((Button)window.FindName("SettingsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var docs = GetField<SettingsDocumentsOverlay>(window, "_settingsDocs");
                docs.ShowCategory("about").ShouldBeTrue();
                docs.MatchEntries("通知").ShouldContain(entry => entry.Key == "about");
                var front = GetField<FrameworkElement>(docs, "_frontDoc");
                var body = GetField<ContentControl>(front, "BodyHost").Content;
                Descendants<TextBlock>((DependencyObject)body!).Any(text => text.Text == "即时弹出").ShouldBeTrue();
                var toggle = Descendants<Border>((DependencyObject)body!)
                    .Single(border => border.Width == 44 && border.Height == 22);
                toggle.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent,
                });

                host.Services.GetRequiredService<SettingsViewModel>().NotificationsShowImmediately.ShouldBeFalse();
                new SettingsStore(settingsPath).Settings.NotificationsShowImmediately.ShouldBeFalse();
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationsEnabled = animations;
            }
        });
    }

    [Fact]
    public void Notification_center_closes_on_background_click_but_stays_open_inside()
    {
        WpfTestRunner.Run(() =>
        {
            var animationsEnabled = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var dir = TempDir();
            IHost? host = null;
            MainWindow? window = null;
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            try
            {
                host = BuildHost(dir, new SettingsStore(Path.Combine(dir, "settings.json")));
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                host.Services.GetRequiredService<NotificationService>().Publish(
                    NotificationKind.SoftwareError, "测试通知", "点击外部应关闭通知中心");
                PumpDispatcher();
                var notificationButton = (Button)window.FindName("NotificationButton");
                notificationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var popup = GetField<Popup>(window, "_notificationCenterPopup");
                var center = (NotificationCenter)popup.Child!;
                popup.IsOpen.ShouldBeTrue();

                var markAll = Descendants<Button>(center).Single(button => Equals(button.Content, "全部已读"));
                markAll.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                });
                popup.IsOpen.ShouldBeTrue();

                var settingsButton = (Button)window.FindName("SettingsButton");
                var outsideClick = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                };
                var outsideHandled = false;
                ((Grid)window.FindName("RootGrid")).PreviewMouseLeftButtonDown += (_, _) => outsideHandled = true;
                settingsButton.RaiseEvent(outsideClick);
                outsideClick.Source.ShouldBeSameAs(settingsButton);
                outsideHandled.ShouldBeTrue();
                popup.IsOpen.ShouldBeFalse();

                notificationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                popup.IsOpen.ShouldBeTrue();
                ((UIElement)window.FindName("DeskCanvas")).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                });
                popup.IsOpen.ShouldBeFalse();
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                DeleteDir(dir);
                MainWindow.AnimationsEnabled = animationsEnabled;
            }
        });
    }

    private static IHost BuildHost(string dir, SettingsStore settings, IReadOnlyCollection<TodoTask>? initialTasks = null)
    {
        var taskPath = Path.Combine(dir, "tasks.json");
        File.WriteAllText(taskPath, LoadConvergence.SerializeFile(initialTasks?.ToList() ?? []));
        return new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(TimeProvider.System);
                services.AddSingleton<ITodoStore>(new JsonFileStore(taskPath));
                services.AddSingleton<TodoService>();
                services.AddSingleton(new NotificationService(Path.Combine(dir, "notifications.json")));
                services.AddSingleton(settings);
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

    private static AppNotification NewNotification(NotificationKind kind) => new(
        Guid.NewGuid(), kind, "测试通知", "这是一条通知正文", TimeProvider.System.GetLocalNow(), false,
        Guid.NewGuid(), null, new NotificationAction("处理", NotificationActionKind.OpenTask));

    private static T GetField<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target)!;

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

    private static void WaitUntil(Func<bool> condition, int timeoutMs = 2000)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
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

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-notification-tests", Guid.NewGuid().ToString("N"));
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
        public void Advance(TimeSpan delta) => now += delta;
    }
}
