using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class TaskComposerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0,
        TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 27, 12, 0, 0)));

    private static void PumpBackground()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    [Fact]
    public void Long_title_moves_overflow_to_details_and_parses_schedule()
    {
        WpfTestRunner.Run(() =>
        {
            var composer = new TaskComposerOverlay { Clock = new FixedTimeProvider(Now) };
            var window = new Window { Content = composer, Width = 800, Height = 600, ShowActivated = false };
            window.Show();
            try
            {
                composer.Open();
                composer.UpdateLayout();
                var title = (TextBox)composer.FindName("TitleInput");
                var details = (TextBox)composer.FindName("DetailsInput");
                var time = (TextBlock)composer.FindName("TimeValueText");
                var reminder = (ComboBox)composer.FindName("ReminderInput");

                title.Text = "明天下午3点开会 提前15分钟 这是一段很长的任务细节";
                PumpBackground();
                composer.UpdateLayout();

                title.Text.Length.ShouldBe(TaskComposerOverlay.MaxTitleLength);
                details.Visibility.ShouldBe(Visibility.Visible);
                details.Text.ShouldContain("很长的任务细节");
                time.Text.ShouldNotBe("未定时");
                reminder.SelectedItem.ShouldBe("提前15分钟");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Add_button_emits_title_details_and_schedule()
    {
        WpfTestRunner.Run(() =>
        {
            var composer = new TaskComposerOverlay { Clock = new FixedTimeProvider(Now) };
            var window = new Window { Content = composer, Width = 800, Height = 600, ShowActivated = false };
            window.Show();
            try
            {
                composer.Open();
                var title = (TextBox)composer.FindName("TitleInput");
                var details = (TextBox)composer.FindName("DetailsInput");
                var add = (Button)composer.FindName("AddButton");
                NewTaskDraft? emitted = null;
                composer.AddRequested += draft => emitted = draft;

                title.Text = "明天下午3点准备分享会";
                details.Text = "先写大纲，再整理参考资料";
                details.Visibility = Visibility.Visible;
                ((ComboBox)composer.FindName("ReminderInput")).SelectedItem = "提前30分钟";
                ((ComboBox)composer.FindName("RecurrenceInput")).SelectedItem = "每天";
                add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                emitted.ShouldNotBeNull();
                emitted.Title.ShouldBe("明天下午3点准备分享会");
                emitted.Details.ShouldBe("先写大纲，再整理参考资料");
                emitted.DueAt.ShouldNotBeNull();
                emitted.Reminder.ShouldNotBeNull();
                emitted.Reminder!.Mode.ShouldBe(ReminderMode.Custom);
                emitted.Reminder.CustomOffset.ShouldBe(TimeSpan.FromMinutes(30));
                emitted.Recurrence.ShouldBe(RecurrenceRule.Daily);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Time_field_only_opens_picker_and_starts_undated()
    {
        WpfTestRunner.Run(() =>
        {
            var composer = new TaskComposerOverlay { Clock = new FixedTimeProvider(Now) };
            var window = new Window { Content = composer, Width = 1200, Height = 800, ShowActivated = false };
            window.Show();
            window.Activate();
            try
            {
                composer.Open();
                var title = (TextBox)composer.FindName("TitleInput");
                var time = (TextBlock)composer.FindName("TimeValueText");
                var add = (Button)composer.FindName("AddButton");
                var timeField = (Button)composer.FindName("TimeFieldButton");
                var popup = (Popup)composer.FindName("TimePickerPopup");
                var card = (Border)composer.FindName("ComposerCard");
                var cardHeight = card.ActualHeight;
                var picker = (PaperDateTimePicker)composer.FindName("ManualTimePicker");
                var calendar = (PaperCalendar)picker.FindName("CalendarPart");
                var hourDial = (PaperDial)picker.FindName("HourDial");
                var minuteDial = (PaperDial)picker.FindName("MinuteDial");
                NewTaskDraft? emitted = null;
                composer.AddRequested += draft => emitted = draft;

                composer.FindName("TimeInput").ShouldBeNull();
                composer.FindName("ManualHours").ShouldBeNull();
                title.Text = "准备分享会";
                composer.UpdateLayout();
                time.Text.ShouldBe("未定时");

                timeField.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                popup.Placement.ShouldBe(PlacementMode.Bottom);
                popup.VerticalOffset.ShouldBe(6);
                card.ActualHeight.ShouldBe(cardHeight);
                ((Border)picker.FindName("TimePanel")).Visibility.ShouldBe(Visibility.Visible);

                DayButton(calendar, new DateTime(2026, 11, 28)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                hourDial.SetValue(14, animate: false);
                minuteDial.SetValue(30, animate: false);
                time.Text.ShouldBe("2026-11-28 14:30");
                popup.IsOpen.ShouldBeTrue();

                var outsideClick = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                };
                var outsideHandled = false;
                ((Grid)composer.FindName("OverlayRoot")).PreviewMouseDown += (_, _) => outsideHandled = true;
                title.RaiseEvent(outsideClick);
                outsideClick.Source.ShouldBeSameAs(title);
                outsideHandled.ShouldBeTrue();
                popup.IsOpen.ShouldBeFalse();
                composer.IsOpen.ShouldBeTrue();

                add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                emitted.ShouldNotBeNull();
                emitted.DueAt.ShouldBe(new DateTimeOffset(2026, 11, 28, 14, 30, 0, Now.Offset));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Multiline_paste_keeps_first_line_as_title_and_moves_rest_to_details()
    {
        WpfTestRunner.Run(() =>
        {
            var composer = new TaskComposerOverlay { Clock = new FixedTimeProvider(Now) };
            var window = new Window { Content = composer, Width = 800, Height = 600, ShowActivated = false };
            window.Show();
            try
            {
                composer.Open();
                var title = (TextBox)composer.FindName("TitleInput");
                var details = (TextBox)composer.FindName("DetailsInput");
                var args = new DataObjectPastingEventArgs(new DataObject("第一行标题\n第二行细节\n第三行细节"), false, DataFormats.UnicodeText);
                typeof(TaskComposerOverlay).GetMethod("OnTitlePasting", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(composer, [title, args]);
                composer.UpdateLayout();

                title.Text.ShouldBe("第一行标题");
                details.Visibility.ShouldBe(Visibility.Visible);
                details.Text.ShouldContain("第二行细节\n第三行细节");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Buttons_are_adjacent_and_ai_busy_state_is_visible()
    {
        WpfTestRunner.Run(() =>
        {
            var composer = new TaskComposerOverlay { Clock = new FixedTimeProvider(Now) };
            var window = new Window { Content = composer, Width = 800, Height = 600, ShowActivated = false };
            window.Show();
            try
            {
                composer.Open();
                composer.UpdateLayout();
                var add = (Button)composer.FindName("AddButton");
                var ai = (Button)composer.FindName("AiButton");
                var spinner = (ProgressBar)composer.FindName("AiSpinner");
                var aiText = (TextBlock)composer.FindName("AiButtonText");
                var addRight = add.TranslatePoint(new Point(add.ActualWidth, 0), composer).X;
                var aiLeft = ai.TranslatePoint(new Point(0, 0), composer).X;

                (aiLeft - addRight).ShouldBe(8);

                composer.SetAiBusy(true);
                spinner.Visibility.ShouldBe(Visibility.Visible);
                aiText.Text.ShouldBe("解析中");
                add.IsEnabled.ShouldBeFalse();
                ai.IsEnabled.ShouldBeFalse();

                composer.SetAiBusy(false);
                spinner.Visibility.ShouldBe(Visibility.Collapsed);
                aiText.Text.ShouldBe("AI 拆解");
                add.IsEnabled.ShouldBeTrue();
                ai.IsEnabled.ShouldBeTrue();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Picker_clear_action_restores_undated_state()
    {
        WpfTestRunner.Run(() =>
        {
            var composer = new TaskComposerOverlay { Clock = new FixedTimeProvider(Now) };
            var window = new Window { Content = composer, Width = 1200, Height = 800, ShowActivated = false };
            window.Show();
            try
            {
                composer.Open();
                ((TextBox)composer.FindName("TitleInput")).Text = "准备分享会";
                ((Button)composer.FindName("TimeFieldButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var picker = (PaperDateTimePicker)composer.FindName("ManualTimePicker");
                var calendar = (PaperCalendar)picker.FindName("CalendarPart");
                DayButton(calendar, new DateTime(2026, 11, 28)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((Button)picker.FindName("ClearTimeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                ((Popup)composer.FindName("TimePickerPopup")).IsOpen.ShouldBeFalse();
                ((TextBlock)composer.FindName("TimeValueText")).Text.ShouldBe("未定时");
                NewTaskDraft? emitted = null;
                composer.AddRequested += draft => emitted = draft;
                ((Button)composer.FindName("AddButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                emitted.ShouldNotBeNull();
                emitted.DueAt.ShouldBeNull();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Closing_composer_clears_parse_highlight_tokens()
    {
        WpfTestRunner.Run(() =>
        {
            var composer = new TaskComposerOverlay { Clock = new FixedTimeProvider(Now) };
            var window = new Window { Content = composer, Width = 800, Height = 600, ShowActivated = false };
            window.Show();
            try
            {
                composer.Open();
                var title = (HighlightTextBox)composer.FindName("TitleInput");
                title.Text = "明天下午3点开会 提前15分钟";
                composer.UpdateLayout();
                title.Tokens.ShouldNotBeEmpty();

                composer.Close();
                title.Tokens.ShouldBeEmpty();

                composer.Open();
                composer.UpdateLayout();
                title.Tokens.ShouldBeEmpty();
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Button DayButton(PaperCalendar calendar, DateTime date)
    {
        var grid = (Grid)calendar.FindName("DayGrid");
        return grid.Children.OfType<Grid>()
            .Select(cell => (Button)cell.Children[0])
            .Single(button => Equals(button.DataContext, date));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.UtcDateTime;
    }
}
