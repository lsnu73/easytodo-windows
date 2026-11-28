using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class PaperCalendarTests
{
    [Fact]
    public void Calendar_renders_six_weeks_navigates_and_selects_dates()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = Infrastructure.AnimationSpeed.Full;
            var calendar = new PaperCalendar
            {
                Clock = new FixedTimeProvider(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero)),
            };
            var window = new Window { Content = calendar, Width = 500, Height = 500, ShowActivated = false };
            window.Show();
            try
            {
                calendar.DisplayDate = new DateTime(2026, 11, 1);
                calendar.SelectedDate = new DateTime(2026, 11, 28);
                window.UpdateLayout();
                var grid = (Grid)calendar.FindName("DayGrid");
                var days = DayButtons(calendar);
                var changes = 0;
                var picks = 0;
                calendar.SelectedDateChanged += (_, _) => changes++;
                calendar.DateSelected += (_, _) => picks++;

                grid.RowDefinitions.Count.ShouldBe(6);
                grid.ColumnDefinitions.Count.ShouldBe(7);
                days.Length.ShouldBe(42);
                days[0].DataContext.ShouldBe(new DateTime(2026, 10, 26));
                days[0].Tag.ShouldBe("muted");
                DayButton(calendar, new DateTime(2026, 11, 28)).Tag.ShouldBe("selected-weekend");
                TodayDot(calendar, new DateTime(2026, 11, 28)).Visibility.ShouldBe(Visibility.Visible);
                ((TrackingTextBlock)calendar.FindName("MonthText")).Text.ShouldBe("2026 年 11 月");

                ((Button)calendar.FindName("NextMonth")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((TrackingTextBlock)calendar.FindName("MonthText")).Text.ShouldBe("2026 年 12 月");
                var firstDecember = DayButton(calendar, new DateTime(2026, 12, 1));
                firstDecember.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                calendar.SelectedDate.ShouldBe(new DateTime(2026, 12, 1));
                ((ScaleTransform)firstDecember.RenderTransform).HasAnimatedProperties.ShouldBeTrue();
                changes.ShouldBe(1);
                picks.ShouldBe(1);

                ((Button)calendar.FindName("PreviousMonth")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((TrackingTextBlock)calendar.FindName("MonthText")).Text.ShouldBe("2026 年 11 月");
            }
            finally
            {
                window.Close();
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Picker_shows_both_panels_scaled_and_supports_shortcuts()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = Infrastructure.AnimationSpeed.Off;
            var picker = new PaperDateTimePicker
            {
                Clock = new FixedTimeProvider(new DateTimeOffset(2026, 11, 28, 15, 36, 0, TimeSpan.Zero)),
            };
            var surface = new Grid { Background = new SolidColorBrush(Color.FromRgb(0xE9, 0xE2, 0xD4)) };
            surface.Children.Add(picker);
            var window = new Window { Content = surface, Width = 1200, Height = 800, ShowActivated = false };
            window.Show();
            try
            {
                picker.Configure(new DateTime(2026, 11, 13), 2, 3);
                window.UpdateLayout();
                var calendar = (PaperCalendar)picker.FindName("CalendarPart");
                var calendarPanel = (Border)picker.FindName("CalendarPanel");
                var timePanel = (Border)picker.FindName("TimePanel");
                var card = (Border)picker.FindName("PickerCard");
                var hourDial = (PaperDial)picker.FindName("HourDial");
                var minuteDial = (PaperDial)picker.FindName("MinuteDial");
                var selections = 0;
                picker.SelectionChanged += (_, _) => selections++;

                timePanel.Visibility.ShouldBe(Visibility.Visible);
                card.Width.ShouldBe(931);
                card.CornerRadius.ShouldBe(new CornerRadius(10));
                calendarPanel.CornerRadius.ShouldBe(new CornerRadius(10, 0, 0, 10));
                timePanel.CornerRadius.ShouldBe(new CornerRadius(0, 10, 10, 0));
                calendar.Background.ShouldBeOfType<SolidColorBrush>().Color.ShouldBe(Colors.Transparent);
                var cardScale = (ScaleTransform)card.LayoutTransform;
                cardScale.ScaleX.ShouldBe(.75);
                cardScale.ScaleY.ShouldBe(.75);
                picker.ActualWidth.ShouldBe(card.ActualWidth * .75, .5);
                picker.ActualHeight.ShouldBe(card.ActualHeight * .75, .5);
                picker.Hour.ShouldBe(2);
                picker.Minute.ShouldBe(3);

                var hoverDay = DayButton(calendar, new DateTime(2026, 11, 12));
                hoverDay.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
                ((SolidColorBrush)hoverDay.Background).Color.ShouldBe(Color.FromRgb(0xF3, 0xEA, 0xD6));
                hoverDay.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
                ((SolidColorBrush)hoverDay.Background).Color.ShouldBe(Colors.Transparent);

                DayButton(calendar, new DateTime(2026, 11, 14)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                card.Width.ShouldBe(931);
                picker.SelectedDate.ShouldBe(new DateTime(2026, 11, 14));
                picker.Hour.ShouldBe(2);
                picker.Minute.ShouldBe(3);
                selections.ShouldBe(1);
                timePanel.ActualHeight.ShouldBe(calendar.ActualHeight);
                Canvas.GetLeft(hourDial).ShouldBe(28);
                Canvas.GetTop(hourDial).ShouldBe(14);
                Canvas.GetLeft(minuteDial).ShouldBe(258);
                (Canvas.GetLeft(hourDial) + hourDial.Width).ShouldBe(Canvas.GetLeft(minuteDial));
                Canvas.GetBottom(minuteDial).ShouldBe(10);

                hourDial.SetValue(22, animate: false);
                minuteDial.SetValue(5, animate: false);
                picker.SelectedLocalDateTime.ShouldBe(new DateTime(2026, 11, 14, 22, 5, 0));
                DayButton(calendar, new DateTime(2026, 11, 15)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                picker.Hour.ShouldBe(22);
                picker.Minute.ShouldBe(5);

                hourDial.Focus();
                RaiseKey(hourDial, Key.Up);
                hourDial.Value.ShouldBe(23);
                RaiseKey(hourDial, Key.Right);
                hourDial.Value.ShouldBe(0);
                RaiseKey(hourDial, Key.Down);
                hourDial.Value.ShouldBe(23);
                minuteDial.SetValue(59, animate: false);
                RaiseKey(minuteDial, Key.Up);
                minuteDial.Value.ShouldBe(0);
                ((TextBlock)minuteDial.FindName("ValueText")).Text.ShouldBe("0");

                var hourCanvas = (Canvas)hourDial.FindName("DialCanvas");
                var minuteCanvas = (Canvas)minuteDial.FindName("DialCanvas");
                hourCanvas.Children.OfType<Line>().Count().ShouldBe(24);
                hourCanvas.Children.OfType<TextBlock>().Count().ShouldBe(24);
                minuteCanvas.Children.OfType<Line>().Count().ShouldBe(60);
                minuteCanvas.Children.OfType<TextBlock>().Count().ShouldBe(12);
                ((TrackingTextBlock)hourDial.FindName("TagText")).Text.ShouldBe("小时");
                ((TrackingTextBlock)minuteDial.FindName("TagText")).Text.ShouldBe("分钟");
                Canvas.GetTop((UIElement)((TrackingTextBlock)hourDial.FindName("TagText")).Parent!).ShouldBe(110);
                Canvas.GetTop((TextBlock)hourDial.FindName("ValueText")).ShouldBe(110);
                Canvas.GetTop((UIElement)((TrackingTextBlock)minuteDial.FindName("TagText")).Parent!).ShouldBe(110);
                Canvas.GetTop((TextBlock)minuteDial.FindName("ValueText")).ShouldBe(110);
                var clearButton = (Button)picker.FindName("ClearTimeButton");
                clearButton.Content.ShouldBe("删除时间");
                clearButton.Style.ShouldNotBeNull();
                clearButton.ActualWidth.ShouldBe(120);
                clearButton.Height.ShouldBe(30);
                clearButton.Padding.ShouldBe(new Thickness(12, 2, 12, 2));
                clearButton.HorizontalAlignment.ShouldBe(HorizontalAlignment.Center);
                clearButton.HorizontalContentAlignment.ShouldBe(HorizontalAlignment.Center);
                clearButton.VerticalContentAlignment.ShouldBe(VerticalAlignment.Center);
                var shortcutPanel = (StackPanel)picker.FindName("ShortcutPanel");
                Canvas.GetLeft(shortcutPanel).ShouldBe(258);
                Canvas.GetTop(shortcutPanel).ShouldBe(14);
                shortcutPanel.Children.OfType<Button>().Select(button => button.Content).ShouldBe([
                    "删除时间", "半个小时后", "一个小时后",
                ]);
                Math.Abs(shortcutPanel.ActualWidth - 230).ShouldBeLessThan(0.5);
                shortcutPanel.ActualHeight.ShouldBeLessThanOrEqualTo(105);
                var hourBelowPanel = (StackPanel)picker.FindName("HourBelowShortcutPanel");
                Canvas.GetLeft(hourBelowPanel).ShouldBe(28);
                Canvas.GetTop(hourBelowPanel).ShouldBe(254);
                hourBelowPanel.Children.OfType<Button>().Select(button => button.Content).ShouldBe([
                    "两个小时后", "一天之后",
                ]);
                Math.Abs(hourBelowPanel.ActualWidth - 230).ShouldBeLessThan(0.5);
                (Canvas.GetLeft(hourBelowPanel) + hourBelowPanel.ActualWidth).ShouldBeLessThanOrEqualTo(Canvas.GetLeft(minuteDial));
                Canvas.GetTop(hourBelowPanel).ShouldBeGreaterThan(Canvas.GetTop(hourDial) + hourDial.Height);

                var shortcutButtons = new[]
                {
                    clearButton,
                    (Button)picker.FindName("ThirtyMinutesButton"),
                    (Button)picker.FindName("OneHourButton"),
                    (Button)picker.FindName("TwoHoursButton"),
                    (Button)picker.FindName("OneDayButton"),
                };
                shortcutButtons.Select(button => button.ActualWidth).Distinct().Count().ShouldBe(1);
                foreach (var button in shortcutButtons)
                {
                    button.HorizontalAlignment.ShouldBe(HorizontalAlignment.Center);
                    button.HorizontalContentAlignment.ShouldBe(HorizontalAlignment.Center);
                    button.VerticalContentAlignment.ShouldBe(VerticalAlignment.Center);
                }

                ((Button)picker.FindName("ThirtyMinutesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                picker.SelectedLocalDateTime.ShouldBe(new DateTime(2026, 11, 28, 16, 6, 0));
                ((Button)picker.FindName("OneHourButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                picker.SelectedLocalDateTime.ShouldBe(new DateTime(2026, 11, 28, 16, 36, 0));
                ((Button)picker.FindName("TwoHoursButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                picker.SelectedLocalDateTime.ShouldBe(new DateTime(2026, 11, 28, 17, 36, 0));
                ((Button)picker.FindName("OneDayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                picker.SelectedLocalDateTime.ShouldBe(new DateTime(2026, 11, 29, 15, 36, 0));
                calendar.DisplayDate.ShouldBe(new DateTime(2026, 11, 29));
                var clearRequested = false;
                picker.ClearRequested += (_, _) => clearRequested = true;
                clearButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                clearRequested.ShouldBeTrue();

                var snap = typeof(PaperDial).GetMethod("SnapValue", BindingFlags.Static | BindingFlags.NonPublic)!;
                snap.Invoke(null, [new Point(110, 13), 24]).ShouldBe(0);
                snap.Invoke(null, [new Point(207, 110), 24]).ShouldBe(6);
                snap.Invoke(null, [new Point(110, 207), 60]).ShouldBe(30);
                snap.Invoke(null, [new Point(13, 110), 60]).ShouldBe(45);

                var mouseDown = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                };
                hourCanvas.RaiseEvent(mouseDown);
                mouseDown.Handled.ShouldBeTrue();
                hourDial.IsMouseCaptured.ShouldBeTrue();
                hourDial.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseUpEvent,
                });
                hourDial.IsMouseCaptured.ShouldBeFalse();

                if (Environment.GetEnvironmentVariable("EASYTODO_PICKER_PREVIEW") == "1")
                {
                    picker.Configure(new DateTime(2026, 11, 13), 15, 36);
                    DayButton(calendar, new DateTime(2026, 11, 13)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                    var render = new RenderTargetBitmap(1200, 800, 96, 96, PixelFormats.Pbgra32);
                    render.Render(surface);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(render));
                    using var stream = File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "easyTodo-date-time-picker-preview.png"));
                    encoder.Save(stream);
                }
            }
            finally
            {
                window.Close();
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Detail_and_composer_use_the_same_date_time_picker()
    {
        WpfTestRunner.Run(() =>
        {
            var detail = new DetailSheet();
            var composer = new TaskComposerOverlay();

            detail.FindName("TimePicker").ShouldBeOfType<PaperDateTimePicker>();
            composer.FindName("ManualTimePicker").ShouldBeOfType<PaperDateTimePicker>();
            detail.FindName("PopHours").ShouldBeNull();
            composer.FindName("ManualHours").ShouldBeNull();
        });
    }

    [Fact]
    public void Detail_picker_updates_fields_and_keeps_popup_open_inside()
    {
        WpfTestRunner.Run(() =>
        {
            var store = new MemoryStore([]);
            var service = new TodoService(store, deviceId: "picker-test");
            var task = service.AddAsync("测试任务", null).GetAwaiter().GetResult();
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 11, 28, 15, 36, 0, TimeSpan.Zero));
            var vm = new DetailViewModel(service, task.Id, DetailViewModel.DetailMode.TaskFields, clock: clock);
            var sheet = new DetailSheet { DataContext = vm, Clock = clock };
            var window = new Window { Content = sheet, Width = 1200, Height = 800, ShowActivated = false };
            window.Show();
            try
            {
                ((UIElement)sheet.FindName("TimeField")).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonUpEvent,
                });
                var popup = (Popup)sheet.FindName("TimePop");
                var picker = (PaperDateTimePicker)sheet.FindName("TimePicker");
                var calendar = (PaperCalendar)picker.FindName("CalendarPart");
                var hourDial = (PaperDial)picker.FindName("HourDial");
                var minuteDial = (PaperDial)picker.FindName("MinuteDial");
                popup.IsOpen.ShouldBeTrue();

                DayButton(calendar, new DateTime(2026, 11, 28)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                hourDial.SetValue(9, animate: false);
                minuteDial.SetValue(45, animate: false);
                vm.DatePart.ShouldBe(new DateTime(2026, 11, 28));
                vm.TimePart.ShouldBe(new TimeSpan(9, 45, 0));

                hourDial.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                });
                popup.IsOpen.ShouldBeTrue();
                ((Button)picker.FindName("ClearTimeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                vm.DatePart.ShouldBeNull();
                popup.IsOpen.ShouldBeFalse();
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Button[] DayButtons(PaperCalendar calendar)
    {
        var grid = (Grid)calendar.FindName("DayGrid");
        return grid.Children.OfType<Grid>().Select(cell => (Button)cell.Children[0]).ToArray();
    }

    private static Button DayButton(PaperCalendar calendar, DateTime date) =>
        DayButtons(calendar).Single(button => Equals(button.DataContext, date));

    private static Ellipse TodayDot(PaperCalendar calendar, DateTime date)
    {
        var grid = (Grid)calendar.FindName("DayGrid");
        return grid.Children.OfType<Grid>()
            .Single(cell => Equals(((Button)cell.Children[0]).DataContext, date))
            .Children.OfType<Ellipse>().Single();
    }

    private static void RaiseKey(UIElement target, Key key) => target.RaiseEvent(new KeyEventArgs(
        Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });

    private sealed class MemoryStore(IReadOnlyList<TodoTask> tasks) : ITodoStore
    {
        public event EventHandler<TaskSaveFailure>? SaveFailed { add { } remove { } }
        public IReadOnlyList<TodoTask> LoadAll() => tasks;
        public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default) => Task.FromResult(tasks);
        public Task SaveAsync(IReadOnlyList<TodoTask> value, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            var local = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0,
                TimeZoneInfo.Local.GetUtcOffset(now));
            return local.ToUniversalTime().UtcDateTime;
        }
    }
}
