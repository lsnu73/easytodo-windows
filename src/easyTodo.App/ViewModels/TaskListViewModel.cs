using System.Collections.Specialized;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using easyTodo.Core.TimeParsing;
using easyTodo.Core.Sync;

namespace easyTodo.App.ViewModels;

/// <summary>
/// 纸堆主界面 ViewModel（对应交互模型 store + renderAll）。
/// </summary>
public partial class TaskListViewModel : ObservableObject
{
    private readonly TodoService _service;
    private TaskItemViewModel? _lastDeleted;

    public TaskListViewModel(TodoService service)
    {
        _service = service;
        WeakReferenceMessenger.Default.Register<TasksChangedMessage>(this, (_, _) => Refresh());
        Refresh();
    }

    // ===== 纸张视图 =====
    [ObservableProperty] private SheetViewId _currentView = SheetViewId.Today;

    /// <summary>当前中央纸的任务条目。</summary>
    public ObservableCollection<TaskItemViewModel> Items { get; } = [];

    /// <summary>纸堆预览计数（viewId → count）。</summary>
    public IReadOnlyDictionary<SheetViewId, int> PreviewCounts { get; private set; } =
        new Dictionary<SheetViewId, int>();

    /// <summary>近 7 天视图按日期分组键（任务 Id → 组标题，null = 无组）。</summary>
    public IReadOnlyDictionary<Guid, string> WeekGroups { get; private set; } = new Dictionary<Guid, string>();

    /// <summary>今天视图中未定时的条目集合（「随时 · 未定时」分组）。</summary>
    public ObservableCollection<TaskItemViewModel> UndatedItems { get; } = [];

    // ===== 详情纸 =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailOpen))]
    private DetailViewModel? _detail;

    public bool DetailOpen => Detail is not null;

    // ===== 撤销纸条 =====
    [ObservableProperty] private string? _snackText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SnackVisible))]
    private bool _snackHidden = true;

    public bool SnackVisible => !SnackHidden;

    // ===== 布局联动 =====
    /// <summary>视图切换 / 详情开合 → MainWindow 重算纸张布局。</summary>
    public event Action? LayoutInvalidated;

    /// <summary>刷新计数（列表重建也用它）。</summary>
    public event Action? ListRefreshed;

    // ===== 视图数据 =====
    public void Refresh()
    {
        var today = DateTimeOffset.Now;
        var (filter, trash) = CurrentView switch
        {
            SheetViewId.Today => (TaskViewFilter.Today, false),
            SheetViewId.Tomorrow => (TaskViewFilter.Tomorrow, false),
            SheetViewId.Week => (TaskViewFilter.Next7Days, false),
            SheetViewId.Done => (TaskViewFilter.Completed, false),
            SheetViewId.Trash => (TaskViewFilter.Deleted, true),
            _ => ((TaskViewFilter?)null, false),
        };

        // 列表视图重建
        Items.Clear();
        UndatedItems.Clear();
        var weekGroups = new Dictionary<Guid, string>();
        if (filter is { } f)
        {
            var tasks = _service.Query(f).ToList();
            if (CurrentView == SheetViewId.Week)
            {
                foreach (var t in tasks) weekGroups[t.Id] = GroupLabel(t.DueAt!.Value, today);
            }

            foreach (var t in tasks)
            {
                var vm = new TaskItemViewModel(t) { ShowRestore = trash };
                vm.RefreshChips(today, _service.DeviceId);
                Items.Add(vm);
            }
        }

        // 今天视图：未定时拆到「随时」组
        if (CurrentView == SheetViewId.Today)
        {
            for (var i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i].Task.DueAt is null)
                {
                    UndatedItems.Insert(0, Items[i]);
                    Items.RemoveAt(i);
                }
            }
        }

        WeekGroups = weekGroups;
        OnPropertyChanged(nameof(WeekGroups));
        OnPropertyChanged(nameof(Items));

        // 计数
        PreviewCounts = new Dictionary<SheetViewId, int>
        {
            [SheetViewId.Today] = _service.Query(TaskViewFilter.Today).Count,
            [SheetViewId.Tomorrow] = _service.Query(TaskViewFilter.Tomorrow).Count,
            [SheetViewId.Week] = _service.Query(TaskViewFilter.Next7Days).Count,
            [SheetViewId.Calendar] = _service.All().Count(t => t.DeletedAt is null && t.DueAt is not null),
            [SheetViewId.Canvas] = 0, // ? 画布卡片计数待画布功能接入
            [SheetViewId.Done] = _service.Query(TaskViewFilter.Completed).Count,
            [SheetViewId.Trash] = _service.Query(TaskViewFilter.Deleted).Count,
        };
        OnPropertyChanged(nameof(PreviewCounts));
        ListRefreshed?.Invoke();
    }

    public void SwitchView(SheetViewId id)
    {
        if (CurrentView == id) return;
        CurrentView = id;
        Detail = null; // 换纸时静默收起详情（HTML closeDetailSilent）
        Refresh();
        LayoutInvalidated?.Invoke();
    }

    public void CycleView(int delta)
    {
        var ids = Enum.GetValues<SheetViewId>();
        var i = (Array.IndexOf(ids, CurrentView) + delta + ids.Length) % ids.Length;
        SwitchView(ids[i]);
    }

    // ===== 建任务 =====
    [ObservableProperty] private string _addInput = "";

    /// <summary>输入框上方的时间解析预览芯片文本（HTML pchip）。</summary>
    [ObservableProperty] private string? _addPreview;

    [ObservableProperty] private bool _addPreviewVisible;

    [RelayCommand]
    public async Task AddFromInputAsync()
    {
        if (string.IsNullOrWhiteSpace(AddInput)) return;
        var parsed = NaturalTimeParser.Parse(AddInput, DateTimeOffset.Now);
        var title = parsed.CleanedText.Length > 0 ? parsed.CleanedText : AddInput.Trim();

        var task = await _service.AddAsync(title, parsed.Time);
        var reminderRule = parsed.Time is null
            ? null
            : parsed.Reminder switch
            {
                { Custom: false, CustomAmount: 5, Unit: CustomUnit.Minute } => new ReminderRule(ReminderMode.Before5Minutes),
                { Custom: false, CustomAmount: 1, Unit: CustomUnit.Hour } => new ReminderRule(ReminderMode.Before1Hour),
                { Custom: true } h => new ReminderRule(ReminderMode.Custom, TimeSpan.FromMinutes(h.Unit switch
                {
                    CustomUnit.Minute => h.CustomAmount,
                    CustomUnit.Hour => h.CustomAmount * 60,
                    _ => h.CustomAmount * 24 * 60,
                })),
                _ => new ReminderRule(ReminderMode.OnTime),
            };
        var recurrence = parsed.Recurrence switch
        {
            RecurrenceHint.Daily => RecurrenceRule.Daily,
            RecurrenceHint.Weekly => RecurrenceRule.Weekly,
            RecurrenceHint.Monthly => RecurrenceRule.Monthly,
            RecurrenceHint.Yearly => RecurrenceRule.Yearly,
            RecurrenceHint.WorkdaysOnly => RecurrenceRule.WorkdaysOnly,
            RecurrenceHint.HolidaysOnly => RecurrenceRule.HolidaysOnly,
            _ => RecurrenceRule.None,
        };
        await _service.UpdateAsync(task.Id, t =>
        {
            t.Reminder = reminderRule;
            t.Recurrence = recurrence;
        });

        AddInput = "";
        AddPreviewVisible = false;
    }

    // ===== 条目操作 =====
    [RelayCommand]
    public async Task ToggleAsync(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        if (task.Status == TaskStatus.Completed)
            await _service.UpdateAsync(id, t => t.Status = TaskStatus.Active);
        else
            await _service.CompleteAsync(id);
    }

    [RelayCommand]
    public async Task DeleteAsync(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        await _service.DeleteAsync(id);
        _lastDeleted = null;
        ShowSnack($"已删除「{task.Title}」", canUndo: true);
        if (Detail is { } d && (d.TaskId == id)) Detail = null;
    }

    [RelayCommand]
    public async Task RestoreAsync(Guid id)
    {
        await _service.RestoreAsync(id);
        ShowSnack("已恢复", canUndo: false);
    }

    [RelayCommand]
    private void UndoSnack()
    {
        SnackHidden = true;
    }

    /// <summary>某日（自然日）有截止时间的未删除任务（日历落格用）。</summary>
    public IReadOnlyList<TodoTask> TasksDueOn(DateTime date) =>
        _service.All().Where(t => t.DeletedAt is null && t.DueAt is { } d && d.LocalDateTime.Date == date).ToList();

    /// <summary>供视图直接弹纸条（详情纸删除等）。</summary>
    public void ShowSnackManual(string text)
    {
        SnackText = text;
        SnackHidden = false;
        _ = Task.Delay(4200).ContinueWith(_ => SnackHidden = true);
    }

    private void ShowSnack(string text, bool canUndo)
    {
        SnackText = text;
        SnackHidden = false;
        // 纸条 4.2s 后自动收回（HTML snackT 行为）
        _ = Task.Delay(4200).ContinueWith(_ => SnackHidden = true);
    }

    // ===== 详情 =====
    public void OpenDetail(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null || task.DeletedAt is not null) return;

        var children = _service.All().Where(t => t.ParentTaskId == id && t.DeletedAt is null).ToList();
        Detail = new DetailViewModel(_service, id, children.Count > 0 ? DetailViewModel.DetailMode.Timeline : DetailViewModel.DetailMode.TaskFields);
        Detail.RefreshCollections();
        LayoutInvalidated?.Invoke();
    }

    public void OpenStepDetail(DetailViewModel current, Guid parentId, Guid stepId)
    {
        var step = new DetailViewModel(_service, parentId, DetailViewModel.DetailMode.Step, stepId, back: current);
        Detail = step;
        LayoutInvalidated?.Invoke();
    }

    public void OpenParentFromTimeline(DetailViewModel current, Guid parentId)
    {
        Detail = new DetailViewModel(_service, parentId, DetailViewModel.DetailMode.TaskFields, back: current);
        LayoutInvalidated?.Invoke();
    }

    public void DetailBack()
    {
        if (Detail?.Back is { } back) Detail = back;
        else Detail = null;
        LayoutInvalidated?.Invoke();
    }

    public void CloseDetail()
    {
        Detail = null;
        LayoutInvalidated?.Invoke();
    }

    private static string GroupLabel(DateTimeOffset due, DateTimeOffset now)
    {
        if (due.Date == now.Date) return "今天";
        if (due.Date == now.Date.AddDays(1)) return "明天";
        var wd = due.DayOfWeek switch
        {
            DayOfWeek.Sunday => "日",
            DayOfWeek.Monday => "一",
            DayOfWeek.Tuesday => "二",
            DayOfWeek.Wednesday => "三",
            DayOfWeek.Thursday => "四",
            DayOfWeek.Friday => "五",
            _ => "六",
        };
        return $"{due.Month}/{due.Day} 周{wd}";
    }
}
