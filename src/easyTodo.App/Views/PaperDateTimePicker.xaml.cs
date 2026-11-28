using System.Windows;
using System.Windows.Controls;

namespace easyTodo.App.Views;

public partial class PaperDateTimePicker : UserControl
{
    private bool _syncing;

    public PaperDateTimePicker()
    {
        InitializeComponent();
        HourDial.Initialize(24, 1, "小时");
        MinuteDial.Initialize(60, 5, "分钟");
        HourDial.ValueChanged += OnDialValueChanged;
        MinuteDial.ValueChanged += OnDialValueChanged;
        CalendarPart.DateSelected += OnDateSelected;
    }

    public TimeProvider Clock { get; set; } = TimeProvider.System;
    public DateTime? SelectedDate => CalendarPart.SelectedDate;
    public int Hour { get; private set; }
    public int Minute { get; private set; }
    public DateTime? SelectedLocalDateTime => SelectedDate?.AddHours(Hour).AddMinutes(Minute);

    public event EventHandler? SelectionChanged;
    public event EventHandler? ClearRequested;

    public double AvailableWidth
    {
        set => PickerViewport.MaxWidth = value > 0 ? value : double.PositiveInfinity;
    }

    public void Configure(DateTime? selectedDate, int hour, int minute)
    {
        _syncing = true;
        try
        {
            CalendarPart.Clock = Clock;
            CalendarPart.DisplayDate = selectedDate ?? Clock.GetLocalNow().LocalDateTime.Date;
            CalendarPart.SelectedDate = selectedDate;
            Hour = (hour % 24 + 24) % 24;
            Minute = (minute % 60 + 60) % 60;
            HourDial.SetValue(Hour, animate: false);
            MinuteDial.SetValue(Minute, animate: false);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnDateSelected(object? sender, EventArgs e) => SelectionChanged?.Invoke(this, EventArgs.Empty);

    private void OnDialValueChanged(object? sender, EventArgs e)
    {
        if (_syncing) return;
        Hour = HourDial.Value;
        Minute = MinuteDial.Value;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnShortcutClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        if (button.Name == nameof(ClearTimeButton))
        {
            ClearRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        var offset = button.Name switch
        {
            nameof(ThirtyMinutesButton) => TimeSpan.FromMinutes(30),
            nameof(OneHourButton) => TimeSpan.FromHours(1),
            nameof(TwoHoursButton) => TimeSpan.FromHours(2),
            nameof(OneDayButton) => TimeSpan.FromDays(1),
            _ => (TimeSpan?)null,
        };
        if (offset is not { } value) return;
        var target = Clock.GetLocalNow().LocalDateTime.Add(value);
        _syncing = true;
        try
        {
            CalendarPart.DisplayDate = target.Date;
            CalendarPart.SelectedDate = target.Date;
            Hour = target.Hour;
            Minute = target.Minute;
            HourDial.SetValue(Hour, animate: false);
            MinuteDial.SetValue(Minute, animate: false);
        }
        finally
        {
            _syncing = false;
        }
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
