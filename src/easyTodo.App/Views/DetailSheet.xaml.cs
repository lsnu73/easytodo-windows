using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using easyTodo.App.Infrastructure;
using easyTodo.App.ViewModels;

namespace easyTodo.App.Views;

/// <summary>详情纸交互（交互模型 renderDetail + fieldsHTML + change/input 事件）。</summary>
public partial class DetailSheet : UserControl
{
    private sealed record Option(string Key, string Label);

    private readonly Option[] _reminderOptions =
    [
        new("none", "不提醒"),
        new("ontime", "准时提醒"),
        new("5m", "提前 5 分钟"),
        new("1h", "提前 1 小时"),
        new("custom", "自定义"),
    ];

    private readonly Option[] _recurrenceOptions =
    [
        new("none", "不重复"),
        new("daily", "每天"),
        new("weekly", "每周"),
        new("monthly", "每月"),
        new("yearly", "每年"),
        new("workdays", "只工作日"),
        new("holidays", "只节假日"),
    ];

    private readonly Option[] _customUnits =
    [
        new("分钟", "分钟"), new("小时", "小时"), new("天", "天"),
    ];

    public DetailSheet()
    {
        InitializeComponent();
        NoiseLayer.Fill = ArtBrushes.Noise(0.09);
        SizeChanged += (_, _) => UpdateShadow();
        DataContextChanged += OnDataContextChanged;
    }

    private void UpdateShadow()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var s = ArtBrushes.PaperShadow(ActualWidth, ActualHeight, "detail");
        ShadowImage.Source = s.Source;
        ShadowImage.Margin = new Thickness(-s.Pad, -s.Pad, -s.Pad, -(s.Pad + s.ExtraBottom));
    }

    /// <summary>详情纸操作请求 → MainWindow 处理。</summary>
    public event EventHandler<DetailAction>? DetailRequested;

    private DetailViewModel? Vm => DataContext as DetailViewModel;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is DetailViewModel old) old.PropertyChanged -= OnVmPropertyChanged;
        if (Vm is null) return;

        ReminderBox.ItemsSource = _reminderOptions;
        RecurrenceBox.ItemsSource = _recurrenceOptions;
        CustomUnitBox.ItemsSource = _customUnits;

        Vm.PropertyChanged -= OnVmPropertyChanged;
        Vm.PropertyChanged += OnVmPropertyChanged;
        ApplyMode();
        ApplyButtons();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DetailViewModel.Mode)) ApplyMode();
        if (e.PropertyName == nameof(DetailViewModel.ReminderKey)) ApplyCustomReminderRow();
        if (e.PropertyName == nameof(DetailViewModel.IsDone)) ApplyButtons();
        if (e.PropertyName is nameof(DetailViewModel.TimelineNodes) or nameof(DetailViewModel.Steps))
            ApplyButtons();
    }

    private void ApplyMode()
    {
        if (Vm is null) return;
        HeaderText.Text = Vm.HeaderTitle;
        BackButton.Visibility = Vm.Back is not null ? Visibility.Visible : Visibility.Collapsed;

        var timeline = Vm.ShowTimeline;
        FieldsPanel.Visibility = timeline ? Visibility.Collapsed : Visibility.Visible;
        TimelinePanel.Visibility = timeline ? Visibility.Visible : Visibility.Collapsed;
        TimelineNoteText.Text = Vm.TimelineNote;
        AddStepPanel.Visibility = Vm.ShowAddStep ? Visibility.Visible : Visibility.Collapsed;
        ChainTailText.Visibility = Vm.ShowChainTail ? Visibility.Visible : Visibility.Collapsed;

        StepsList.ItemsSource = Vm.Steps;
        StepsListPanel.Visibility = Vm.ShowStepsList ? Visibility.Visible : Visibility.Collapsed;
        TimelineList.ItemsSource = Vm.TimelineNodes;
        ApplyCustomReminderRow();
        ApplyButtons();
    }

    private void ApplyCustomReminderRow() =>
        CustomReminderRow.Visibility = Vm?.ReminderKey == "custom" ? Visibility.Visible : Visibility.Collapsed;

    private void ApplyButtons()
    {
        if (Vm is null) return;
        var done = Vm.IsDone;

        DoneButton.Content = Vm.Mode == DetailViewModel.DetailMode.Step
            ? (done ? "↩ 标为未完成" : "✓ 完成此步")
            : (done ? "↩ 标为未完成" : "✓ 完成");
        DoneButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3e, 0x7a, 0x5e));
        DoneButton.Foreground = System.Windows.Media.Brushes.White;
        DoneButton.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2c, 0x5a, 0x45));

        DeleteButton.Content = Vm.Mode == DetailViewModel.DetailMode.Step ? "✕ 删除步骤" : "✕ 删除";
        DeleteButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x14, 0xB0, 0x3A, 0x3A));
        DeleteButton.Foreground = (System.Windows.Media.Brush)FindResource("RedBrush");
        DeleteButton.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x80, 0xB0, 0x3A, 0x3A));
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, DetailAction.Back);
    private void OnCloseClick(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, DetailAction.Close);
    private void OnToggleDone(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, DetailAction.ToggleDone);
    private void OnDelete(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, DetailAction.Delete);

    private void OnStepClick(object sender, MouseButtonEventArgs e) =>
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.OpenStep, (sender as Border)?.DataContext as TaskItemViewModel));

    private void OnTimelineNodeClick(object sender, MouseButtonEventArgs e) =>
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.OpenNode, (sender as Border)?.DataContext as TimelineNodeViewModel));

    private void OnAddStep(object sender, RoutedEventArgs e) => SubmitStep();

    private void OnStepInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SubmitStep();
    }

    private void SubmitStep()
    {
        var text = StepInput.Text.Trim();
        if (text.Length == 0) return;
        StepInput.Clear();
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.AddStep, text));
    }
}

public enum DetailActionKind
{
    Back,
    Close,
    ToggleDone,
    Delete,
    OpenStep,
    OpenNode,
    AddStep,
}

/// <summary>详情纸 → 主窗的操作请求（避免 DetailSheet 直接持有服务）。</summary>
public sealed record DetailAction(DetailActionKind Kind, object? Payload = null)
{
    public static DetailAction Back { get; } = new(DetailActionKind.Back);
    public static DetailAction Close { get; } = new(DetailActionKind.Close);
    public static DetailAction ToggleDone { get; } = new(DetailActionKind.ToggleDone);
    public static DetailAction Delete { get; } = new(DetailActionKind.Delete);
}
