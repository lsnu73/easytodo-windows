using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using easyTodo.App.ViewModels;
using easyTodo.Core.Models;

namespace easyTodo.App.Views;

/// <summary>详情纸交互（交互模型 renderDetail + fieldsHTML + change/input 事件）。</summary>
public partial class DetailSheet : UserControl
{
    private readonly (string Key, string Label)[] _reminderOptions =
    [
        ("none", "不提醒"),
        ("ontime", "准时提醒"),
        ("5m", "提前 5 分钟"),
        ("1h", "提前 1 小时"),
        ("custom", "自定义"),
    ];

    private readonly (string Key, string Label)[] _recurrenceOptions =
    [
        ("none", "不重复"),
        ("daily", "每天"),
        ("weekly", "每周"),
        ("monthly", "每月"),
        ("yearly", "每年"),
        ("workdays", "只工作日"),
        ("holidays", "只节假日"),
    ];

    private readonly (string Key, string Label)[] _customUnits =
    [
        ("分钟", "分钟"), ("小时", "小时"), ("天", "天"),
    ];

    public DetailSheet()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>详情纸操作请求 → MainWindow 处理。</summary>
    public event EventHandler<DetailAction>? DetailRequested;

    private DetailViewModel? Vm => DataContext as DetailViewModel;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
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
        if (Vm?.Mode == DetailViewModel.DetailMode.Timeline &&
            e.PropertyName is nameof(DetailViewModel.TimelineNodes) or nameof(DetailViewModel.Steps))
            ApplyButtons();
    }

    private void ApplyMode()
    {
        if (Vm is null) return;
        HeaderText.Text = Vm.HeaderTitle;
        BackButton.Visibility = Vm.Back is not null ? Visibility.Visible : Visibility.Collapsed;
        var timeline = Vm.Mode == DetailViewModel.DetailMode.Timeline;
        FieldsPanel.Visibility = timeline ? Visibility.Collapsed : Visibility.Visible;
        TimelinePanel.Visibility = timeline ? Visibility.Visible : Visibility.Collapsed;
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
        DoneButton.Content = done ? "↩ 标为未完成" : "✓ 完成";
        DoneButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3e, 0x7a, 0x5e));
        DoneButton.Foreground = System.Windows.Media.Brushes.White;
        DoneButton.BorderThickness = new Thickness(1);
        DoneButton.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2c, 0x5a, 0x45));
        DoneButton.Padding = new Thickness(0, 8, 0, 8);
        DoneButton.FontSize = 12;
        DoneButton.FontWeight = FontWeights.Bold;

        DeleteButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x14, 0xb0, 0x3a));
        DeleteButton.Foreground = (System.Windows.Media.Brush)FindResource("RedBrush");
        DeleteButton.Padding = new Thickness(14, 8, 14, 8);
        DeleteButton.FontSize = 12;
        DeleteButton.FontWeight = FontWeights.Bold;
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, DetailAction.Back);
    private void OnCloseClick(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, DetailAction.Close);
    private void OnToggleDone(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, DetailAction.ToggleDone);
    private void OnDelete(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, DetailAction.Delete);
    private void OnStepClick(object sender, MouseButtonEventArgs e) =>
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.OpenStep, (sender as Border)?.DataContext as TaskItemViewModel));
    private void OnTimelineNodeClick(object sender, MouseButtonEventArgs e) =>
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.OpenNode, (sender as Border)?.Tag as TimelineNodeViewModel));
    private void OnAddStep(object sender, RoutedEventArgs e) => DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.AddStep, StepInput.Text));
    private void OnStepInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && StepInput.Text.Trim().Length > 0)
            DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.AddStep, StepInput.Text));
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
