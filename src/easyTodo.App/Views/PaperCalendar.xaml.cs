using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using easyTodo.App.Infrastructure;

namespace easyTodo.App.Views;

public partial class PaperCalendar : UserControl
{
    public static readonly DependencyProperty DisplayDateProperty = DependencyProperty.Register(
        nameof(DisplayDate), typeof(DateTime?), typeof(PaperCalendar),
        new FrameworkPropertyMetadata(null, OnDisplayDateChanged));

    public static readonly DependencyProperty SelectedDateProperty = DependencyProperty.Register(
        nameof(SelectedDate), typeof(DateTime?), typeof(PaperCalendar),
        new FrameworkPropertyMetadata(null, OnSelectedDateChanged));

    private readonly Button[] _dayButtons = new Button[42];
    private readonly Ellipse[] _todayDots = new Ellipse[42];

    public PaperCalendar()
    {
        InitializeComponent();
        PreviousMonth.RenderTransform = new ScaleTransform();
        NextMonth.RenderTransform = new ScaleTransform();
        for (var column = 0; column < 7; column++)
            DayGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var row = 0; row < 6; row++)
        {
            DayGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var column = 0; column < 7; column++)
            {
                var index = row * 7 + column;
                var button = new Button
                {
                    Style = (Style)FindResource("CalendarDayButton"),
                    RenderTransform = new ScaleTransform(),
                    Background = new SolidColorBrush(Colors.Transparent),
                };
                button.Click += OnDayClick;
                button.MouseEnter += OnDayMouseEnter;
                button.MouseLeave += OnDayMouseLeave;
                var todayDot = new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Fill = (Brush)FindResource("PickerRed"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, 1),
                    IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed,
                };
                var cell = new Grid
                {
                    Height = 46,
                    Margin = new Thickness(0, 0, 0, row < 5 ? 4 : 0),
                };
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                cell.Children.Add(button);
                cell.Children.Add(todayDot);
                DayGrid.Children.Add(cell);
                _dayButtons[index] = button;
                _todayDots[index] = todayDot;
            }
        }
        Loaded += (_, _) =>
        {
            if (DisplayDate is null && SelectedDate is null)
                DisplayDate = Clock.GetLocalNow().LocalDateTime.Date;
            else BuildDays();
        };
    }

    public DateTime? DisplayDate
    {
        get => (DateTime?)GetValue(DisplayDateProperty);
        set => SetValue(DisplayDateProperty, value);
    }

    public DateTime? SelectedDate
    {
        get => (DateTime?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }

    public TimeProvider Clock { get; set; } = TimeProvider.System;

    public event EventHandler? SelectedDateChanged;
    public event EventHandler? DateSelected;

    private static void OnDisplayDateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((PaperCalendar)sender).BuildDays();

    private static void OnSelectedDateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var calendar = (PaperCalendar)sender;
        calendar.BuildDays();
        if (!Equals(e.OldValue, e.NewValue))
            calendar.SelectedDateChanged?.Invoke(calendar, EventArgs.Empty);
    }

    private void OnPreviousMonthClick(object sender, RoutedEventArgs e) => MoveMonth(-1);

    private void OnNextMonthClick(object sender, RoutedEventArgs e) => MoveMonth(1);

    private void MoveMonth(int offset)
    {
        if (VisibleMonth is { } month)
            DisplayDate = month.AddMonths(offset);
    }

    private DateTime? VisibleMonth => (DisplayDate ?? SelectedDate)?.Date;

    private void BuildDays()
    {
        if (VisibleMonth is not { } month) return;
        var displayMonth = new DateTime(month.Year, month.Month, 1);
        MonthText.Text = displayMonth.ToString("yyyy 年 M 月", CultureInfo.CurrentCulture);
        var first = displayMonth.AddDays(-((int)displayMonth.DayOfWeek + 6) % 7);
        var today = Clock.GetLocalNow().LocalDateTime.Date;
        for (var i = 0; i < _dayButtons.Length; i++)
        {
            var date = first.AddDays(i);
            var button = _dayButtons[i];
            var selected = SelectedDate?.Date == date;
            var weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            button.Tag = selected ? weekend ? "selected-weekend" : "selected"
                : date.Month != month.Month ? "muted"
                : weekend ? "weekend"
                : null;
            button.Content = date.Day.ToString(CultureInfo.CurrentCulture);
            button.DataContext = date;
            button.ToolTip = date.ToString("yyyy-M-d", CultureInfo.CurrentCulture);
            _todayDots[i].Visibility = date == today ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnDayClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DateTime date } || VisibleMonth is not { } month) return;
        if (date.Year != month.Year || date.Month != month.Month)
            DisplayDate = new DateTime(date.Year, date.Month, 1);
        SelectedDate = date;
        DateSelected?.Invoke(this, EventArgs.Empty);
        PlaySelectionBounce((Button)sender);
        e.Handled = true;
    }

    private static void PlaySelectionBounce(Button button)
    {
        var scale = (ScaleTransform)button.RenderTransform;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            scale.ScaleX = scale.ScaleY = 1;
            return;
        }
        var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(450));
        DoubleAnimationUsingKeyFrames Animation(double value) => new()
        {
            Duration = duration,
            FillBehavior = FillBehavior.HoldEnd,
            KeyFrames =
            {
                new LinearDoubleKeyFrame(value, KeyTime.FromTimeSpan(duration * .55)),
                new LinearDoubleKeyFrame(.94, KeyTime.FromTimeSpan(duration * .75)),
                new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(duration)),
            },
        };
        scale.ScaleX = scale.ScaleY = .55;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Animation(1.18));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Animation(1.18));
    }

    private static void OnDayMouseEnter(object sender, MouseEventArgs e) =>
        AnimateDayBackground((Button)sender, Color.FromRgb(0xF3, 0xEA, 0xD6));

    private static void OnDayMouseLeave(object sender, MouseEventArgs e) =>
        AnimateDayBackground((Button)sender, Colors.Transparent);

    private static void AnimateDayBackground(Button button, Color color)
    {
        var brush = (SolidColorBrush)button.Background;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            brush.Color = color;
            return;
        }
        brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(color, PaperMotion.Scale(TimeSpan.FromMilliseconds(150))));
    }

    private void OnNavMouseEnter(object sender, MouseEventArgs e) => AnimateNav((Button)sender, 1.2, .75);

    private void OnNavMouseLeave(object sender, MouseEventArgs e) => AnimateNav((Button)sender, 1, 1);

    private static void AnimateNav(Button button, double scale, double opacity)
    {
        var transform = (ScaleTransform)button.RenderTransform;
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        button.BeginAnimation(OpacityProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            transform.ScaleX = transform.ScaleY = scale;
            button.Opacity = opacity;
            return;
        }
        var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(150));
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, duration));
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, duration));
        button.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, duration));
    }
}
