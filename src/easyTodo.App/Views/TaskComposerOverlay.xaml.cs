using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using easyTodo.App.ViewModels;
using easyTodo.Core.Models;
using easyTodo.Core.TimeParsing;
using Serilog;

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
    private bool _imeComposing;
    private bool _titleSplitScheduled;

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
        // 输入法一次性提交整段文本时，TextChanged 仍在输入法/文本存储的处理栈内；
        // 此时同步改写 TextBox.Text 会重入并让进程崩溃。记录组合状态，等组合结束后再拆标题。
        TextCompositionManager.AddPreviewTextInputStartHandler(TitleInput, OnTitleCompositionStarted);
        TextCompositionManager.AddPreviewTextInputHandler(TitleInput, OnTitleCompositionCompleted);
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
        TitleInput.ClearTokens();
        DetailsInput.ClearTokens();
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
        TitleInput.ClearTokens();
        DetailsInput.ClearTokens();
        TitleInput.Clear();
        DetailsInput.Clear();
        DetailsInput.Visibility = Visibility.Collapsed;
        UpdatePlaceholders();
        HintText.Text = "Enter 记下 · Shift+Enter 展开细节";
        RefreshFieldControls();
        _syncing = false;
    }

    private void OnTitleTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        UpdatePlaceholders();
        if (TitleInput.Text.Length > MaxTitleLength)
        {
            ScheduleTitleOverflowSplit();
            return; // 拆分回调里再解析，避免在批量输入过程中读半成品文本
        }
        if (!_imeComposing) ParseComposerText();
    }

    private void UpdatePlaceholders()
    {
        TitlePlaceholder.Visibility = TitleInput.Text.Length == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        DetailsPlaceholder.Visibility = DetailsInput.Text.Length == 0 && DetailsInput.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnTitleCompositionStarted(object sender, TextCompositionEventArgs e)
    {
        _imeComposing = true;
        Log.Debug("标题输入法组合开始");
    }

    private void OnTitleCompositionCompleted(object sender, TextCompositionEventArgs e)
    {
        _imeComposing = false;
        Log.Debug("标题输入法组合结束，标题长度 {Length}", TitleInput.Text.Length);
        if (TitleInput.Text.Length > MaxTitleLength) ScheduleTitleOverflowSplit();
        else ParseComposerText();
    }

    /// <summary>延迟到当前输入事件处理完再改 TextBox.Text，避免输入法批量提交时重入文本存储。</summary>
    private void ScheduleTitleOverflowSplit()
    {
        if (_imeComposing || _titleSplitScheduled) return;
        _titleSplitScheduled = true;
        Log.Debug("标题超过 {Max} 字，准备拆分到细节，当前长度 {Length}", MaxTitleLength, TitleInput.Text.Length);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _titleSplitScheduled = false;
            if (!IsLoaded || !IsVisible) return;
            ApplyTitleOverflowSplit();
        }));
    }

    private void ApplyTitleOverflowSplit()
    {
        if (_imeComposing) return;
        var (title, details) = SplitOverflow(TitleInput.Text, DetailsInput.Text);
        if (title == TitleInput.Text && details == DetailsInput.Text) return;

        _syncing = true;
        try
        {
            TitleInput.Text = title;
            DetailsInput.Text = details;
            DetailsInput.Visibility = Visibility.Visible;
            HintText.Text = "Enter 记下 · Shift+Enter 换行";
        }
        finally
        {
            _syncing = false;
        }
        DetailsInput.Focus();
        DetailsInput.CaretIndex = DetailsInput.Text.Length;
        UpdatePlaceholders();
        Log.Debug("标题拆分完成，标题长度 {TitleLength}，细节长度 {DetailsLength}", title.Length, details.Length);
        ParseComposerText();
    }

    /// <summary>把标题超过 maxTitleLength 的部分追加到细节末尾（纯函数）。</summary>
    public static (string Title, string Details) SplitOverflow(
        string title, string details, int maxTitleLength = MaxTitleLength)
    {
        if (title.Length <= maxTitleLength) return (title, details);
        return (title[..maxTitleLength], details + title[maxTitleLength..]);
    }

    private void OnDetailsTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (DetailsInput.Text.Length > 0) DetailsInput.Visibility = Visibility.Visible;
        UpdatePlaceholders();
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
        UpdatePlaceholders();
        HintText.Text = "Enter 记下 · Shift+Enter 换行";
    }

    private NaturalTimeResult ParseComposer(string text)
        => NaturalTimeParser.Parse(text, Clock.GetLocalNow());

    private void ParseComposerText()
    {
        var titleRaw = TitleInput.Text;
        var leading = titleRaw.Length - titleRaw.TrimStart().Length;
        var title = titleRaw.Trim();
        var text = DetailsInput.Text.Length > 0 ? title + "\n" + DetailsInput.Text : title;
        var parsed = ParseComposer(text);
        ApplyTokenHighlights(text, parsed, leading, title.Length, DetailsInput.Text.Length > 0);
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

    /// <summary>把解析命中词的位置换算回标题框 / 细节框各自的文本坐标，交给输入框分色高亮。</summary>
    private void ApplyTokenHighlights(string text, NaturalTimeResult parsed, int titleLeading, int titleLength, bool hasDetails)
    {
        var titleTokens = new List<NaturalTokenSpan>();
        var detailTokens = new List<NaturalTokenSpan>();
        var offset = 0;
        // 经分段消解词与词的重叠（「每周」+「周三」），保证高亮框互不相压
        foreach (var segment in NaturalTextSegments.Build(text, parsed.Tokens))
        {
            if (segment.Kind is { } kind)
            {
                if (offset < titleLength)
                {
                    titleTokens.Add(new NaturalTokenSpan(
                        offset + titleLeading,
                        Math.Min(segment.Text.Length, titleLength - offset),
                        kind));
                }
                else if (hasDetails && offset > titleLength)
                {
                    detailTokens.Add(new NaturalTokenSpan(offset - titleLength - 1, segment.Text.Length, kind));
                }
            }
            offset += segment.Text.Length;
        }
        TitleInput.Tokens = titleTokens;
        DetailsInput.Tokens = detailTokens;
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
        var scale = MainWindow.CurrentUiScale;
        ManualTimePicker.LayoutTransform = new ScaleTransform(scale, scale);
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
        var scale = MainWindow.CurrentUiScale > 0 ? MainWindow.CurrentUiScale : 1;
        var availableWidth = Math.Max(240, window.ActualWidth - 32);
        ManualTimePicker.AvailableWidth = availableWidth / scale;
        ManualTimePicker.UpdateLayout();
        var anchor = TimeValueText.TransformToVisual(window).Transform(new Point(TimeValueText.ActualWidth / 2, 0));
        var width = Math.Min(ManualTimePicker.ActualWidth * scale, availableWidth);
        var height = ManualTimePicker.ActualHeight * scale;
        TimePickerPopup.HorizontalOffset = window.ActualWidth / 2 - anchor.X - width / 2;
        TimePickerPopup.Placement = anchor.Y + height + 18 <= window.ActualHeight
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
        // 拆分可能还在后台等待（输入法刚提交）；提交前同步算一次，避免标题超长、细节丢字。
        var (rawTitle, details) = SplitOverflow(TitleInput.Text, DetailsInput.Text);
        var title = rawTitle.Trim();
        if (title.Length == 0) return null;
        return new NewTaskDraft(title, details.TrimEnd(), _dueAt, _reminder, _recurrence);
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
