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

/// <summary>时间线节点（2026-11-21 DAG 纸张改 git-graph 版式：行号 + 车道列）。</summary>
public sealed record TimelineNodeViewModel(
    Guid TargetId,
    string Label,
    string StatusText,
    string StatusTone,   // done / free / wait
    bool IsDone,
    bool IsFree,
    double Indent,
    bool IsCurrent,
    int WaitCount = 0,   // 等几项（虚线圆圈弹窗用；free/done 恒 0）
    int RowNo = 0,       // 行号（git-graph 大数字；1 起按展示顺序）
    int RailColumn = 0)  // 圆圈所在车道列（0=主干，1/2=副车道；线路布局失败回退时仅 0/1）
{
    /// <summary>圆圈在图道内的横向偏移（外圈 30px）：列 c 圆心 x = 18 + c×36（车道间距 36，RailLayout 列号）。</summary>
    public Thickness DotMargin => new(3 + RailColumn * 36, 0, 0, 0);

    /// <summary>已完成节点内芯圆点偏移（外圈 30px、内芯 7px，与圆心对齐）。</summary>
    public Thickness CoreMargin => new(14.5 + RailColumn * 36, 0, 0, 0);
}

/// <summary>分步 DAG 的边记录（easytodo.md 任务4）：From→To 树边或同级前置边；Hot = 起点未完成。</summary>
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

    /// <summary>git-graph 图道线路布局（2026-11-21 迁移 NextTodo rail.ts）：边 → 所走车道列；null = 布局失败
    /// （超车道上限 / 无边），视图回退现行车道驱动画法（RailColumn 仅 0/1）。ApplyRailLayout 填充。</summary>
    public IReadOnlyDictionary<(Guid From, Guid To), int>? RailEdgeLanes { get; private set; }

    /// <summary>本次布局占用的车道数（回退时恒 2）。</summary>
    public int RailLanes { get; private set; } = 2;

    /// <summary>图道区列宽（行模板 ColumnDefinition 绑定）：车道数 &gt; 2 时加宽行号/文字区右移。
    /// 列定义在行模板内（外层叠放 Grid 无列定义），只能走绑定不能代码直调。</summary>
    [ObservableProperty] private GridLength _railGridWidth = new(70);

    [ObservableProperty] private ObservableCollection<TaskItemViewModel> _steps = [];

    /// <summary>时间线为画布前置 DAG 平铺视图（2026-11-21，BuildDagTimeline）：提示文案与树形版式区分。</summary>
    [ObservableProperty] private bool _isDagTimeline;

    public bool HasSteps => Steps.Count > 0;

    public bool IsStepMode => Mode == DetailMode.Step;

    public bool ShowStepsList => Mode == DetailMode.TaskFields && HasSteps;

    public bool ShowTimeline => Mode is DetailMode.Timeline or DetailMode.Chain;

    public bool ShowAddStep => Mode == DetailMode.Timeline;

    public bool ShowChainTail => Mode == DetailMode.Chain;

    public string TimelineNote => Mode == DetailMode.Chain
        ? "画布连线决定的先后顺序 · 点节点看它的详情"
        : IsDagTimeline
            ? "前置就绪的先浮上来 · 点实线圆圈=完成，虚线=后置 · 右键步骤可设前置"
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
        // 无前置边时与旧 UpdatedAt 序完全一致。画布链子任务（Kind=Link）不走 Step 专属拓扑序（见 OrderedChildren）
        var children = OrderedChildren(task, all);
        Steps = [.. children.Select(c => new TaskItemViewModel(c))];
        OnPropertyChanged(nameof(HasSteps));
        OnPropertyChanged(nameof(ShowStepsList));

        // 画布前置 DAG（2026-11-21）：无树子任务但参与前置边 → 平铺 DAG 视图（BuildDagTimeline），
        // 提示文案随之切换（先设标志再通知，保证本次刷新即生效）
        var isDag = children.Count == 0
                    && (task.PrerequisiteIds.Count > 0 || all.Any(t => t.PrerequisiteIds.Contains(task.Id)));
        IsDagTimeline = isDag;
        OnPropertyChanged(nameof(TimelineNote));

        if (Mode == DetailMode.Chain)
        {
            TimelineEdges = [];
            OnPropertyChanged(nameof(TimelineEdges));
            TimelineNodes = [.. BuildChainNodes(all)];
        }
        else
            TimelineNodes = [.. isDag ? BuildDagTimeline(task, all) : BuildStepTimeline(task, all)];

        ApplyRailLayout();
        OnPropertyChanged(nameof(IsDone));
    }

    /// <summary>git-graph 图道车道布局（2026-11-21 迁移 NextTodo rail.ts，与行序解耦）：对行序 + TimelineEdges 跑
    /// 线路驱动分配（扇出/扇入共享车道，4 策略取交叉最少，最多 RailLayout.DefaultMaxLanes 条）。成功 → 节点列改按
    /// 布局（可到 2 列副车道）、RailEdgeLanes 供视图逐边画路径；失败（超上限 / 无边）→ 保留 builder 给出的近似列
    /// （树 lane‖i&gt;0 / DAG 层内 within&gt;0，仅 0/1 列）走回退画法。先写车道数据再换集合——TimelineNodes 的
    /// PropertyChanged 触发视图重画（Loaded 延迟一拍），读到的是终态。</summary>
    private void ApplyRailLayout()
    {
        RailEdgeLanes = null;
        RailLanes = 2;
        RailGridWidth = new(70);
        var ids = TimelineNodes.Select(n => n.TargetId).ToList();
        var edges = TimelineEdges.Select(e => (e.From, e.To)).ToList();
        var layout = RailLayout.Layout(ids, edges, RailLayout.DefaultMaxLanes);
        if (layout is null) return;
        RailEdgeLanes = layout.Lane;
        RailLanes = layout.Lanes;
        // 列宽 = 18 + (车道数-1)×36 + 18，与视图圆心公式 x = 18 + 列×36 同源（车道数 ≤ 2 时等价旧值 70±2）
        RailGridWidth = new(18 + (layout.Lanes - 1) * 36 + 18);
        TimelineNodes = [.. TimelineNodes.Select(n => n with { RailColumn = layout.Col.GetValueOrDefault(n.TargetId) })];
    }

    /// <summary>子任务有序列表：全部为 Kind=Step 时走前置 DAG 拓扑序（PrerequisiteGraph，INV-013 前置仅限 Step）；
    /// 含画布链子任务（Kind=Link，画布连线只写 ParentTaskId）退回 UpdatedAt 序——
    /// 否则 Link 子任务会被 Step 专属拓扑序过滤掉，时间线只剩根节点（2026-11-21 实测：画布建的 开会→回家→睡觉 只显示 开会）。</summary>
    private List<TodoTask> OrderedChildren(TodoTask parent, List<TodoTask> all)
    {
        var children = all.Where(t => t.ParentTaskId == parent.Id).ToList();
        if (children.Count > 0 && children.All(c => c.Kind == TaskKind.Step))
            return PrerequisiteGraph.TopologicalOrderChildren(parent, all).ToList();
        return children.OrderBy(t => t.UpdatedAt).ToList();
    }

    /// <summary>分步时间线（easytodo.md 任务4，git-graph 版式）：父在前，整棵子树按前置 DAG 拓扑展开；
    /// 实线圆圈=当前可做（父完成 + 前置全完成），虚线=后置（等 N 项 = 前置闭包 ∪ 父祖先链中未完成数）；
    /// 车道列给回退近似值（线路布局由 ApplyRailLayout 统一算）：父的第一个子步骤继承父车道（根即主干），
    /// 其余同级步骤走副车道，分支后代跟随所在车道。
    /// TimelineEdges 仍登记树边 + 同级前置边（数据面；线路布局驱动图道绘制）。</summary>
    private IEnumerable<TimelineNodeViewModel> BuildStepTimeline(TodoTask task, List<TodoTask> all)
    {
        var edges = new List<TimelineEdge>();
        bool Hot(TodoTask t) => t.Status != TaskStatus.Completed;
        var no = 0;

        yield return new TimelineNodeViewModel(task.Id, task.Title,
            task.Status == TaskStatus.Completed ? "已完成" : $"解锁 {PrerequisiteGraph.UnlockableChildCount(task, all)} 项",
            task.Status == TaskStatus.Completed ? "done" : "free",
            task.Status == TaskStatus.Completed, task.Status != TaskStatus.Completed, 0, false, 0, ++no, 0);

        var visited = new HashSet<Guid> { task.Id };
        foreach (var node in Walk(OrderedChildren(task, all), task, 1, false)) yield return node;
        TimelineEdges = edges;
        OnPropertyChanged(nameof(TimelineEdges));
        yield break;

        IEnumerable<TimelineNodeViewModel> Walk(IReadOnlyList<TodoTask> siblings, TodoTask parent, int depth, bool lane)
        {
            for (var i = 0; i < siblings.Count; i++)
            {
                var c = siblings[i];
                if (!visited.Add(c.Id)) continue;
                edges.Add(new TimelineEdge(parent.Id, c.Id, Hot(parent)));

                var done = c.Status == TaskStatus.Completed;
                var prereqOk = !PrerequisiteGraph.HasBlockingPrerequisites(all, c);
                var free = !done && prereqOk && parent.Status == TaskStatus.Completed;
                var wait = done ? 0 : Math.Max(1, PrerequisiteGraph.IncompletePrerequisiteCount(all, c.Id));
                var onLane = lane || i > 0;
                yield return new TimelineNodeViewModel(c.Id, c.Title,
                    done ? "已完成" : free ? "可执行" : $"等 {wait} 项",  // 参考版式状态行无箭头装饰，肘形连接符由模板画
                    done ? "done" : free ? "free" : "wait",
                    done, free, depth * 14, false, wait, ++no, onLane ? 1 : 0);

                // 同级前置边（虚线圆圈的「被谁挡住」连线）
                foreach (var pre in c.PrerequisiteIds)
                {
                    var preTask = siblings.FirstOrDefault(s => s.Id == pre);
                    if (preTask is not null)
                        edges.Add(new TimelineEdge(pre, c.Id, Hot(preTask)));
                }

                foreach (var node2 in Walk(OrderedChildren(c, all), c, depth + 1, onLane)) yield return node2;
            }
        }
    }

    /// <summary>画布前置 DAG 平铺时间线（2026-11-21）：无树子任务、但参与前置边的任务（全局画布 DAG）。
    /// 有后置 → 下游视图：自身 + 传递后置（沿前置边反向收集）；无后置但有前置 → 上游视图：前置闭包（源在前），
    /// 自身殿后。两组节点统一按「前置就绪 Kahn 分层、层内 UpdatedAt」排列（环兜底收敛，与 TopologicalOrderChildren 同精神），
    /// 车道列给回退近似值（线路布局由 ApplyRailLayout 统一算）：每层首个节点走主干，其余副车道。
    /// TimelineEdges 登记集合内的前置边（数据面，线路布局驱动图道绘制）。</summary>
    private IEnumerable<TimelineNodeViewModel> BuildDagTimeline(TodoTask task, List<TodoTask> all)
    {
        var edges = new List<TimelineEdge>();
        bool Hot(TodoTask t) => t.Status != TaskStatus.Completed;

        var set = new List<TodoTask>();
        var downstream = PrerequisiteGraph.TransitiveDependents(all, task.Id)
            .Select(id => all.FirstOrDefault(t => t.Id == id)).Where(t => t is not null).Select(t => t!).ToList();
        if (downstream.Count > 0)
            set = [task, .. downstream];
        else
        {
            var closure = PrerequisiteGraph.TransitivePrerequisites(all, task.Id);
            set = [.. closure.Select(id => all.FirstOrDefault(t => t.Id == id)).Where(t => t is not null).Select(t => t!), task];
        }

        var layers = PrerequisiteGraph.LayerTopologicalOrder(set);
        var setIds = set.Select(t => t.Id).ToHashSet();
        foreach (var v in layers.SelectMany(l => l))
            foreach (var pid in v.PrerequisiteIds)
            {
                if (!setIds.Contains(pid)) continue;
                var pre = all.First(t => t.Id == pid);
                edges.Add(new TimelineEdge(pid, v.Id, Hot(pre)));
            }
        TimelineEdges = edges;
        OnPropertyChanged(nameof(TimelineEdges));

        // 车道列：每层首个节点走主干、其余副车道（回退近似；ApplyRailLayout 成功时按线路布局覆盖）
        var no = 0;
        foreach (var layer in layers)
        {
            var within = 0;
            foreach (var n in layer)
            {
                var done = n.Status == TaskStatus.Completed;
                var prereqOk = !PrerequisiteGraph.HasBlockingPrerequisites(all, n);
                var free = !done && prereqOk;
                var wait = done ? 0 : Math.Max(1, PrerequisiteGraph.IncompletePrerequisiteCount(all, n.Id));
                yield return new TimelineNodeViewModel(n.Id, n.Title,
                    done ? "已完成" : free ? "可执行" : $"等 {wait} 项",
                    done ? "done" : free ? "free" : "wait",
                    done, free, 0, false, wait, ++no, within > 0 ? 1 : 0);
                within++;
            }
        }
        yield break;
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
        var no = 0;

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
                status = "已完成";
                tone = "done";
            }
            else if (free)
            {
                status = "可执行";
                tone = "free";
            }
            else
            {
                status = $"等 · {parent!.Title}";
                tone = "wait";
            }

            yield return new TimelineNodeViewModel(node.Id, node.Title, status, tone,
                done, free, depth * 14, node.Id == TaskId, 0, ++no, 0);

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
