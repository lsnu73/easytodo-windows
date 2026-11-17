using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using easyTodo.Core.Models;
using easyTodo.Core;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using easyTodo.Core.TimeParsing;

namespace easyTodo.App.ViewModels;

/// <summary>时间线节点（交互模型 图1 形态）。</summary>
public sealed record TimelineNodeViewModel(
    Guid TargetId,
    string Label,
    string StatusText,
    bool IsDone,
    bool IsFree,
    int Indent,
    bool IsCurrent);

/// <summary>
/// 右侧详情纸（交互模型 #detail）：任务字段编辑 / 分步时间线。
/// 字段编辑按任务 Id 防抖 500ms 合并提交（开发文档 5.1 写防抖硬规则）。
/// </summary>
public partial class DetailViewModel : ObservableObject
{
    private readonly TodoService _service;
    private Guid _debounceTargetId;
    private CancellationTokenSource? _debounce;

    public DetailViewModel(TodoService service, Guid taskId, DetailMode mode, Guid? stepId = null, DetailViewModel? back = null)
    {
        _service = service;
        TaskId = taskId;
        StepId = stepId;
        Mode = mode;
        Back = back;
        LoadFromTask();
    }

    public enum DetailMode
    {
        TaskFields,
        Timeline,
        Step,
    }

    public Guid TaskId { get; }

    public Guid? StepId { get; }

    public DetailViewModel? Back { get; }

    [ObservableProperty] private DetailMode _mode;

    [ObservableProperty] private string _headerTitle = "任务详情";

    // ===== 字段（双向绑定，变更即防抖提交） =====
    [ObservableProperty] private string _title = "";

    [ObservableProperty] private DateTime? _datePart;

    [ObservableProperty] private TimeSpan _timePart = new(9, 0, 0);

    /// <summary>提醒模式：none/ontime/5m/1h/custom（对应交互模型 REM 键）。</summary>
    [ObservableProperty] private string _reminderKey = "none";

    [ObservableProperty] private int _customReminderAmount = 30;

    [ObservableProperty] private string _customReminderUnit = "分钟";

    [ObservableProperty] private string _recurrenceKey = "none";

    [ObservableProperty] private string _note = "";

    // ===== 集合 =====
    [ObservableProperty] private ObservableCollection<TimelineNodeViewModel> _timelineNodes = [];

    [ObservableProperty] private ObservableCollection<TaskItemViewModel> _steps = [];

    public bool HasSteps => Steps.Count > 0;

    public bool IsStepMode => Mode == DetailMode.Step;

    public bool ShowStepsList => Mode == DetailMode.TaskFields && HasSteps;

    public bool ShowTimelineNote => Mode == DetailMode.Timeline;

    public DateTimeOffset? DueAt { get; private set; }

    /// <summary>当前目标（任务/步骤）是否已完成。</summary>
    public bool IsDone => Target?.Status == TaskStatus.Completed;

    /// <summary>时间输入代理（TextBox 文本 ↔ TimeSpan）。</summary>
    public string TimePartText
    {
        get => TimePart.ToString(@"hh\:mm");
        set
        {
            if (TimeSpan.TryParse(value, out var t)) TimePart = t;
        }
    }

    /// <summary>当前编辑对象（任务或步骤均为独立任务记录）。</summary>
    public Guid TargetId => Mode == DetailMode.Step ? StepId ?? TaskId : TaskId;

    private TodoTask? Target => _service.All().FirstOrDefault(t => t.Id == TargetId);

    public void LoadFromTask()
    {
        var target = Target;
        if (target is null) return;

        HeaderTitle = Mode switch
        {
            DetailMode.Timeline => "时间线 · 分步",
            DetailMode.Step => "步骤详情",
            _ => "任务详情",
        };

        Title = target.Title;
        DueAt = target.DueAt;
        DatePart = target.DueAt?.LocalDateTime.Date;
        TimePart = target.DueAt is { } d ? d.LocalDateTime.TimeOfDay : new TimeSpan(9, 0, 0);
        ReminderKey = target.Reminder?.Mode switch
        {
            ReminderMode.OnTime => "ontime",
            ReminderMode.Before5Minutes => "5m",
            ReminderMode.Before1Hour => "1h",
            ReminderMode.Custom => "custom",
            _ => "none",
        };
        if (target.Reminder?.Mode == ReminderMode.Custom && target.Reminder.CustomOffset is { } off)
        {
            if (off.TotalMinutes < 60)
            {
                CustomReminderAmount = (int)off.TotalMinutes;
                CustomReminderUnit = "分钟";
            }
            else if (off.TotalHours < 24)
            {
                CustomReminderAmount = (int)off.TotalHours;
                CustomReminderUnit = "小时";
            }
            else
            {
                CustomReminderAmount = (int)off.TotalDays;
                CustomReminderUnit = "天";
            }
        }
        RecurrenceKey = target.Recurrence switch
        {
            RecurrenceRule.Daily => "daily",
            RecurrenceRule.Weekly => "weekly",
            RecurrenceRule.Monthly => "monthly",
            RecurrenceRule.Yearly => "yearly",
            RecurrenceRule.WorkdaysOnly => "workdays",
            RecurrenceRule.HolidaysOnly => "holidays",
            _ => "none",
        };
        Note = target.Note;

        RefreshCollections();
    }

    partial void OnTitleChanged(string value) => ScheduleSave();

    partial void OnDatePartChanged(DateTime? value) => ScheduleSave();

    partial void OnTimePartChanged(TimeSpan value) => ScheduleSave();

    partial void OnReminderKeyChanged(string value) => ScheduleSave();

    partial void OnCustomReminderAmountChanged(int value) => ScheduleSave();

    partial void OnCustomReminderUnitChanged(string value) => ScheduleSave();

    partial void OnRecurrenceKeyChanged(string value) => ScheduleSave();

    partial void OnNoteChanged(string value) => ScheduleSave();

    /// <summary>写防抖 500ms：同任务连续编辑合并为一次 UpdateAsync（开发文档 5.1）。</summary>
    private void ScheduleSave()
    {
        _debounce?.Cancel();
        _debounce = new CancellationTokenSource();
        _debounceTargetId = TargetId;
        var token = _debounce.Token;
        var snapshot = (Title, DatePart, TimePart, ReminderKey, CustomReminderAmount, CustomReminderUnit, RecurrenceKey, Note);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500, token);
                var amount = snapshot.CustomReminderUnit switch
                {
                    "小时" => snapshot.CustomReminderAmount * 60,
                    "天" => snapshot.CustomReminderAmount * 24 * 60,
                    _ => snapshot.CustomReminderAmount,
                };
                var reminderRule = snapshot.ReminderKey switch
                {
                    "ontime" => new ReminderRule(ReminderMode.OnTime),
                    "5m" => new ReminderRule(ReminderMode.Before5Minutes),
                    "1h" => new ReminderRule(ReminderMode.Before1Hour),
                    "custom" => new ReminderRule(ReminderMode.Custom, TimeSpan.FromMinutes(Math.Max(1, amount))),
                    _ => (ReminderRule?)null,
                };
                var recurrence = snapshot.RecurrenceKey switch
                {
                    "daily" => RecurrenceRule.Daily,
                    "weekly" => RecurrenceRule.Weekly,
                    "monthly" => RecurrenceRule.Monthly,
                    "yearly" => RecurrenceRule.Yearly,
                    "workdays" => RecurrenceRule.WorkdaysOnly,
                    "holidays" => RecurrenceRule.HolidaysOnly,
                    _ => RecurrenceRule.None,
                };
                DateTimeOffset? due = snapshot.DatePart is { } date
                    ? new DateTimeOffset(date.Year, date.Month, date.Day, snapshot.TimePart.Hours, snapshot.TimePart.Minutes, 0, DateTimeOffset.Now.Offset)
                    : null;

                await _service.UpdateAsync(_debounceTargetId, t =>
                {
                    t.Title = snapshot.Title;
                    t.DueAt = due;
                    t.Reminder = due is null ? null : reminderRule;
                    t.Recurrence = recurrence;
                    t.Note = snapshot.Note;
                });
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    /// <summary>写盘后重建时间线与步骤集合（父任务 + 子任务节点）。</summary>
    public void RefreshCollections()
    {
        var task = _service.All().FirstOrDefault(t => t.Id == TaskId);
        if (task is null) return;

        var children = _service.All().Where(t => t.ParentTaskId == TaskId && t.DeletedAt is null)
            .OrderBy(t => t.UpdatedAt).ToList();

        Steps = [.. children.Select(c => new TaskItemViewModel(c))];
        OnPropertyChanged(nameof(HasSteps));
        OnPropertyChanged(nameof(ShowStepsList));

        // 时间线：父在前，子步骤依次（HTML renderDetail tl 形态；父完成后首步解锁）
        var nodes = new List<TimelineNodeViewModel>
        {
            new(task.Id, task.Title,
                task.Status == TaskStatus.Completed ? "已完成" : $"解锁 {children.Count} 项",
                task.Status == TaskStatus.Completed, task.Status != TaskStatus.Completed, 0, false),
        };
        for (var i = 0; i < children.Count; i++)
        {
            var c = children[i];
            var prevDone = i == 0 ? task.Status == TaskStatus.Completed : children[i - 1].Status == TaskStatus.Completed;
            var free = prevDone && c.Status != TaskStatus.Completed;
            nodes.Add(new TimelineNodeViewModel(c.Id, c.Title,
                c.Status == TaskStatus.Completed ? "已完成" : free ? "可执行" : "等 1 项",
                c.Status == TaskStatus.Completed, free, 0, false));
        }

        TimelineNodes = [.. nodes];
        OnPropertyChanged(nameof(IsDone));
    }

    public async Task ToggleDoneAsync()
    {
        var id = TargetId;
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        if (task.Status == TaskStatus.Completed)
            await _service.UpdateAsync(id, t => t.Status = TaskStatus.Active);
        else
            await _service.CompleteAsync(id);
    }

    public async Task DeleteCurrentAsync()
    {
        CancelDebounce();
        await _service.DeleteAsync(TargetId);
    }

    public async Task AddStepAsync(string rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle)) return;
        // 分步任务的步骤 = 子任务（ParentTaskId 指向父任务，开发文档 7.1）
        var parsed = NaturalTimeParser.Parse(rawTitle, DateTimeOffset.Now);
        await _service.AddAsync(parsed.CleanedText.Length > 0 ? parsed.CleanedText : rawTitle, parsed.Time, TaskId);
    }

    private void CancelDebounce()
    {
        _debounce?.Cancel();
        _debounce = null;
    }
}
