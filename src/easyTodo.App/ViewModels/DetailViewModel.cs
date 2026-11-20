using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using System.Collections.ObjectModel;
using System.Windows;
using easyTodo.Core.Models;
using easyTodo.Core;
using easyTodo.Core.Relations;
using easyTodo.Core.Sync;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using easyTodo.Core.TimeParsing;

namespace easyTodo.App.ViewModels;

/// <summary>时间线节点（交互模型 图1 形态）。</summary>
public sealed record TimelineNodeViewModel(
    Guid TargetId,
    string Label,
    string StatusText,
    string StatusTone,   // done / free / wait
    bool IsDone,
    bool IsFree,
    double Indent,
    bool IsCurrent,
    int WaitCount = 0)   // 等几项（虚线圆圈弹窗用；free/done 恒 0）
{
    public Thickness IndentMargin => new(Indent, 0, 0, 0);
}

/// <summary>分步 DAG rail 的连线（easytodo.md 任务4）：From→To 两个节点间一条弧；Hot = 起点可做（绿）/ 否则铅笔灰。</summary>
public sealed record TimelineEdge(Guid From, Guid To, bool Hot);

/// <summary>
/// 右侧详情纸（交互模型 #detail）：任务字段 / 分步时间线 / 顺序时间线 / 步骤详情。
/// 字段编辑按任务 Id 防抖 500ms 合并提交（开发文档 5.1 写防抖硬规则）。
/// </summary>
public partial class DetailViewModel : ObservableObject
{
    private readonly TodoService _service;
    private readonly TimeProvider _clock;
    private Guid _debounceTargetId;
    private CancellationTokenSource? _debounce;
    private bool _loading;

    public DetailViewModel(TodoService service, Guid taskId, DetailMode mode, Guid? stepId = null, DetailViewModel? back = null, TimeProvider? clock = null)
    {
        _service = service;
        _clock = clock ?? TimeProvider.System;
        TaskId = taskId;
        StepId = stepId;
        Mode = mode;
        Back = back;
        LoadFromTask();

        // 任务集广播 → 仅重建时间线/步骤集合（RefreshCollections 不动标题/备注 TextBox，焦点保留，?22）；
        // 画布连线改父子、他纸删除/完成等改动由此即时反映到节点状态
        WeakReferenceMessenger.Default.Register<TasksChangedMessage>(this, (_, _) => RefreshCollections());
    }

    public enum DetailMode
    {
        TaskFields,
        Timeline,
        Chain,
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

    [ObservableProperty] private string _reminderKey = "none";

    [ObservableProperty] private int _customReminderAmount = 30;

    [ObservableProperty] private string _customReminderUnit = "分钟";

    [ObservableProperty] private string _recurrenceKey = "none";

    [ObservableProperty] private string _note = "";

    // ===== 集合 =====
    [ObservableProperty] private ObservableCollection<TimelineNodeViewModel> _timelineNodes = [];

    /// <summary>分步 DAG rail 连线（easytodo.md 任务4）：仅 Timeline 形态生成，Chain 形态恒空（不画 rail）。</summary>
    [ObservableProperty] private IReadOnlyList<TimelineEdge> _timelineEdges = [];

    [ObservableProperty] private ObservableCollection<TaskItemViewModel> _steps = [];

    public bool HasSteps => Steps.Count > 0;

    public bool IsStepMode => Mode == DetailMode.Step;

    public bool ShowStepsList => Mode == DetailMode.TaskFields && HasSteps;

    public bool ShowTimeline => Mode is DetailMode.Timeline or DetailMode.Chain;

    public bool ShowAddStep => Mode == DetailMode.Timeline;

    public bool ShowChainTail => Mode == DetailMode.Chain;

    public string TimelineNote => Mode == DetailMode.Chain
        ? "画布连线决定的先后顺序 · 点节点看它的详情"
        : "父任务在前，步骤按前置要求解锁 · 点实线圆圈=完成，虚线=后置 · 右键步骤可设前置";

    public DateTimeOffset? DueAt { get; private set; }

    public bool IsDone => Target?.Status == TaskStatus.Completed;

    /// <summary>当前目标是否已被删除（已删除纸重开时详情纸按划掉态还原，?19）。</summary>
    public bool IsDeleted => Target?.DeletedAt is not null;

    public string TimePartText
    {
        get => TimePart.ToString(@"hh\:mm");
        set
        {
            if (TimeSpan.TryParse(value, out var t)) TimePart = t;
        }
    }

    public Guid TargetId => Mode == DetailMode.Step ? StepId ?? TaskId : TaskId;

    // ===== 作文式字段回显（任务详情-设计文档 §4.2） =====
    public string TimeDisplay => DatePart is { } d
        ? $"{d.Month}月{d.Day}日 · {TimePart:hh\\:mm}"
        : "未定时";

    public string ReminderDisplay => ReminderKey switch
    {
        "ontime" => "准时提醒",
        "5m" => "提前 5 分钟",
        "1h" => "提前 1 小时",
        "1d" => "提前 1 天",
        "custom" => $"提前{CustomReminderAmount}{CustomReminderUnit}",
        _ => "不提醒",
    };

    public string RecurrenceDisplay => RecurrenceKey switch
    {
        "daily" => "每天",
        "weekly" => "每周",
        "monthly" => "每月",
        "yearly" => "每年",
        "workdays" => "只工作日",
        "holidays" => "只节假日",
        _ => "不重复",
    };

    public int NoteCount => Note.Count(c => !char.IsWhiteSpace(c));

    private TodoTask? Target => _service.All().FirstOrDefault(t => t.Id == TargetId);

    public void LoadFromTask()
    {
        var target = Target;
        if (target is null) return;
        _loading = true;

        HeaderTitle = Mode switch
        {
            DetailMode.Timeline => "时间线 · 分步",
            DetailMode.Chain => "时间线 · 顺序",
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
            ReminderMode.Custom when target.Reminder.CustomOffset == TimeSpan.FromDays(1) => "1d",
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

        _loading = false;
        RefreshCollections();
    }

    partial void OnTitleChanged(string value) { if (!_loading) ScheduleSave(); }

    partial void OnDatePartChanged(DateTime? value)
    {
        OnPropertyChanged(nameof(TimeDisplay));
        if (!_loading) ScheduleSave();
    }

    partial void OnTimePartChanged(TimeSpan value)
    {
        OnPropertyChanged(nameof(TimeDisplay));
        if (!_loading) ScheduleSave();
    }

    partial void OnReminderKeyChanged(string value)
    {
        OnPropertyChanged(nameof(ReminderDisplay));
        if (!_loading) ScheduleSave();
    }

    partial void OnCustomReminderAmountChanged(int value)
    {
        OnPropertyChanged(nameof(ReminderDisplay));
        if (!_loading) ScheduleSave();
    }

    partial void OnCustomReminderUnitChanged(string value)
    {
        OnPropertyChanged(nameof(ReminderDisplay));
        if (!_loading) ScheduleSave();
    }

    partial void OnRecurrenceKeyChanged(string value)
    {
        OnPropertyChanged(nameof(RecurrenceDisplay));
        if (!_loading) ScheduleSave();
    }

    partial void OnNoteChanged(string value)
    {
        OnPropertyChanged(nameof(NoteCount));
        if (!_loading) ScheduleSave();
    }

    partial void OnModeChanged(DetailMode value)
    {
        OnPropertyChanged(nameof(ShowTimeline));
        OnPropertyChanged(nameof(ShowAddStep));
        OnPropertyChanged(nameof(ShowChainTail));
        OnPropertyChanged(nameof(TimelineNote));
    }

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
                    "1d" => new ReminderRule(ReminderMode.Custom, TimeSpan.FromDays(1)),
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
                    ? new DateTimeOffset(date.Year, date.Month, date.Day, snapshot.TimePart.Hours, snapshot.TimePart.Minutes, 0, _clock.GetLocalNow().Offset)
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

    /// <summary>写盘后重建时间线与步骤集合。</summary>
    public void RefreshCollections()
    {
        var all = _service.All().Where(t => t.DeletedAt is null).ToList();
        var task = all.FirstOrDefault(t => t.Id == TaskId);
        if (task is null) return;

        // 步骤顺序改前置 DAG 拓扑序（easytodo.md 任务3/4）：前置全完成/无前置的浮前，层内按 UpdatedAt；
        // 无前置边时与旧 UpdatedAt 序完全一致
        var children = PrerequisiteGraph.TopologicalOrderChildren(task, all);
        Steps = [.. children.Select(c => new TaskItemViewModel(c))];
        OnPropertyChanged(nameof(HasSteps));
        OnPropertyChanged(nameof(ShowStepsList));
        OnPropertyChanged(nameof(TimelineNote));

        if (Mode == DetailMode.Chain)
        {
            TimelineEdges = [];
            OnPropertyChanged(nameof(TimelineEdges));
            TimelineNodes = [.. BuildChainNodes(all)];
        }
        else
            TimelineNodes = [.. BuildStepTimeline(task, all)];

        OnPropertyChanged(nameof(IsDone));
    }

    /// <summary>分步时间线（easytodo.md 任务4）：父在前，整棵子树按前置 DAG 拓扑展开；
    /// 实线圆圈=当前可做（父完成 + 前置全完成），虚线=后置（等 N 项 = 前置闭包 ∪ 父祖先链中未完成数）；
    /// rail 连线 = 树边 + 同级前置边。</summary>
    private IEnumerable<TimelineNodeViewModel> BuildStepTimeline(TodoTask task, List<TodoTask> all)
    {
        var edges = new List<TimelineEdge>();
        bool Hot(TodoTask t) => t.Status != TaskStatus.Completed;

        yield return new TimelineNodeViewModel(task.Id, task.Title,
            task.Status == TaskStatus.Completed ? "已完成" : $"解锁 {PrerequisiteGraph.UnlockableChildCount(task, all)} 项",
            task.Status == TaskStatus.Completed ? "done" : "free",
            task.Status == TaskStatus.Completed, task.Status != TaskStatus.Completed, 0, false, 0);

        var visited = new HashSet<Guid> { task.Id };
        foreach (var node in Walk(PrerequisiteGraph.TopologicalOrderChildren(task, all), task, 1)) yield return node;
        TimelineEdges = edges;
        OnPropertyChanged(nameof(TimelineEdges));
        yield break;

        IEnumerable<TimelineNodeViewModel> Walk(IReadOnlyList<TodoTask> siblings, TodoTask parent, int depth)
        {
            foreach (var c in siblings)
            {
                if (!visited.Add(c.Id)) continue;
                edges.Add(new TimelineEdge(parent.Id, c.Id, Hot(parent)));

                var done = c.Status == TaskStatus.Completed;
                var prereqOk = !PrerequisiteGraph.HasBlockingPrerequisites(all, c);
                var free = !done && prereqOk && parent.Status == TaskStatus.Completed;
                var wait = done ? 0 : Math.Max(1, PrerequisiteGraph.IncompletePrerequisiteCount(all, c.Id));
                yield return new TimelineNodeViewModel(c.Id, c.Title,
                    done ? "✓ 已完成" : free ? "↳ 可执行" : $"↩ 等 {wait} 项",
                    done ? "done" : free ? "free" : "wait",
                    done, free, depth * 14, false, wait);

                // 同级前置边（虚线圆圈的「被谁挡住」连线）
                foreach (var pre in c.PrerequisiteIds)
                {
                    var preTask = siblings.FirstOrDefault(s => s.Id == pre);
                    if (preTask is not null)
                        edges.Add(new TimelineEdge(pre, c.Id, Hot(preTask)));
                }

                foreach (var node2 in Walk(PrerequisiteGraph.TopologicalOrderChildren(c, all), c, depth + 1)) yield return node2;
            }
        }
    }

    /// <summary>顺序时间线：从当前任务上溯到根（≤50 步），再自根 DFS 先序；缩进 = depth × 14px。</summary>
    private IEnumerable<TimelineNodeViewModel> BuildChainNodes(List<TodoTask> all)
    {
        var byId = all.ToDictionary(t => t.Id);
        if (!byId.TryGetValue(TaskId, out var current)) yield break;

        var root = current;
        var guard = 0;
        while (root.ParentTaskId is { } pid && byId.TryGetValue(pid, out var parent) && guard++ < 50)
            root = parent;

        var visited = new HashSet<Guid>();
        var stack = new Stack<(TodoTask Node, int Depth)>();
        stack.Push((root, 0));

        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();
            if (!visited.Add(node.Id)) continue;

            var parent = node.ParentTaskId is { } pid && byId.TryGetValue(pid, out var p) ? p : null;
            var done = node.Status == TaskStatus.Completed;
            var free = !done && (parent is null || parent.Status == TaskStatus.Completed);
            string status;
            string tone;
            if (done)
            {
                status = "✓ 已完成";
                tone = "done";
            }
            else if (free)
            {
                status = "↳ 可执行";
                tone = "free";
            }
            else
            {
                status = $"↩ 等 · {parent!.Title}";
                tone = "wait";
            }

            yield return new TimelineNodeViewModel(node.Id, node.Title, status, tone,
                done, free, depth * 14, node.Id == TaskId);

            var children = all.Where(t => t.ParentTaskId == node.Id).OrderBy(t => t.UpdatedAt).ToList();
            for (var i = children.Count - 1; i >= 0; i--)
                stack.Push((children[i], depth + 1));
        }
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
        var parsed = NaturalTimeParser.Parse(rawTitle, _clock.GetLocalNow());
        await _service.AddAsync(parsed.CleanedText.Length > 0 ? parsed.CleanedText : rawTitle, parsed.Time, TaskId, TaskKind.Step);
    }

    // ===== 分步 DAG 节点操作（easytodo.md 任务3/4，写路径全部经 TodoService / INV-001） =====

    /// <summary>某节点的同级步骤（可作前置的候选，不含自身；无父 = 无同级）。</summary>
    public IReadOnlyList<TodoTask> SiblingStepsOf(Guid nodeId)
    {
        var all = _service.All().Where(t => t.DeletedAt is null).ToList();
        var node = all.FirstOrDefault(t => t.Id == nodeId);
        if (node?.ParentTaskId is not { } pid) return [];
        return all.Where(t => t.ParentTaskId == pid && t.Id != nodeId).ToList();
    }

    /// <summary>某节点当前的前置 id 集合。</summary>
    public IReadOnlyCollection<Guid> PrerequisitesOf(Guid nodeId)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == nodeId);
        return task?.PrerequisiteIds ?? (IReadOnlyCollection<Guid>)Array.Empty<Guid>();
    }

    /// <summary>虚线圆圈弹窗用：连同前置一起完成将完成多少项（前置闭包 ∪ 父祖先链 ∪ 自身 中仍 Active 的个数）。</summary>
    public int PrerequisiteClosureCount(Guid nodeId)
    {
        var all = _service.All().Where(t => t.DeletedAt is null).ToList();
        var ids = new HashSet<Guid>(PrerequisiteGraph.TransitivePrerequisites(all, nodeId));
        ids.UnionWith(PrerequisiteGraph.AncestorIds(all, nodeId));
        ids.Add(nodeId);
        return ids.Count(id => all.Any(t => t.Id == id && t.Status == TaskStatus.Active));
    }

    /// <summary>实线圆圈点击：完成该代办（已完成则标回未完成，与列表完成圆一致）。</summary>
    public async Task ToggleNodeAsync(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        if (task.Status == TaskStatus.Completed)
            await _service.UpdateAsync(id, t => t.Status = TaskStatus.Active);
        else
            await _service.CompleteAsync(id);
    }

    /// <summary>虚线圆圈「连同前置一起完成」：前置闭包 ∪ 父祖先链 ∪ 自身 批量完成（服务层单锁一次落盘广播）。</summary>
    public async Task<int> CompleteNodeWithPrerequisitesAsync(Guid id)
        => await _service.CompleteWithPrerequisitesAsync(id);

    /// <summary>右键菜单勾选/取消前置要求（服务层校验：同父兄弟、禁环；非法抛 InvalidOperationException）。</summary>
    public async Task ToggleStepPrerequisiteAsync(Guid stepId, Guid prereqId, bool add)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == stepId);
        if (task is null) return;
        var list = task.PrerequisiteIds.ToList();
        if (add && !list.Contains(prereqId)) list.Add(prereqId);
        if (!add) list.Remove(prereqId);
        await _service.SetPrerequisitesAsync(stepId, list);
    }

    private void CancelDebounce()
    {
        _debounce?.Cancel();
        _debounce = null;
    }
}
