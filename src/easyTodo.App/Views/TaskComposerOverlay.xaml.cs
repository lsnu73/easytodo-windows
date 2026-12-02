using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using easyTodo.App.ViewModels;
using easyTodo.Core.Models;
using easyTodo.Core.TimeParsing;

namespace easyTodo.App.Views;

public partial class TaskComposerOverlay : UserControl
{
    public const int MaxTitleLength = 20;

    private static readonly (string Label, ReminderRule? Rule)[] ReminderOptions =
    [
        ("不提醒", null),
        ("准时", new ReminderRule(ReminderMode.OnTime)),
        ("提前5分钟", new ReminderRule(ReminderMode.Before5Minutes)),
        ("提前15分钟", new ReminderRule(ReminderMode.Custom, TimeSpan.FromMinutes(15))),
        ("提前30分钟", new ReminderRule(ReminderMode.Custom, TimeSpan.FromMinutes(30))),
        ("提前1小时", new ReminderRule(ReminderMode.Before1Hour)),
        ("提前1天", new ReminderRule(ReminderMode.Custom, TimeSpan.FromDays(1))),
    ];

    private static readonly (string Label, RecurrenceRule Rule)[] RecurrenceOptions =
    [
        ("不重复", RecurrenceRule.None),
        ("每天", RecurrenceRule.Daily),
        ("每周", RecurrenceRule.Weekly),
        ("每月", RecurrenceRule.Monthly),
        ("每年", RecurrenceRule.Yearly),
        ("只工作日", RecurrenceRule.WorkdaysOnly),
        ("只节假日", RecurrenceRule.HolidaysOnly),
    ];

    private readonly Dictionary<string, ReminderRule?> _reminderByLabel = [];
    private readonly Dictionary<string, RecurrenceRule> _recurrenceByLabel = [];
    private DateTimeOffset? _dueAt;
    private DateTime? _pendingDate;
    private bool _dateOnlyPending;
    private ReminderRule? _reminder;
    private RecurrenceRule _recurrence;
    private bool _timeEdited;
    private bool _reminderEdited;
    private bool _recurrenceEdited;
    private bool _syncing;

    public event Action<NewTaskDraft>? AddRequested;
    public event Action<NewTaskDraft>? AiRequested;
    public event EventHandler? Closed;

    public bool IsOpen => Visibility == Visibility.Visible;
    public TextBox TitleBox => TitleInput;
    public FrameworkElement AnimationOrigin => ComposerCard;
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    public TaskComposerOverlay()
    {
        InitializeComponent();
        ReminderInput.ItemsSource = new ObservableCollection<string>(ReminderOptions.Select(x => x.Label));
        RecurrenceInput.ItemsSource = RecurrenceOptions.Select(x => x.Label).ToArray();
        foreach (var (label, rule) in ReminderOptions) _reminderByLabel[label] = rule;
        foreach (var (label, rule) in RecurrenceOptions) _recurrenceByLabel[label] = rule;
        DataObject.AddPastingHandler(TitleInput, OnTitlePasting);
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } window)
            {
                window.Deactivated -= OnWindowDeactivated;
                window.Deactivated += OnWindowDeactivated;
            }
        };
        Unloaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } window) window.Deactivated -= OnWindowDeactivated;
        };
        ResetState();
    }

    public void Open()
    {
        ResetState();
        Visibility = Visibility.Visible;
        UpdateLayout();
        TitleInput.Focus();
        TitleInput.CaretIndex = 0;
    }

    public void Close()
    {
        if (!IsOpen) return;
        TimePickerPopup.IsOpen = false;
        Visibility = Visibility.Collapsed;
        Keyboard.ClearFocus();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public void SetAiBusy(bool busy)
    {
        AddButton.IsEnabled = !busy;
        AiButton.IsEnabled = !busy;
        AiSpinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        AiButtonText.Text = busy ? "解析中" : "AI 拆解";
    }

    private void ResetState()
    {
        _syncing = true;
        TimePickerPopup.IsOpen = false;
        _dueAt = null;
        _pendingDate = null;
        _dateOnlyPending = false;
        _reminder = null;
        _recurrence = RecurrenceRule.None;
        _timeEdited = false;
        _reminderEdited = false;
        _recurrenceEdited = false;
        TitleInput.Clear();
        DetailsInput.Clear();
        DetailsInput.Visibility = Visibility.Collapsed;
        HintText.Text = "Enter 记下 · Shift+Enter 展开细节";
        RefreshFieldControls();
        _syncing = false;
    }

    private void OnTitleTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (TitleInput.Text.Length > MaxTitleLength)
        {
            var overflow = TitleInput.Text[MaxTitleLength..];
            _syncing = true;
            TitleInput.Text = TitleInput.Text[..MaxTitleLength];
            DetailsInput.Text += overflow;
            DetailsInput.Visibility = Visibility.Visible;
            HintText.Text = "Enter 记下 · Shift+Enter 换行";
            _syncing = false;
            DetailsInput.Focus();
            DetailsInput.CaretIndex = DetailsInput.Text.Length;
        }
        ParseComposerText();
    }

    private void OnDetailsTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (DetailsInput.Text.Length > 0) DetailsInput.Visibility = Visibility.Visible;
        ParseComposerText();
    }

    private void OnTitlePasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText)) return;
        e.CancelCommand();
        var text = e.DataObject.GetData(DataFormats.UnicodeText) as string ?? "";
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var firstLine = lines[0];
        var remaining = string.Join("\n", lines.Skip(1));
        var start = TitleInput.SelectionStart;
        var length = TitleInput.SelectionLength;
        TitleInput.Text = TitleInput.Text.Remove(start, length).Insert(start, firstLine);
        TitleInput.CaretIndex = start + firstLine.Length;
        if (remaining.Length == 0) return;
        DetailsInput.Text += remaining;
        DetailsInput.Visibility = Visibility.Visible;
        HintText.Text = "Enter 记下 · Shift+Enter 换行";
    }

    private NaturalTimeResult ParseComposer(string text)
        => NaturalTimeParser.Parse(text, Clock.GetLocalNow());

    private void ParseComposerText()
    {
        var text = TitleInput.Text.Trim();
        if (DetailsInput.Text.Length > 0) text += "\n" + DetailsInput.Text;
        var parsed = ParseComposer(text);
        if (!_timeEdited)
        {
            if (parsed.HasExplicitTime)
            {
                _dueAt = parsed.Time;
                _pendingDate = null;
                _dateOnlyPending = false;
            }
            else if (parsed.Time is { } dateOnly)
            {
                _dueAt = null;
                _pendingDate = dateOnly.LocalDateTime.Date;
                _dateOnlyPending = true;
            }
            else
            {
                _dueAt = null;
                _pendingDate = null;
                _dateOnlyPending = false;
            }
        }
        if (!_reminderEdited) _reminder = parsed.Reminder?.ToRule();
        if (!_recurrenceEdited) _recurrence = parsed.Recurrence.ToRule();
        RefreshFieldControls();
    }

    private void RefreshFieldControls()
    {
        _syncing = true;
        TimeValueText.Text = _dateOnlyPending && _pendingDate is { } pending
            ? $"{pending:yyyy-M-dd}（选择时间）"
            : FormatDue(_dueAt);
        var reminderLabel = ReminderLabel(_reminder);
        if (!_reminderByLabel.ContainsKey(reminderLabel))
        {
            _reminderByLabel[reminderLabel] = _reminder;
            ((ObservableCollection<string>)ReminderInput.ItemsSource).Add(reminderLabel);
        }
        ReminderInput.SelectedItem = reminderLabel;
        RecurrenceInput.SelectedItem = RecurrenceOptions.FirstOrDefault(x => x.Rule == _recurrence).Label;
        _syncing = false;
    }

    private void OnTimePickClick(object sender, RoutedEventArgs e)
    {
        if (TimePickerPopup.IsOpen) TimePickerPopup.IsOpen = false;
        else OpenManualTimePicker();
    }

    private void OpenManualTimePicker()
    {
        var now = Clock.GetLocalNow();
        var date = _dueAt?.LocalDateTime.Date ?? _pendingDate ?? now.LocalDateTime.Date;
        ManualTimePicker.Clock = Clock;
        ManualTimePicker.Configure(date, _dueAt?.LocalDateTime.Hour ?? now.Hour, _dueAt?.LocalDateTime.Minute ?? now.Minute);
        PositionTimePickerPopup();
        TimePickerPopup.IsOpen = true;
    }

    private void OnManualTimeChanged(object sender, EventArgs e)
    {
        if (ManualTimePicker.SelectedLocalDateTime is not { } date) return;
        var offset = Clock.GetLocalNow().Offset;
        _dueAt = new DateTimeOffset(date.Year, date.Month, date.Day, date.Hour, date.Minute, 0, offset);
        _pendingDate = null;
        _dateOnlyPending = false;
        _timeEdited = true;
        RefreshFieldControls();
    }

    private void OnManualTimeClear(object sender, EventArgs e)
    {
        _dueAt = null;
        _pendingDate = null;
        _dateOnlyPending = false;
        _timeEdited = true;
        RefreshFieldControls();
        TimePickerPopup.IsOpen = false;
    }

    private void OnTimePickerOpened(object sender, EventArgs e) => PositionTimePickerPopup();

    private void PositionTimePickerPopup()
    {
        if (Window.GetWindow(this) is not { } window || window.ActualWidth <= 0) return;
        var availableWidth = Math.Max(240, window.ActualWidth - 32);
        ManualTimePicker.AvailableWidth = availableWidth;
        ManualTimePicker.UpdateLayout();
        var anchor = TimeValueText.TransformToVisual(window).Transform(new Point(TimeValueText.ActualWidth / 2, 0));
        var width = Math.Min(ManualTimePicker.ActualWidth, availableWidth);
        TimePickerPopup.HorizontalOffset = window.ActualWidth / 2 - anchor.X - width / 2;
        TimePickerPopup.Placement = anchor.Y + ManualTimePicker.ActualHeight + 18 <= window.ActualHeight
            ? PlacementMode.Bottom
            : PlacementMode.Top;
    }

    private void OnReminderSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || ReminderInput.SelectedItem is not string label) return;
        _reminder = _reminderByLabel[label];
        _reminderEdited = true;
    }

    private void OnRecurrenceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || RecurrenceInput.SelectedItem is not string label) return;
        _recurrence = _recurrenceByLabel[label];
        _recurrenceEdited = true;
    }

    private void OnTitlePreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Return) return;
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            DetailsInput.Visibility = Visibility.Visible;
            HintText.Text = "Enter 记下 · Shift+Enter 换行";
            DetailsInput.Focus();
            return;
        }
        SubmitAdd();
    }

    private void OnDetailsPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Return || Keyboard.Modifiers == ModifierKeys.Shift) return;
        e.Handled = true;
        SubmitAdd();
    }

    private void OnComposerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Return || Keyboard.Modifiers != ModifierKeys.None) return;
        if (sender is ComboBox { IsDropDownOpen: true }) return;
        e.Handled = true;
        SubmitAdd();
    }

    private void OnAddClick(object sender, RoutedEventArgs e) => SubmitAdd();

    private void OnAiClick(object sender, RoutedEventArgs e)
    {
        if (_dateOnlyPending)
        {
            OpenManualTimePicker();
            return;
        }
        if (CreateDraft() is { } draft) AiRequested?.Invoke(draft);
    }

    private void SubmitAdd()
    {
        if (_dateOnlyPending)
        {
            OpenManualTimePicker();
            return;
        }
        if (CreateDraft() is { } draft) AddRequested?.Invoke(draft);
    }

    private NewTaskDraft? CreateDraft()
    {
        var title = TitleInput.Text.Trim();
        if (title.Length == 0) return null;
        return new NewTaskDraft(title, DetailsInput.Text.TrimEnd(), _dueAt, _reminder, _recurrence);
    }

    private void OnOverlayMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (TimePickerPopup.IsOpen)
        {
            if (IsPopupSubtreeClick(e.OriginalSource as DependencyObject)) return;
            if (IsDescendantOf(e.OriginalSource as DependencyObject, TimeFieldButton))
            {
                TimePickerPopup.IsOpen = false;
                e.Handled = true;
                return;
            }
            TimePickerPopup.IsOpen = false;
        }
        if (ReferenceEquals(e.OriginalSource, OverlayRoot)) Close();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) => TimePickerPopup.IsOpen = false;

    private static bool IsPopupSubtreeClick(DependencyObject? source)
    {
        for (var current = source; current is Visual; current = VisualTreeHelper.GetParent(current))
        {
            if (VisualTreeHelper.GetParent(current) is null) return current is not Window;
        }
        return false;
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject target)
    {
        for (var current = source; current is not null;)
        {
            if (ReferenceEquals(current, target)) return true;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    private static string FormatDue(DateTimeOffset? due) => due is null
        ? "未定时"
        : $"{due.Value.LocalDateTime:yyyy-M-d HH:mm}";

    private static string ReminderLabel(ReminderRule? rule) => rule switch
    {
        null => "不提醒",
        { Mode: ReminderMode.OnTime } => "准时",
        { Mode: ReminderMode.Before5Minutes } => "提前5分钟",
        { Mode: ReminderMode.Before1Hour } => "提前1小时",
        { Mode: ReminderMode.Custom, CustomOffset: { } offset } => FormatOffset(offset),
        _ => "准时",
    };

    private static string FormatOffset(TimeSpan offset)
    {
        if (offset.TotalDays >= 1 && offset.TotalDays % 1 == 0) return $"提前{(int)offset.TotalDays}天";
        if (offset.TotalHours >= 1 && offset.TotalHours % 1 == 0) return $"提前{(int)offset.TotalHours}小时";
        return $"提前{(int)offset.TotalMinutes}分钟";
    }
}
