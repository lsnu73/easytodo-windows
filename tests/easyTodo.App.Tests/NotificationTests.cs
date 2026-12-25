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
    public void Delete_removes_single_notification_and_persists_empty_state()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "notifications.json");
            var service = new NotificationService(path);
            var done = service.Publish(NotificationKind.Overdue, "待办逾期", "写周报",
                action: new NotificationAction("完成待办", NotificationActionKind.CompleteTask))!;
            var keep = service.Publish(NotificationKind.SoftwareError, "错误", "详情")!;

            service.Delete(done.Id).ShouldBeTrue();
            service.Delete(done.Id).ShouldBeFalse();

            service.Notifications.ShouldHaveSingleItem().Id.ShouldBe(keep.Id);
            service.UnreadCount.ShouldBe(1);
            new NotificationService(path).Notifications.ShouldHaveSingleItem().Id.ShouldBe(keep.Id);
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Overdue_publish_replaces_due_notification_for_same_task()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "notifications.json");
            var service = new NotificationService(path);
            var taskId = Guid.NewGuid();
            var otherId = Guid.NewGuid();
            var due = service.Publish(NotificationKind.TodoDue, "待办到期", "写周报", taskId,
                sourceKey: $"{taskId:N}@2026-12-08T09:00:00")!;
            var otherDue = service.Publish(NotificationKind.TodoDue, "待办到期", "别的待办", otherId)!;

            var overdue = service.Publish(NotificationKind.Overdue, "待办逾期", "写周报", taskId,
                sourceKey: $"{taskId:N}@2026-12-08T09:00:00")!;
            overdue.Kind.ShouldBe(NotificationKind.Overdue);

            service.Notifications.Any(notification => notification.Id == due.Id).ShouldBeFalse();
            service.Notifications.ShouldContain(notification => notification.Id == otherDue.Id);
            service.Notifications.Count(notification => notification.TaskId == taskId).ShouldBe(1);

            var reloaded = new NotificationService(path);
            reloaded.Notifications.Any(notification => notification.Id == due.Id).ShouldBeFalse();
            reloaded.Notifications.Count(notification => notification.TaskId == taskId).ShouldBe(1);
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Delete_task_reminders_drops_due_and_overdue_records_for_task()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "notifications.json");
            var taskId = Guid.NewGuid();
            var otherId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            object Record(string kind, string message, Guid owner) => new
            {
                Id = Guid.NewGuid(),
                Kind = kind,
                Title = "通知",
                Message = message,
                OccurredAt = now,
                IsRead = false,
                TaskId = owner,
                SourceKey = (string?)null,
                Action = (object?)null,
            };
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                Notifications = new[]
                {
                    Record("TodoDue", "写周报", taskId),
                    Record("Overdue", "写周报", taskId),
                    Record("SoftwareError", "同待办的系统错误", taskId),
                    Record("TodoDue", "别的待办", otherId),
                },
            }));
            var service = new NotificationService(path);
            service.Notifications.Count.ShouldBe(4);

            service.DeleteTaskReminders(taskId).ShouldBe(2);
            service.DeleteTaskReminders(taskId).ShouldBe(0);
            service.Notifications.Count.ShouldBe(2);
            service.Notifications.ShouldContain(notification =>
                notification.Kind == NotificationKind.SoftwareError && notification.TaskId == taskId);
            service.Notifications.ShouldContain(notification => notification.TaskId == otherId);
            new NotificationService(path).Notifications.Count.ShouldBe(2);
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Task_title_emphasis_drops_legacy_tail_and_sizes_one_below_type_name()
    {
        NotificationEnvelope.TaskTitleFontSize.ShouldBe(NotificationEnvelope.TypeTitleFontSize - 1);
        NotificationEnvelope.TaskTitleExpandedFontSize.ShouldBe(NotificationEnvelope.TypeTitleExpandedFontSize - 1);

        var overdue = NewNotification(NotificationKind.Overdue)
            with { Message = $"写周报{NotificationEnvelope.OverdueMessageTail}" };
        NotificationEnvelope.BuildTaskTitle(overdue).ShouldBe("写周报");
        NotificationEnvelope.UsesTaskTitleHighlight(overdue.Kind).ShouldBeTrue();

        var due = NewNotification(NotificationKind.TodoDue) with { Message = "写周报" };
        NotificationEnvelope.BuildTaskTitle(due).ShouldBe("写周报");
        NotificationEnvelope.UsesTaskTitleHighlight(due.Kind).ShouldBeTrue();

        var error = NewNotification(NotificationKind.SoftwareError);
        NotificationEnvelope.BuildTaskTitle(error).ShouldBe(error.Message);
        NotificationEnvelope.UsesTaskTitleHighlight(error.Kind).ShouldBeFalse();
    }

    [Fact]
    public void Due_notification_message_is_the_bare_task_title()
    {
        var task = new TodoTask
        {
            Id = Guid.NewGuid(),
            Title = "写周报",
            Kind = TaskKind.Link,
            Status = TaskStatus.Active,
            DueAt = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero),
            Reminder = new ReminderRule(ReminderMode.OnTime, null),
            UpdatedAt = DateTimeOffset.UtcNow,
            DeviceId = "test",
        };
        var due = ReminderNotifications.Build(task);
        due.Title.ShouldBe("待办到期");
        due.Message.ShouldBe("写周报");
        due.Action.Label.ShouldBe("查看待办");
    }

    [Fact]
    public void Delete_all_clears_notifications_and_persists_empty_state()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "notifications.json");
            var service = new NotificationService(path);
            service.Publish(NotificationKind.TodoDue, "到期", "任务");
            service.Publish(NotificationKind.SoftwareError, "错误", "详情");
            service.DeleteAll();
            service.Notifications.ShouldBeEmpty();
            service.UnreadCount.ShouldBe(0);
            new NotificationService(path).Notifications.ShouldBeEmpty();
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
                    var summary = labels.Single(text => Equals(text.Tag, "notification-summary"));
                    var subtitle = labels.Single(text => Equals(text.Tag, "notification-subtitle"));
                    // 待办类摘要用内联荧光笔渲染，TextBlock.Text 不再回读纯文本；错误类正文在副标题
                    var message = notification.Kind == NotificationKind.SoftwareError ? subtitle : summary;
                    var title = labels.Single(text => text.Text == notification.Title);
                    var key = labels.Single(text => Equals(text.Tag, "notification-key"));
                    key.Text.ShouldNotBeEmpty();
                    message.FontSize.ShouldBe(kind switch
                    {
                        NotificationKind.SoftwareError => 11.5,
                        NotificationKind.TodoDue or NotificationKind.Overdue => NotificationEnvelope.TaskTitleExpandedFontSize,
                        _ => NotificationEnvelope.PlainSummaryFontSize,
                    });
                    title.FontSize.ShouldBe(24);
                    colors.Add(((SolidColorBrush)key.Foreground).Color).ShouldBeTrue();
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
                var center = new NotificationCenter();
                var first = NewNotification(NotificationKind.TodoDue);
                var second = NewNotification(NotificationKind.SoftwareError);
                center.Refresh([first, second with { IsRead = true }]);
                center.Measure(new Size(center.Width, center.Height));
                center.Arrange(new Rect(0, 0, center.Width, center.Height));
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

                HoverAt(center, new Point(100, 30));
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

                var scroll = Descendants<ScrollViewer>(center).Single(viewer => Equals(viewer.Tag, "notification-stack"));
                scroll.VerticalScrollBarVisibility.ShouldBe(ScrollBarVisibility.Hidden);
                var deleteAllRequested = false;
                center.DeleteAllRequested += () => deleteAllRequested = true;
                var deleteAll = Descendants<Button>(center).Single(button => Equals(button.Tag, "notification-delete-all"));
                deleteAll.IsEnabled.ShouldBeTrue();
                deleteAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                deleteAllRequested.ShouldBeTrue();
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    [Fact]
    public void Hover_expands_immediately_and_reveals_details()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Full;
            NotificationCenter? center = null;
            try
            {
                center = new NotificationCenter();
                center.Refresh([NewNotification(NotificationKind.TodoDue), NewNotification(NotificationKind.SoftwareError)]);
                center.Measure(new Size(center.Width, center.Height));
                center.Arrange(new Rect(0, 0, center.Width, center.Height));
                center.UpdateLayout();
                var card = Descendants<NotificationEnvelope>(center).First();
                var summary = Descendants<TextBlock>(card).Single(text => Equals(text.Tag, "notification-summary"));

                HoverAt(center, new Point(100, 30));
                card.IsExpanded.ShouldBeTrue();
                WaitUntil(() => summary.Opacity > .99, 1200);

                HoverAt(center, new Point(100, 999));
                card.IsExpanded.ShouldBeFalse();
            }
            finally
            {
                MainWindow.AnimationMode = AnimationSpeed.Off;
                center?.Refresh([]);
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Hover_switches_to_next_card_immediately_without_gap()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Full;
            NotificationCenter? center = null;
            try
            {
                center = new NotificationCenter();
                center.Refresh([
                    NewNotification(NotificationKind.TodoDue),
                    NewNotification(NotificationKind.SoftwareError),
                    NewNotification(NotificationKind.Overdue),
                    NewNotification(NotificationKind.SoftwareError),
                    NewNotification(NotificationKind.SoftwareError),
                    NewNotification(NotificationKind.SoftwareError),
                ]);
                center.Measure(new Size(center.Width, center.Height));
                center.Arrange(new Rect(0, 0, center.Width, center.Height));
                center.UpdateLayout();
                var cards = Descendants<NotificationEnvelope>(center).ToArray();

                HoverAt(center, new Point(100, 30));
                cards[0].IsExpanded.ShouldBeTrue();
                WaitFor(450);
                var expandedBottom = Canvas.GetTop(cards[0]) + cards[0].ActualHeight;
                Assert.Equal(0, Canvas.GetTop(cards[1]) - expandedBottom, 2);

                HoverAt(center, new Point(100, 230));
                cards[0].IsExpanded.ShouldBeFalse();
                cards[1].IsExpanded.ShouldBeTrue();
                cards[4].IsExpanded.ShouldBeFalse();

                cards[4].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
                {
                    RoutedEvent = UIElement.MouseEnterEvent,
                });
                cards[1].IsExpanded.ShouldBeTrue();
                cards[4].IsExpanded.ShouldBeFalse();
            }
            finally
            {
                MainWindow.AnimationMode = AnimationSpeed.Off;
                center?.Refresh([]);
                MainWindow.AnimationMode = previousMode;
            }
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

            var center = new NotificationCenter();
            var notification = NewNotification(NotificationKind.TodoDue);
            center.Refresh([notification]);
            center.Measure(new Size(center.Width, center.Height));
            center.Arrange(new Rect(0, 0, center.Width, center.Height));
            center.UpdateLayout();
            var stage = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-stage"));
            var centerCard = Descendants<NotificationEnvelope>(center).Single();
            stage.ActualWidth.ShouldBe(NotificationCenter.ClosedWidth);
            center.Width.ShouldBe(NotificationCenter.ClosedWidth);
            center.Height.ShouldBeLessThan(560);
            Descendants<Border>(center).Any(border => Equals(border.Tag, "notification-letter")).ShouldBeFalse();

            AppNotification? requested = null;
            var requestedBounds = Rect.Empty;
            var requestedSequence = 0;
            center.NotificationLetterRequested += (item, sequence, bounds) =>
            {
                requested = item;
                requestedSequence = sequence;
                requestedBounds = bounds;
            };
            ClickCard(centerCard);
            center.UpdateLayout();
            WaitUntil(() => requested is not null);
            requested?.Id.ShouldBe(notification.Id);
            requestedSequence.ShouldBe(1);
            requestedBounds.Width.ShouldBe(380);
            requestedBounds.Height.ShouldBe(224);
            center.Width.ShouldBe(NotificationCenter.ClosedWidth);
            stage.ActualWidth.ShouldBe(NotificationCenter.ClosedWidth);
            Descendants<Border>(center).Any(border => Equals(border.Tag, "notification-letter")).ShouldBeFalse();
            Panel.GetZIndex(centerCard).ShouldBe(1);
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    [Fact]
    public void Center_requests_separate_letter_window_and_marks_read()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
                var center = new NotificationCenter();
                var notification = NewNotification(NotificationKind.TodoDue);
                center.Refresh([notification]);
                center.Measure(new Size(center.Width, center.Height));
                center.Arrange(new Rect(0, 0, center.Width, center.Height));
                center.UpdateLayout();
                var card = Descendants<NotificationEnvelope>(center).Single();
                AppNotification? read = null;
                AppNotification? requested = null;
                center.NotificationReadRequested += item => read = item;
                center.NotificationLetterRequested += (item, _, _) => requested = item;

                ClickCard(card);
                center.UpdateLayout();
                WaitUntil(() => read is not null && requested is not null);
                read?.Id.ShouldBe(notification.Id);
                requested?.Id.ShouldBe(notification.Id);
                Descendants<Border>(center).Any(border => Equals(border.Tag, "notification-letter")).ShouldBeFalse();

                center.UpdateReadStates([notification with { IsRead = true }]);
                var unread = Descendants<Button>(center).Single(button =>
                    Equals(button.Tag, "notification-filter") && button.Content?.ToString()?.StartsWith("未读") == true);
                unread.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Descendants<NotificationEnvelope>(center).ShouldBeEmpty();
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
                var center = new NotificationCenter();
                var notifications = Enumerable.Range(0, 8).Select(_ => NewNotification(NotificationKind.TodoDue)).ToArray();
                center.Refresh(notifications);
                center.Measure(new Size(center.Width, center.Height));
                center.Arrange(new Rect(0, 0, center.Width, center.Height));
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
    public void Letter_window_opens_to_the_right_and_closes_without_closing_owner()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var owner = new Window
            {
                Width = 1200,
                Height = 800,
                ShowActivated = false,
                Left = -10000,
                Top = -10000,
            };
            owner.Show();
            var letterWindow = new NotificationLetterWindow(owner);
            try
            {
                var work = SystemParameters.WorkArea;
                var envelope = new Rect(work.Left + 100, work.Top + 100, 380, 152);
                letterWindow.Open(NewNotification(NotificationKind.TodoDue), 1, envelope);
                letterWindow.IsVisible.ShouldBeTrue();
                letterWindow.Topmost.ShouldBeFalse();
                letterWindow.Owner.ShouldBeSameAs(owner);
                if (envelope.Right + 12 + letterWindow.Width <= work.Right - 8)
                    letterWindow.Left.ShouldBe(envelope.Right + 12);
                var letter = Descendants<Border>(letterWindow).Single(border => Equals(border.Tag, "notification-letter"));
                letter.Width.ShouldBe(560);

                letterWindow.CloseLetter(false);
                letterWindow.IsVisible.ShouldBeFalse();
                owner.IsVisible.ShouldBeTrue();
            }
            finally
            {
                letterWindow.Close();
                owner.Close();
                MainWindow.AnimationsEnabled = animations;
            }
        });
    }

    [Fact]
    public void Letter_window_animates_open_and_close()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Full;
            var owner = new Window { ShowActivated = false, Left = -10000, Top = -10000 };
            owner.Show();
            var letterWindow = new NotificationLetterWindow(owner);
            try
            {
                letterWindow.Open(NewNotification(NotificationKind.TodoDue), 1, new Rect(100, 100, 380, 152));
                var letter = Descendants<Border>(letterWindow).Single(border => Equals(border.Tag, "notification-letter"));
                letter.IsHitTestVisible.ShouldBeFalse();
                WaitUntil(() => letter.IsHitTestVisible, 1000);

                letterWindow.CloseLetter();
                letter.IsHitTestVisible.ShouldBeFalse();
                WaitUntil(() => !letterWindow.IsVisible, 1000);
                owner.IsVisible.ShouldBeTrue();
            }
            finally
            {
                letterWindow.Close();
                owner.Close();
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Letter_window_uses_notification_popup_bounds_for_final_position()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var owner = new Window { ShowActivated = false, Left = -10000, Top = -10000 };
            owner.Show();
            var letterWindow = new NotificationLetterWindow(owner);
            try
            {
                var host = new Rect(100, 100, 428, 400);
                letterWindow.Open(NewNotification(NotificationKind.TodoDue), 1,
                    new Rect(120, 140, 380, 224), host);
                letterWindow.Left.ShouldBe(host.Right + 8);
                letterWindow.Top.ShouldBe(host.Top + 12);
            }
            finally
            {
                letterWindow.Close();
                owner.Close();
                MainWindow.AnimationsEnabled = animations;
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
            var owner = new Window { ShowActivated = false, Left = -10000, Top = -10000 };
            owner.Show();
            var letterWindow = new NotificationLetterWindow(owner);
            try
            {
                var notification = NewNotification(NotificationKind.SoftwareError) with { Action = null };
                NotificationAction? requested = null;
                letterWindow.AdditionalActionRequested += (_, action) => requested = action;
                letterWindow.Open(notification, 1, new Rect(100, 100, 380, 152));
                var letter = Descendants<Border>(letterWindow).Single(border => Equals(border.Tag, "notification-letter"));
                Descendants<Button>(letter).Single(button => Equals(button.Tag, "letter-action"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                requested?.Kind.ShouldBe(NotificationActionKind.OpenLogs);
            }
            finally
            {
                letterWindow.Close();
                owner.Close();
                MainWindow.AnimationsEnabled = animations;
            }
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
    public void Main_window_notification_action_opens_model_settings(bool animationsEnabled)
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
                WaitFor(350);
                var notifications = host.Services.GetRequiredService<NotificationService>();
                var item = notifications.Publish(
                    NotificationKind.AiConfiguration, "AI 拆解未能完成", "未配置 AI 厂商",
                    action: new NotificationAction("打开模型设置", NotificationActionKind.OpenAiSettings))!;
                PumpDispatcher();

                ((Button)window.FindName("NotificationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var center = (NotificationCenter)GetField<Popup>(window, "_notificationCenterPopup").Child!;
                center.UpdateLayout();
                var card = Descendants<NotificationEnvelope>(center).Single();
                HoverAt(center, new Point(100, 30));
                WaitUntil(() => card.IsExpanded);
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
                    Id = Guid.NewGuid(), Title = "过期待办", DeviceId = "test",
                    DueAt = TimeProvider.System.GetLocalNow().AddMinutes(-10),
                };
                host = BuildHost(dir, new SettingsStore(Path.Combine(dir, "settings.json")), [task]);
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                var notifications = host.Services.GetRequiredService<NotificationService>();
                notifications.Publish(
                    NotificationKind.Overdue, "待办已过期", "已过截止时间，仍未完成。", task.Id,
                    action: new NotificationAction("完成待办", NotificationActionKind.CompleteTask));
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
    public void Notification_letter_snooze_updates_reminder()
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
                WaitFor(350);
                var notifications = host.Services.GetRequiredService<NotificationService>();
                notifications.Publish(NotificationKind.TodoDue, "待办到期", task.Title, task.Id,
                    action: new NotificationAction("查看待办", NotificationActionKind.OpenTask));
                PumpDispatcher();
                ((Button)window.FindName("NotificationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var popup = GetField<Popup>(window, "_notificationCenterPopup");
                var center = (NotificationCenter)popup.Child!;
                ClickCard(Descendants<NotificationEnvelope>(center).Single());
                var letterWindow = GetField<NotificationLetterWindow>(window, "_notificationLetterWindow");
                WaitUntil(() => letterWindow.IsVisible);
                letterWindow.IsVisible.ShouldBeTrue();
                var letter = Descendants<Border>(letterWindow).Single(border => Equals(border.Tag, "notification-letter"));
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
                window.UpdateLayout();
                docs.UpdateLayout();
                docs.MatchEntries("通知").ShouldContain(entry => entry.Key == "about");
                var front = GetField<FrameworkElement>(docs, "_frontDoc");
                var body = GetField<ContentControl>(front, "BodyHost").Content;
                Descendants<TextBlock>((DependencyObject)body!).Any(text => text.Text == "即时弹出").ShouldBeTrue();
                // 关于页含「即时弹出」「自动检查」等多枚开关，按渲染顺序取第一枚即通知开关
                var toggle = Descendants<Button>((DependencyObject)body!)
                    .First(button => Equals(button.Tag, "settings-toggle-button"));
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
    public void Switching_software_closes_notification_center_and_letter_window()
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
                host = BuildHost(dir, new SettingsStore(Path.Combine(dir, "settings.json")));
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                WaitFor(350);
                host.Services.GetRequiredService<NotificationService>().Publish(
                    NotificationKind.SoftwareError, "测试通知", "切换软件应关闭通知");
                PumpDispatcher();
                ((Button)window.FindName("NotificationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var popup = GetField<Popup>(window, "_notificationCenterPopup");
                var center = (NotificationCenter)popup.Child!;
                var card = Descendants<NotificationEnvelope>(center).Single();
                var letterWindow = GetField<NotificationLetterWindow>(window, "_notificationLetterWindow");

                ClickCard(card);
                WaitUntil(() => letterWindow.IsVisible);
                WaitFor(600);
                popup.IsOpen.ShouldBeTrue();
                var centerOrigin = center.PointToScreen(new Point(0, 0));
                Math.Abs(letterWindow.Left - (centerOrigin.X + center.ActualWidth * center.LayoutScale + 8)).ShouldBeLessThan(1);
                typeof(MainWindow).GetMethod("OnApplicationDeactivated", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [Application.Current, EventArgs.Empty]);
                letterWindow.IsVisible.ShouldBeFalse();
                popup.IsOpen.ShouldBeFalse();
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
    public void Main_window_delete_all_clears_records()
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
                host = BuildHost(dir, new SettingsStore(Path.Combine(dir, "settings.json")));
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                PrepareWindow(window);
                WaitFor(350);
                var notifications = host.Services.GetRequiredService<NotificationService>();
                notifications.Publish(NotificationKind.SoftwareError, "错误一", "详情一");
                notifications.Publish(NotificationKind.Overdue, "错误二", "详情二");
                PumpDispatcher();

                ((Button)window.FindName("NotificationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var popup = GetField<Popup>(window, "_notificationCenterPopup");
                var center = (NotificationCenter)popup.Child!;
                Descendants<Button>(center).Single(button => Equals(button.Tag, "notification-delete-all"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpDispatcher();
                notifications.Notifications.ShouldBeEmpty();
                popup.IsOpen.ShouldBeTrue();
                Descendants<NotificationEnvelope>(center).ShouldBeEmpty();
                Descendants<Button>(center).Single(button => Equals(button.Tag, "notification-delete-all"))
                    .IsEnabled.ShouldBeFalse();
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

    [Fact]
    public void Overdue_publish_separates_occurrence_from_publish_time()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "notifications.json");
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 11, 28, 14, 30, 0, TimeSpan.Zero));
            var now = clock.GetLocalNow();
            var due = now - TimeSpan.FromHours(3);
            var service = new NotificationService(path, clock);
            var item = service.Publish(
                NotificationKind.Overdue, "待办逾期", $"写周报{NotificationEnvelope.OverdueMessageTail}",
                taskId: Guid.NewGuid(), sourceKey: "ovr", action: null, occurredAt: due)!;

            item.OccurredAt.ShouldBe(due);
            item.PublishedAt.ShouldBe(now);

            new NotificationService(path, clock).Notifications.Single().PublishedAt.ShouldBe(now);

            File.WriteAllText(path, """
                {"Notifications":[{"Id":"8b9e0a6a-3e1d-4a2c-9b7f-6d5c4b3a2918","Kind":"Overdue","Title":"待办逾期",
                 "Message":"旧记录 已过截止时间，仍未完成。","OccurredAt":"2026-11-28T09:05:00+00:00","IsRead":false,
                 "TaskId":null,"SourceKey":null,"Action":null}]}
                """);
            new NotificationService(path, clock).Notifications.Single().PublishedAt.ShouldBeNull();
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Card_hit_test_prefers_topmost_envelope_and_rejects_outside_points()
    {
        var bounds = new (double Top, double Height)[] { (0, 152), (55, 152), (110, 152) };
        NotificationCenter.HitCardIndex(bounds, new Point(10, 10)).ShouldBe(0);
        NotificationCenter.HitCardIndex(bounds, new Point(10, 60)).ShouldBe(1);
        NotificationCenter.HitCardIndex(bounds, new Point(10, 120)).ShouldBe(2);
        NotificationCenter.HitCardIndex(bounds, new Point(-1, 10)).ShouldBe(-1);
        NotificationCenter.HitCardIndex(bounds, new Point(500, 10)).ShouldBe(-1);
        NotificationCenter.HitCardIndex(bounds, new Point(10, 400)).ShouldBe(-1);

        // 动画中两卡边界重叠时，后绘制（更靠下）的一封优先
        var overlap = new (double Top, double Height)[] { (0, 224), (200, 224) };
        NotificationCenter.HitCardIndex(overlap, new Point(10, 210)).ShouldBe(1);
    }

    [Fact]
    public void Envelope_head_time_and_overdue_emphasis_use_notification_data()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            try
            {
                var due = new DateTimeOffset(2026, 11, 28, 9, 5, 0, TimeSpan.Zero);
                var published = due + TimeSpan.FromHours(5);
                var overdue = new AppNotification(
                    Guid.NewGuid(), NotificationKind.Overdue, "待办逾期",
                    $"写周报{NotificationEnvelope.OverdueMessageTail}", due, false, Guid.NewGuid(), null,
                    new NotificationAction("完成待办", NotificationActionKind.CompleteTask))
                { PublishedAt = published };
                var card = new NotificationEnvelope();
                card.SetNotification(overdue, showCloseButton: false);
                card.SetExpanded(true);
                card.Measure(new Size(380, 224));
                card.Arrange(new Rect(0, 0, 380, 224));

                var time = Descendants<TextBlock>(card).Single(text => Equals(text.Tag, "notification-time"));
                time.Text.ShouldBe(published.ToString("MM-dd HH:mm"));
                time.Text.ShouldNotBe(due.ToString("MM-dd HH:mm"));

                var summary = Descendants<TextBlock>(card).Single(text => Equals(text.Tag, "notification-summary"));
                summary.Inlines.OfType<System.Windows.Documents.Underline>().ShouldBeEmpty();
                summary.FontSize.ShouldBe(NotificationEnvelope.TaskTitleExpandedFontSize);
                var titleRun = summary.Inlines.OfType<System.Windows.Documents.Run>().Single();
                titleRun.Text.ShouldBe("写周报");
                titleRun.Background.ShouldBe(NotificationEnvelope.TaskTitleHighlightBrush);

                var meta = Descendants<TextBlock>(card).Single(text => Equals(text.Tag, "notification-meta"));
                string.Concat(meta.Inlines.OfType<System.Windows.Documents.Underline>()
                    .SelectMany(underline => underline.Inlines.OfType<System.Windows.Documents.Run>())
                    .Select(run => run.Text))
                    .ShouldBe($"{due:MM-dd} 周{"日一二三四五六"[(int)due.DayOfWeek]} {due:HH:mm}");

                var secondary = Descendants<Button>(card).Single(button => Equals(button.Tag, "notification-secondary-action"));
                secondary.Margin.Left.ShouldBeGreaterThan(0);
                var close = Descendants<Button>(card).Single(button => Equals(button.Tag, "notification-close"));
                close.Margin.Left.ShouldBeGreaterThan(0);

                var plain = new NotificationEnvelope();
                plain.SetNotification(NewNotification(NotificationKind.SoftwareError), showCloseButton: false);
                plain.Measure(new Size(380, 224));
                plain.Arrange(new Rect(0, 0, 380, 224));
                var plainSummary = Descendants<TextBlock>(plain).Single(text => Equals(text.Tag, "notification-summary"));
                plainSummary.Inlines.OfType<System.Windows.Documents.Underline>().ShouldBeEmpty();
                plainSummary.Text.ShouldBe("");
                var plainSubtitle = Descendants<TextBlock>(plain).Single(text => Equals(text.Tag, "notification-subtitle"));
                plainSubtitle.Text.ShouldBe("这是一条通知正文");
                var plainTime = Descendants<TextBlock>(plain).Single(text => Equals(text.Tag, "notification-time"));
                plainTime.Text.ShouldBe(plain.Notification.OccurredAt.ToString("MM-dd HH:mm"));
            }
            finally { MainWindow.AnimationsEnabled = animations; }
        });
    }

    [Fact]
    public void Center_close_button_is_borderless_with_hover_and_press_feedback()
    {
        WpfTestRunner.Run(() =>
        {
            var center = new NotificationCenter();
            center.Measure(new Size(center.Width, center.Height));
            center.Arrange(new Rect(0, 0, center.Width, center.Height));
            center.UpdateLayout();
            var close = Descendants<Button>(center).Single(button => Equals(button.Tag, "notification-center-close"));
            close.BorderThickness.ShouldBe(new Thickness(0));

            var triggers = close.Template.Triggers.OfType<Trigger>().ToArray();
            var hover = triggers.Single(trigger => trigger.Property == UIElement.IsMouseOverProperty);
            hover.Setters.OfType<Setter>().Any(setter => setter.Property == Border.BackgroundProperty).ShouldBeTrue();
            hover.Setters.OfType<Setter>().Any(setter => setter.Property == Control.ForegroundProperty).ShouldBeTrue();
            triggers.ShouldContain(trigger => trigger.Property == ButtonBase.IsPressedProperty);
        });
    }

    [Fact]
    public void Notification_center_follows_single_outside_click_close_rule()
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
                WaitFor(350);

                var notificationButton = (Button)window.FindName("NotificationButton");
                notificationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var popup = GetField<Popup>(window, "_notificationCenterPopup");
                var center = (NotificationCenter)popup.Child!;
                popup.IsOpen.ShouldBeTrue();

                void Press(UIElement target) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.PreviewMouseDownEvent,
                });

                var stage = Descendants<Border>(center).Single(border => Equals(border.Tag, "notification-stage"));
                Press(stage);
                popup.IsOpen.ShouldBeTrue();
                var emptyHint = Descendants<TextBlock>(center).Single(text => Equals(text.Tag, "notification-empty"));
                Press(emptyHint);
                popup.IsOpen.ShouldBeTrue();

                Press((UIElement)window.FindName("DeskCanvas"));
                popup.IsOpen.ShouldBeFalse();

                notificationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                popup.IsOpen.ShouldBeTrue();
                host.Services.GetRequiredService<NotificationService>().Publish(
                    NotificationKind.Overdue, "待办逾期", $"写周报{NotificationEnvelope.OverdueMessageTail}",
                    action: new NotificationAction("完成待办", NotificationActionKind.CompleteTask));
                PumpDispatcher();
                ClickCard(Descendants<NotificationEnvelope>(center).Single());
                var letterWindow = GetField<NotificationLetterWindow>(window, "_notificationLetterWindow");
                WaitUntil(() => letterWindow.IsVisible);
                letterWindow.IsVisible.ShouldBeTrue();

                var letter = Descendants<Border>(letterWindow).Single(border => Equals(border.Tag, "notification-letter"));
                Press(letter);
                popup.IsOpen.ShouldBeTrue();
                letterWindow.IsVisible.ShouldBeTrue();

                // 信纸打开时点通知中心：只播放装回动画收起信纸，通知弹窗保持
                Press(stage);
                WaitUntil(() => !letterWindow.IsVisible);
                letterWindow.IsVisible.ShouldBeFalse();
                popup.IsOpen.ShouldBeTrue();

                Press((UIElement)window.FindName("DeskCanvas"));
                popup.IsOpen.ShouldBeFalse();
                letterWindow.IsVisible.ShouldBeFalse();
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
                services.AddSingleton<UpdateService>();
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
        PumpDispatcher();
    }

    [Fact]
    public void Error_notification_detail_roundtrips_through_storage()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "notifications.json");
            var service = new NotificationService(path);
            var detail = "System.InvalidOperationException: 序列不包含任何元素\n   at System.Linq.ThrowHelper.ThrowNoElements()\n   at easyTodo.App.MainWindow.RefreshAllSheets()";
            service.Publish(NotificationKind.SoftwareError, "系统错误", "界面操作遇到错误，详情已写入运行日志", detail: detail);
            var reloaded = new NotificationService(path);
            reloaded.Notifications.Single().Detail.ShouldBe(detail);
        }
        finally { DeleteDir(dir); }
    }

    [Fact]
    public void Error_summary_takes_first_line_of_exception_detail()
    {
        var notification = NewNotification(NotificationKind.SoftwareError) with
        {
            Detail = "System.InvalidOperationException: 序列不包含任何元素\r\n   at System.Linq.ThrowHelper.ThrowNoElements()\r\n",
        };
        NotificationEnvelope.BuildErrorSummary(notification)
            .ShouldBe("System.InvalidOperationException: 序列不包含任何元素");
        NotificationEnvelope.BuildErrorSummary(notification with { Detail = null }).ShouldBe("");
        NotificationEnvelope.BuildErrorSummary(notification with { Detail = "" }).ShouldBe("");
    }

    [Fact]
    public void Software_error_meta_no_longer_shows_error_code()
    {
        NotificationEnvelope.BuildMeta(NewNotification(NotificationKind.SoftwareError)).ShouldBe("");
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

    private static void WaitFor(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(milliseconds),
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

    private static void HoverAt(NotificationCenter center, Point point)
    {
        typeof(NotificationCenter)
            .GetMethod("ResolveHover", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(center, [point]);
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
