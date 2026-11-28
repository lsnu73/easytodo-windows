using System.IO;
using Path = System.IO.Path;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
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
        NewNotification(NotificationKind.Milestone).TypeLabel.ShouldBe("里程碑");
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
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
                var colors = new HashSet<Color>();
                var keys = new HashSet<string>();
                foreach (var kind in Enum.GetValues<NotificationKind>())
                {
                    var notification = NewNotification(kind);
                    var card = new NotificationEnvelope();
                    card.SetNotification(notification, showCloseButton: false);
                    card.SetExpanded(true);
                    card.Measure(new Size(380, 224));
                    card.Arrange(new Rect(0, 0, 380, 224));

                    var labels = Descendants<TextBlock>(card).ToArray();
                    var typeLabel = labels.Single(text => Equals(text.Tag, "notification-type-label"));
                    typeLabel.Text.ShouldNotBeEmpty();
                    var message = labels.Single(text => text.Text == notification.Message);
                    var title = labels.Single(text => text.Text == notification.Title);
                    typeLabel.FontSize.ShouldBe(11);
                    message.FontSize.ShouldBe(13);
                    title.FontSize.ShouldBe(24);
                    ((RotateTransform)typeLabel.RenderTransform).Angle.ShouldBe(-90);
                    var strip = Descendants<Border>(card).Single(border => Equals(border.Tag, "notification-type-strip"));
                    Assert.Equal(22, Canvas.GetLeft(typeLabel) + typeLabel.Height / 2, 2);
                    colors.Add(((SolidColorBrush)strip.Background).Color).ShouldBeTrue();
                    Descendants<Rectangle>(card).Count(rectangle => Equals(rectangle.Tag, "notification-stripe"))
                        .ShouldBe(1);
                    Descendants<FrameworkElement>(card).Count(element => Equals(element.Tag, "notification-dial"))
                        .ShouldBe(1);
                    Descendants<Border>(card).Count(border => Equals(border.Tag, "notification-small-stamp"))
                        .ShouldBe(1);
                    keys.Add(labels.Single(text => Equals(text.Tag, "notification-key")).Text).ShouldBeTrue();
                    var actionText = string.Concat(Descendants<TextBlock>(card)
                        .Where(text => text.Text is "处理" or "DONE" or "OPEN" or "RETRY" or "LOG")
                        .Select(text => text.Text));
                    actionText.ShouldNotBeEmpty();
                }
                colors.Count.ShouldBe(Enum.GetValues<NotificationKind>().Length);
                keys.Count.ShouldBe(Enum.GetValues<NotificationKind>().Length);
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    [Fact]
    public void Center_filters_unread_and_requests_mark_all_read()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
                var center = new NotificationCenter { Width = 1220, Height = 720 };
                var first = NewNotification(NotificationKind.TodoDue);
                var second = NewNotification(NotificationKind.SoftwareError);
                center.Refresh([first, second with { IsRead = true }]);
                center.Measure(new Size(1220, 720));
                center.Arrange(new Rect(0, 0, 1220, 720));
                Descendants<NotificationEnvelope>(center).Count().ShouldBe(2);
                var cards = Descendants<NotificationEnvelope>(center).ToArray();
                cards[0].IsExpanded.ShouldBeFalse();
                cards[1].IsExpanded.ShouldBeFalse();
                cards[^1].Margin.Bottom.ShouldBe(0);
                cards[^1].ActualHeight.ShouldBe(152);
                var firstTop = cards[0].TranslatePoint(new Point(0, 0), center).Y;
                var secondTop = cards[1].TranslatePoint(new Point(0, 0), center).Y;
                Assert.Equal(55, secondTop - firstTop, 2);
                var firstTitle = Descendants<TextBlock>(cards[0]).Single(text => text.Text == first.Title);
                var titleBottom = firstTitle.TranslatePoint(new Point(0, Math.Min(firstTitle.ActualHeight, 32)), cards[0]).Y;
                titleBottom.ShouldBeLessThanOrEqualTo(63);

                cards[0].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
                {
                    RoutedEvent = UIElement.MouseEnterEvent,
                });
                cards[0].IsExpanded.ShouldBeTrue();
                center.UpdateLayout();
                var expandedSecondTop = cards[1].TranslatePoint(new Point(0, 0), center).Y;
                Assert.Equal(224, expandedSecondTop - firstTop, 2);

                var unread = Descendants<Button>(center).Single(button => button.Content?.ToString()?.StartsWith("未读") == true);
                unread.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Descendants<NotificationEnvelope>(center).Count().ShouldBe(1);

                var requested = false;
                center.MarkAllReadRequested += () => requested = true;
                var markAll = Descendants<Button>(center).Single(button => Equals(button.Content, "全部已读"));
                markAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                requested.ShouldBeTrue();
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    [Fact]
    public void Air_mail_layout_matches_stage_card_and_letter_tokens()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
            var card = new NotificationEnvelope();
            card.Width.ShouldBe(380);
            card.Height.ShouldBe(152);
            card.SetExpanded(true);
            card.Height.ShouldBe(224);
            card.Measure(new Size(380, 224));
            card.Arrange(new Rect(0, 0, 380, 224));
            var stripeRectangle = Descendants<Rectangle>(card).Single(rectangle => Equals(rectangle.Tag, "notification-stripe"));
            var stripe = stripeRectangle.Fill.ShouldBeOfType<LinearGradientBrush>();
            stripe.StartPoint.ShouldBe(new Point(0, 36));
            Assert.Equal(36 / Math.Sqrt(2), stripe.EndPoint.X, 3);
            stripe.GradientStops.Count(offset => Math.Abs(offset.Offset - 12 / 36.0) < .0001).ShouldBe(2);
            stripe.GradientStops.Count(offset => Math.Abs(offset.Offset - 18 / 36.0) < .0001).ShouldBe(2);
            stripe.GradientStops.Count(offset => Math.Abs(offset.Offset - 30 / 36.0) < .0001).ShouldBe(2);

            var center = new NotificationCenter { Width = 1220, Height = 720 };
            center.Refresh([NewNotification(NotificationKind.TodoDue)]);
            center.Measure(new Size(1220, 720));
            center.Arrange(new Rect(0, 0, 1220, 720));
            center.UpdateLayout();
            var stage = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-stage"));
            stage.ActualWidth.ShouldBe(1180);
            stage.ActualHeight.ShouldBe(720);
            var letter = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-letter"));
            letter.Width.ShouldBe(560);
            letter.TranslatePoint(new Point(letter.ActualWidth, 0), center).X.ShouldBe(1220);
            Panel.GetZIndex((Canvas)letter.Parent!).ShouldBe(50);
            Panel.GetZIndex(Descendants<NotificationEnvelope>(center).Single()).ShouldBe(1);
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    [Fact]
    public void Center_opens_letter_marks_read_and_routes_letter_actions()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
                var center = new NotificationCenter { Width = 1220, Height = 720 };
                var notification = NewNotification(NotificationKind.TodoDue);
                center.Refresh([notification]);
                center.Measure(new Size(1220, 720));
                center.Arrange(new Rect(0, 0, 1220, 720));
                center.UpdateLayout();
                var card = Descendants<NotificationEnvelope>(center).Single();
                var letter = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-letter"));
                letter.Visibility.ShouldBe(Visibility.Hidden);
                AppNotification? read = null;
                AppNotification? activated = null;
                center.NotificationReadRequested += item => read = item;
                center.NotificationActionRequested += item => activated = item;

                card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent,
                });
                center.UpdateLayout();
                card.IsOpen.ShouldBeTrue();
                letter.Visibility.ShouldBe(Visibility.Visible);
                read?.Id.ShouldBe(notification.Id);

                center.UpdateReadStates([notification with { IsRead = true }]);
                letter.Visibility.ShouldBe(Visibility.Visible);
                var primary = Descendants<Button>(letter).Single(button => Equals(button.Tag, "letter-action"));
                primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                activated?.Id.ShouldBe(notification.Id);
                letter.Visibility.ShouldBe(Visibility.Hidden);
                card.IsOpen.ShouldBeFalse();

                card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent,
                });
                var unread = Descendants<Button>(center).Single(button =>
                    Equals(button.Tag, "notification-filter") && button.Content?.ToString()?.StartsWith("未读") == true);
                unread.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                letter.Visibility.ShouldBe(Visibility.Hidden);
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    [Fact]
    public void Long_stack_keeps_last_card_inside_scroll_extent_and_empty_state_visible()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
                var center = new NotificationCenter { Width = 1220, Height = 720 };
                var notifications = Enumerable.Range(0, 8).Select(_ => NewNotification(NotificationKind.TodoDue)).ToArray();
                center.Refresh(notifications);
                center.Measure(new Size(1220, 720));
                center.Arrange(new Rect(0, 0, 1220, 720));
                center.UpdateLayout();
                var scroll = Descendants<ScrollViewer>(center).Single(viewer => Equals(viewer.Tag, "notification-stack"));
                var stack = (Canvas)scroll.Content!;
                var last = Descendants<NotificationEnvelope>(center).Last();
                var lastBottom = Canvas.GetTop(last) + last.ActualHeight;
                lastBottom.ShouldBeLessThanOrEqualTo(stack.Height);
                stack.Height.ShouldBe(8 * 55 + 97);

                var unread = Descendants<Button>(center).Single(button =>
                    Equals(button.Tag, "notification-filter") && button.Content?.ToString()?.StartsWith("未读") == true);
                center.UpdateReadStates(notifications.Select(item => item with { IsRead = true }).ToArray());
                unread.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                center.UpdateLayout();
                var empty = Descendants<TextBlock>(center).Single(text => text.Text == "没有未读通知");
                empty.Visibility.ShouldBe(Visibility.Visible);
                empty.ActualHeight.ShouldBeGreaterThan(0);
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    [Fact]
    public void Narrow_layout_uses_full_width_stack_and_modal_letter_layer()
    {
        WpfTestRunner.Run(() =>
        {
            var center = new NotificationCenter { Width = 1000, Height = 720 };
            center.Refresh([NewNotification(NotificationKind.TodoDue)]);
            center.Measure(new Size(1000, 720));
            center.Arrange(new Rect(0, 0, 1000, 720));
            center.UpdateLayout();
            var stage = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-stage"));
            stage.ActualWidth.ShouldBe(1000);
            var card = Descendants<NotificationEnvelope>(center).Single();
            card.TranslatePoint(new Point(0, 0), center).X.ShouldBe(28);
            var letter = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-letter"));
            letter.Width.ShouldBe(560);
            Panel.GetZIndex((Canvas)letter.Parent!).ShouldBe(80);
        });
    }

    [Fact]
    public void Extraction_animates_busy_state_and_close_returns_letter_to_envelope()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Full;
            NotificationCenter? center = null;
            try
            {
                center = new NotificationCenter { Width = 1220, Height = 720 };
                center.Refresh([NewNotification(NotificationKind.TodoDue), NewNotification(NotificationKind.SoftwareError)]);
                center.Measure(new Size(1220, 720));
                center.Arrange(new Rect(0, 0, 1220, 720));
                center.UpdateLayout();
                var cards = Descendants<NotificationEnvelope>(center).ToArray();
                var letter = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-letter"));
                ClickCard(cards[0]);
                cards[0].IsOpen.ShouldBeTrue();
                letter.Visibility.ShouldBe(Visibility.Hidden);
                ClickCard(cards[1]);
                WaitUntil(() => letter.IsHitTestVisible, 3000);
                cards[0].IsOpen.ShouldBeTrue();
                cards[1].IsOpen.ShouldBeFalse();
                letter.Visibility.ShouldBe(Visibility.Visible);

                typeof(NotificationCenter).GetMethod("CloseTopLayer",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!
                    .Invoke(center, null);
                letter.IsHitTestVisible.ShouldBeFalse();
                WaitUntil(() => letter.Visibility == Visibility.Hidden, 3000);
                GetField<int>(center, "_openIndex").ShouldBe(-1);
                cards[0].IsOpen.ShouldBeFalse();
            }
            finally
            {
                MainWindow.AnimationMode = AnimationSpeed.Off;
                center?.Refresh([]);
                MainWindow.AnimationMode = animations;
            }
        });
    }

    [Fact]
    public void Software_error_letter_routes_generated_log_action()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
                var center = new NotificationCenter { Width = 1220, Height = 720 };
                var notification = NewNotification(NotificationKind.SoftwareError) with { Action = null };
                center.Refresh([notification]);
                center.Measure(new Size(1220, 720));
                center.Arrange(new Rect(0, 0, 1220, 720));
                center.UpdateLayout();
                ClickCard(Descendants<NotificationEnvelope>(center).Single());
                NotificationAction? requested = null;
                center.NotificationAdditionalActionRequested += (_, action) => requested = action;
                var letter = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-letter"));
                Descendants<Button>(letter).Single(button => Equals(button.Tag, "letter-action"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                requested?.Kind.ShouldBe(NotificationActionKind.OpenLogs);
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    private static void ClickCard(NotificationEnvelope card) => card.RaiseEvent(
        new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
        });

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
    public void Notification_letter_snooze_updates_reminder_without_closing_center()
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
                var now = TimeProvider.System.GetLocalNow();
                var reminderAt = now.AddMinutes(30);
                var task = new TodoTask
                {
                    Id = Guid.NewGuid(), Title = "延期通知", DeviceId = "test",
                    DueAt = now.AddHours(1), ReminderAt = reminderAt,
                };
                host = BuildHost(dir, new SettingsStore(Path.Combine(dir, "settings.json")), [task]);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                var notifications = host.Services.GetRequiredService<NotificationService>();
                notifications.Publish(NotificationKind.TodoDue, "待办到期", task.Title, task.Id,
                    action: new NotificationAction("查看代办", NotificationActionKind.OpenTask));
                PumpDispatcher();
                ((Button)window.FindName("NotificationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var popup = GetField<Popup>(window, "_notificationCenterPopup");
                var center = (NotificationCenter)popup.Child!;
                ClickCard(Descendants<NotificationEnvelope>(center).Single());
                var letter = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-letter"));
                Descendants<Button>(letter).Single(button => Equals(button.Tag, "letter-secondary-action"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                popup.IsOpen.ShouldBeTrue();

                var service = host.Services.GetRequiredService<TodoService>();
                WaitUntil(() => service.All().Single().ReminderAt == reminderAt.AddMinutes(15));
                service.All().Single().ReminderAt.ShouldBe(reminderAt.AddMinutes(15));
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
                var toggle = Descendants<Button>((DependencyObject)body!)
                    .Single(button => Equals(button.Tag, "settings-toggle-button"));
                toggle.Content.ShouldBe("已启用");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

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
                services.AddSingleton<ReminderScheduler>();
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
