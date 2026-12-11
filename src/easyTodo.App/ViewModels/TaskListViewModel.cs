using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using easyTodo.Core.Scheduling;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using easyTodo.Core.TimeParsing;
using easyTodo.Core.Sync;
using easyTodo.Sync.Contracts;

namespace easyTodo.App.ViewModels;

/// <summary>
/// 纸堆主界面 ViewModel（对应交互模型 store + renderAll）。
/// 顺序语义（设计文档 §6.1）：画布连线 = 先后顺序；列表只展示前置已完成的活动任务。
/// </summary>
public partial class TaskListViewModel : ObservableObject
{
    private readonly TodoService _service;
    private readonly TimeProvider _clock;

    public TaskListViewModel(TodoService service, TimeProvider? clock = null)
    {
        _service = service;
        _clock = clock ?? TimeProvider.System;
        WeakReferenceMessenger.Default.Register<TasksChangedMessage>(this, (_, _) =>
        {
            RunOnUi(() => Refresh(dataChanged: true));
        });
        Refresh();
    }

    /// <summary>后台线程（详情纸防抖保存、同步回拉）也会广播任务变化；触摸 WPF 集合前必须切回 UI 线程。</summary>
    private static void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    // ===== 纸张视图 =====
    [ObservableProperty] private SheetViewId _currentView = SheetViewId.Today;

    public ObservableCollection<TaskItemViewModel> Items { get; } = [];

    /// <summary>今天/近7天纸顶部「逾期」分类：未完成且已过展示时间（不再把时间芯片染红）。</summary>
    public ObservableCollection<TaskItemViewModel> OverdueItems { get; } = [];

    /// <summary>纸堆预览计数（viewId → count，按顺序过滤后的可见数）。</summary>
    public IReadOnlyDictionary<SheetViewId, int> PreviewCounts { get; private set; } =
        new Dictionary<SheetViewId, int>();

    /// <summary>今天视图中归属今天的已完成条目（「已完成」分组：未定时/今天到期/未来提前完成）。</summary>
    public ObservableCollection<TaskItemViewModel> CompletedItems { get; } = [];

    // ===== 详情纸 =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailOpen))]
    private DetailViewModel? _detail;

    public bool DetailOpen => Detail is not null;

    // ===== 当日纸（日历选中日） =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DayOpen))]
    private DateTime? _dayDate;

    public bool DayOpen => DayDate is not null;

    public void OpenDay(DateTime date) => DayDate = date;

    public void CloseDay() => DayDate = null;

    // ===== 撤销纸条 =====
    [ObservableProperty] private string? _snackText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SnackVisible))]
    private bool _snackHidden = true;

    public bool SnackVisible => !SnackHidden;

    // ===== 同步状态（设计文档 §8.5） =====
    [ObservableProperty] private bool _syncBusy;

    [ObservableProperty] private string _syncText = "等待同步";
    private DateTimeOffset? _lastSyncedAt;

    // ===== 布局联动 =====
    public event Action? LayoutInvalidated;

    public event Action? ListRefreshed;

    /// <summary>数据版本号：真正有数据变化（TasksChangedMessage）时递增；仅切视图（SwitchView）不递增。
    /// MainWindow 的纸面控件树按 (视图, 版本) 缓存复用——切纸零重建（2026-11-19 内存优化）。</summary>
    public int DataVersion { get; private set; }

    public void UpdateSyncStatus(SyncStatus status)
    {
        var dispatcher = Application.Current?.Dispatcher;
        void Apply()
        {
            if (status.LastSyncedAt is { } lastSyncedAt) _lastSyncedAt = lastSyncedAt;
            SyncBusy = status.Phase is SyncPhase.Connecting or SyncPhase.Syncing;
            SyncText = SyncStatusText.Format(status.Phase, _lastSyncedAt);
        }
        if (dispatcher is null) Apply();
        else dispatcher.BeginInvoke(Apply);
    }

    // ===== 视图数据 =====
    public void Refresh(bool dataChanged = true)
    {
        var now = _clock.GetLocalNow();
        var all = _service.All().Where(t => t.DeletedAt is null).ToList();
        var byId = all.ToDictionary(t => t.Id);

        var (filter, trash) = CurrentView switch
        {
            SheetViewId.Today => (TaskViewFilter.Today, false),
            SheetViewId.Tomorrow => (TaskViewFilter.Tomorrow, false),
            SheetViewId.Week => (TaskViewFilter.Next7Days, false),
            SheetViewId.Undated => (TaskViewFilter.Undated, false),
            SheetViewId.Trash => (TaskViewFilter.Deleted, true),
            _ => ((TaskViewFilter?)null, false),
        };

        Items.Clear();
        CompletedItems.Clear();
        OverdueItems.Clear();

        if (filter is { } f)
        {
            var tasks = _service.Query(f).ToList();
            var frontView = CurrentView is SheetViewId.Today or SheetViewId.Tomorrow or SheetViewId.Week or SheetViewId.Undated;
            var dayView = CurrentView is SheetViewId.Today or SheetViewId.Tomorrow or SheetViewId.Week;
            List<(TodoTask Task, DateTimeOffset? EffDue)> rows;

            if (dayView)
            {
                // 直接行：Query 命中的任务按记录 DueAt 归位
                rows = [.. tasks.Select(t => (t, t.DueAt))];

                // 重复任务未来虚拟展开（2026-11-22 用户口径「正常情况需要显示」）：每天/每周/每月/每年…的待办
                // 不再只挂在记录 DueAt 那一天——明天纸/近7天未来日按 RecurrenceCalculator.OccursOn 逐规则展开
                // 实例行（与当日纸/日历落格同一判定，纯视图层不落库不改数据；滚动模型从当前实例向后展开）。
                // 展开行与直接行互斥：OccursOn 只认发生日 > 记录日，记录日当天由直接行承担；同任务可在不同日各占一行。
                var days = CurrentView == SheetViewId.Week
                    ? Enumerable.Range(0, 7).Select(i => now.LocalDateTime.Date.AddDays(i)).ToList()
                    : [now.LocalDateTime.Date.AddDays(CurrentView == SheetViewId.Tomorrow ? 1 : 0)];
                foreach (var t in all)
                {
                    if (t.Status != TaskStatus.Active || t.Recurrence == RecurrenceRule.None) continue;
                    var baseDue = t.StartAt ?? t.DueAt;
                    if (baseDue is not { } baseAt) continue;
                    var baseDate = baseAt.LocalDateTime.Date;
                    foreach (var day in days)
                    {
                        if (day <= baseDate) continue;
                        if (!RecurrenceCalculator.OccursOn(baseAt, t.Recurrence, DateOnly.FromDateTime(day), _service.Calendar))
                            continue;
                        var local = baseAt.LocalDateTime;
                        var occurrence = new DateTime(day.Year, day.Month, day.Day, local.Hour, local.Minute, 0, DateTimeKind.Unspecified);
                        rows.Add((t, new DateTimeOffset(occurrence, TimeZoneInfo.Local.GetUtcOffset(occurrence))));
                    }
                }
            }
            else
            {
                rows = [.. tasks.Select(t => (t, t.DueAt))];
            }

            // 前台过滤（已完成行放行）；列表按展示时间从早到晚（虚拟实例按发生日时间参与排序）；无时间的保持原次序
            var orderedRows = (frontView
                    ? rows.Where(r => r.Task.Status == TaskStatus.Completed || IsFront(r.Task, byId))
                    : rows)
                .ToList();
            if (dayView)
                orderedRows = orderedRows
                    .OrderBy(r => r.Task.Status) // 活动任务在前（今天纸已完成组随后单独拆出）
                    .ThenBy(r => r.EffDue ?? DateTimeOffset.MaxValue)
                    .ThenBy(r => r.Task.UpdatedAt)
                    .ToList();
            if (CurrentView == SheetViewId.Undated)
                // 未定时纸：父子分步组只保留当前步骤（与当日纸/日历同口径）
                orderedRows = StepCurrentSelector
                    .CollapseToCurrentSteps(orderedRows.Select(r => r.Task).ToList(), all)
                    .Select(t => (t, t.DueAt))
                    .ToList();

            foreach (var (t, eff) in orderedRows)
            {
                var children = all.Where(c => c.ParentTaskId == t.Id).ToList();
                // 分步序号（2026-11-22，实测两轮校准）：族内成员行显示「当前序号/总数」，序与时间线行序同源。
                // ① 父子树步骤（历史「加步骤」数据）：族=同父兄弟，序=TopologicalOrderChildren（前置就绪分层、层内 UpdatedAt）；
                // ② 画布前置链分步任务（现主形态，链成员全为顶层任务）：族=前置连通闭包（双向），
                //    序=LayerTopologicalOrder 展开序（层内 UpdatedAt）——链首也编 1/N（N=整条链，含被门控隐藏的成员）
                int stepIndex = 0, stepCount = 0;
                if (t.Kind == TaskKind.Step && t.ParentTaskId is { } pid && byId.TryGetValue(pid, out var stepParent))
                {
                    var seq = PrerequisiteGraph.TopologicalOrderChildren(stepParent, all).ToList();
                    stepCount = seq.Count;
                    stepIndex = seq.FindIndex(s => s.Id == t.Id) + 1;
                    if (stepIndex == 0) { stepIndex = 0; stepCount = 0; }
                }
                else if (t.ParentTaskId is null &&
                         (t.PrerequisiteIds.Count > 0 || all.Any(x => x.PrerequisiteIds.Contains(t.Id))))
                {
                    var flat = PrerequisiteGraph.LayerTopologicalOrder(PrereqComponent(all, t.Id))
                        .SelectMany(l => l).ToList();
                    stepCount = flat.Count;
                    stepIndex = flat.FindIndex(s => s.Id == t.Id) + 1;
                }
                var vm = new TaskItemViewModel(
                    t,
                    stepTotal: children.Count,
                    stepDone: children.Count(c => c.Status == TaskStatus.Completed),
                    hasParent: t.ParentTaskId is not null,
                    stepIndex: stepIndex,
                    stepCount: stepCount,
                    dueOverride: dayView ? eff : null)
                { ShowRestore = trash };
                if (CurrentView == SheetViewId.Week && eff is { } weekDue)
                    vm.WeekGroup = GroupLabel(weekDue, now); // 虚拟展开实例按发生日分组（同任务多行各有组标签）
                vm.RefreshChips(now, _service.DeviceId);
                // 逾期分类（2026-12-11）：今天/近7天纸里已过展示时间的活动任务移到顶部「逾期」组
                if (dayView && OverdueGroupPolicy.Belongs(vm.EffectiveDue, t.Status, deleted: false, now))
                    OverdueItems.Add(vm);
                else
                    Items.Add(vm);
            }
        }

        if (CurrentView == SheetViewId.Today)
        {
            for (var i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i].Task.Status == TaskStatus.Completed)
                {
                    CompletedItems.Insert(0, Items[i]);
                    Items.RemoveAt(i);
                }
            }
        }

        OnPropertyChanged(nameof(Items));

        var front = all.Where(t => IsFront(t, byId)).ToList();
        // 重复任务未来虚拟展开的可见实例数（与列表行同一 OccursOn 判定；直接命中日不算——OccursOn 只认记录日之后）
        int Virtual(DateTimeOffset day) => front.Count(t =>
            t.Status == TaskStatus.Active && t.Recurrence != RecurrenceRule.None && t.DueAt is { } d &&
            RecurrenceCalculator.OccursOn(t.StartAt ?? d, t.Recurrence, DateOnly.FromDateTime(day.LocalDateTime.Date), _service.Calendar));
        PreviewCounts = new Dictionary<SheetViewId, int>
        {
            [SheetViewId.Today] = front.Count(t => t.Status == TaskStatus.Active && t.DueAt is { } td && SameDay(td, now)) + Virtual(now)
                + all.Count(t => t.Status == TaskStatus.Completed && (t.DueAt is null || t.DueAt.Value.LocalDateTime.Date >= now.LocalDateTime.Date)),
            [SheetViewId.Tomorrow] = front.Count(t => t.Status == TaskStatus.Active && t.DueAt is { } d && SameDay(d, now.AddDays(1))) + Virtual(now.AddDays(1)),
            [SheetViewId.Week] = front.Count(t => t.Status == TaskStatus.Active && t.DueAt is { } d && InRange(d, now, now.AddDays(7)))
                + Enumerable.Range(0, 7).Sum(i => Virtual(now.AddDays(i))),
            [SheetViewId.Calendar] = all.Count(t => t.DueAt is not null),
            [SheetViewId.Canvas] = 0,
            [SheetViewId.Undated] = StepCurrentSelector.CollapseToCurrentSteps(
                front.Where(t => t.Status == TaskStatus.Active && t.DueAt is null).ToList(), all).Count,
            [SheetViewId.Trash] = _service.Query(TaskViewFilter.Deleted).Count,
        };
        OnPropertyChanged(nameof(PreviewCounts));
        if (dataChanged) DataVersion++;
        ListRefreshed?.Invoke();
    }

    private static bool IsFront(TodoTask t, Dictionary<Guid, TodoTask> byId)
    {
        // 前置门控（2026-11-21 画布 DAG，分步语义）：直接前置存在且未完成 → 暂不出现，完成前置后自动出现
        //（2026-11-22 起不再展示尾部 chainhide 提示，分步序号由行内「i/N」芯片承担）；已完成任务由调用方先行放行
        if (PrerequisiteGraph.HasBlockingPrerequisites(byId, t)) return false;

        if (t.ParentTaskId is not { } pid) return true;
        if (t.Kind == TaskKind.Step) return true; // 分步步骤正常出现在列表（TD-4 拆分）
        if (!byId.TryGetValue(pid, out var parent) || parent.DeletedAt is not null) return true;
        return parent.Status == TaskStatus.Completed;
    }

    /// <summary>前置连通闭包（双向，2026-11-22 分步序号用）：收分步家族（与 CanvasViewModel.StepFamilyIds /
    /// DetailViewModel DAG 时间线同一口径，实现下沉 Core PrerequisiteGraph.ConnectedComponent）。
    /// 同步按记录级 LWW 合并，可能拉回「引用了已删除前置」的记录；缺失节点直接跳过，不能让列表刷新崩溃。</summary>
    private static List<TodoTask> PrereqComponent(List<TodoTask> all, Guid id)
    {
        var byId = all.ToDictionary(t => t.Id);
        return PrerequisiteGraph.ConnectedComponent(all, id)
            .Where(byId.ContainsKey)
            .Select(g => byId[g])
            .ToList();
    }

    private static bool SameDay(DateTimeOffset a, DateTimeOffset b) => a.LocalDateTime.Date == b.LocalDateTime.Date;

    private static bool InRange(DateTimeOffset t, DateTimeOffset start, DateTimeOffset end)
    {
        var d = t.LocalDateTime.Date;
        return d >= start.LocalDateTime.Date && d < end.LocalDateTime.Date;
    }

    public event EventHandler? ViewSwitched;

    public void SwitchView(SheetViewId id)
    {
        if (CurrentView == id) return;
        CurrentView = id;
        Detail = null;
        DayDate = null;
        ViewSwitched?.Invoke(this, EventArgs.Empty);
        Refresh(dataChanged: false); // 切视图：数据没变，UI 控件树可复用缓存（DataVersion 不动）
        LayoutInvalidated?.Invoke();
    }

    public void CycleView(int delta)
    {
        var ids = Enum.GetValues<SheetViewId>();
        var i = (Array.IndexOf(ids, CurrentView) + delta + ids.Length) % ids.Length;
        SwitchView(ids[i]);
    }

    // ===== 建任务 =====
    /// <summary>记下越界（easytodo.md 任务7）：新建待办的截止时间不在当前纸显示范围时通知主窗
    /// 放「小纸条飞向目标纸张」动画，并让撤销纸条说明去向；参数 =（目标纸, 任务标题）。</summary>
    public event Action<SheetViewId, string>? TaskAddedOutOfRange;

    public async Task AddFromDraftAsync(NewTaskDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Title)) return;
        var parsedTitle = NaturalTimeParser.Parse(draft.Title, _clock.GetLocalNow());
        var title = parsedTitle.CleanedText.Length > 0 ? parsedTitle.CleanedText : draft.Title.Trim();
        var task = await _service.AddAsync(title, draft.DueAt, note: draft.Details);
        await _service.UpdateAsync(task.Id, t =>
        {
            t.Reminder = draft.Reminder;
            t.Recurrence = draft.Recurrence;
        });

        var now = _clock.GetLocalNow();
        if (!VisibleOnCurrentPaper(draft.DueAt, now))
            TaskAddedOutOfRange?.Invoke(ViewForDue(draft.DueAt, now), title);
    }

    /// <summary>新待办的截止时间是否落在当前纸的显示范围内（四张可建任务的列表纸）。</summary>
    private bool VisibleOnCurrentPaper(DateTimeOffset? due, DateTimeOffset now) => CurrentView switch
    {
        SheetViewId.Today => due is { } d && SameDay(d, now),
        SheetViewId.Tomorrow => due is { } d && SameDay(d, now.AddDays(1)),
        SheetViewId.Week => due is { } d && InRange(d, now, now.AddDays(7)),
        SheetViewId.Undated => due is null,
        _ => true,
    };

    /// <summary>按截止时间推导归属纸张：今天/明天/近7天；超出近7天 → 日历；无时间 → 未定时。
    /// 公开给主窗：搜索结果分组与「记下越界」动画的目标纸推导共用。</summary>
    public SheetViewId ViewForDue(DateTimeOffset? due, DateTimeOffset now) => due switch
    {
        null => SheetViewId.Undated,
        { } d when SameDay(d, now) => SheetViewId.Today,
        { } d when SameDay(d, now.AddDays(1)) => SheetViewId.Tomorrow,
        { } d when d.LocalDateTime.Date > now.LocalDateTime.Date
                   && d.LocalDateTime.Date < now.AddDays(7).LocalDateTime.Date => SheetViewId.Week,
        _ => SheetViewId.Calendar,
    };

    // ===== 条目操作 =====
    public async Task ToggleAsync(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        if (task.Status == TaskStatus.Completed)
            await _service.UpdateAsync(id, t => t.Status = TaskStatus.Active);
        else
            await _service.CompleteAsync(id);
    }

    /// <summary>列表删除前统计传递后置数量（已删除任务不计）。</summary>
    public int DependentCount(Guid id) => PrerequisiteGraph.TransitiveDependents(_service.All(), id).Count;

    public async Task<IReadOnlyList<Guid>> DeleteAsync(Guid id, bool includeDependents = false)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return [];
        var deletedIds = await _service.DeleteAsync(id, includeDependents);
        ShowSnack(includeDependents ? $"已删除「{task.Title}」及其后置待办" : $"已删除「{task.Title}」");
        if (Detail is { } d && d.TaskId == id) Detail = null;
        return deletedIds;
    }

    public async Task RestoreAsync(Guid id)
    {
        await _service.RestoreAsync(id);
        ShowSnack("已恢复");
    }

    /// <summary>一次撤销整批墓碑（列表连同后置删除时用）：逐条恢复后只提示一次。</summary>
    public async Task RestoreAsync(IReadOnlyList<Guid> ids)
    {
        foreach (var id in ids)
            await _service.RestoreAsync(id);
        ShowSnack("已恢复");
    }

    /// <summary>清空已删除纸：复用墓碑清理（保留期 0 = 立即清理全部墓碑），物理删除仅走同步清理通道。</summary>
    public async Task ClearDeletedAsync()
    {
        var removed = await _service.PruneTombstonesAsync(TimeSpan.Zero);
        ShowSnack(removed > 0 ? $"已清空 {removed} 项已删除任务" : "已删除纸已经是空的");
    }

    /// <summary>「仅删除当前这一条」重复实例：跳过本次推进到下一次；服务层推导不出下一次时
    /// 回退为整条删除（其内部已弹「已删除」纸条）并返回 false。</summary>
    public async Task<bool> SkipOccurrenceAsync(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return false;
        var ok = await _service.SkipOccurrenceAsync(id);
        if (!ok)
        {
            await DeleteAsync(id);
            return false;
        }
        var next = _service.All().FirstOrDefault(t => t.Id == id);
        ShowSnack(next?.DueAt is { } due ? $"已删除本次，下次：{due.LocalDateTime:M/d HH:mm}" : "已删除本次");
        return true;
    }

    /// <summary>「删除未来所有的待办」：保留当前一条，终止重复（Recurrence = None）。</summary>
    public async Task StopRecurrenceAsync(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        await _service.StopRecurrenceAsync(id);
        ShowSnack("已停止重复，当前一条保留");
    }

    /// <summary>
    /// 某日（自然日）当日纸/日历落格的任务：该日到期的任务；
    /// 未来日不含已完成（提前完成的归属今天）；今天另含归属今天的已完成（未定时/未来到期）。
    /// 分步任务只保留当前可做步骤：前置链按 IsFront 门控，父子 Step 组折叠为当前步骤。
    /// 重复任务：当前实例由 DueAt 直接匹配；之后的未来日期按规则虚拟展开。
    /// </summary>
    public IReadOnlyList<TodoTask> TasksDueOn(DateTime date)
    {
        var now = _clock.GetLocalNow();
        var today = now.LocalDateTime.Date;
        var target = DateOnly.FromDateTime(date);
        var all = _service.All().Where(t => t.DeletedAt is null).ToList();
        var byId = all.ToDictionary(t => t.Id);
        var due = all
            .Where(t =>
                (t.DueAt is { } d && d.LocalDateTime.Date == date &&
                 !(t.Status == TaskStatus.Completed && date > today)) ||
                (date == today && t.Status == TaskStatus.Completed &&
                 (t.DueAt is null || t.DueAt.Value.LocalDateTime.Date > today)) ||
                (t.Status == TaskStatus.Active && t.Recurrence != RecurrenceRule.None &&
                 t.DueAt is { } dueAt && dueAt.LocalDateTime.Date < date &&
                 RecurrenceCalculator.OccursOn(t.StartAt ?? dueAt, t.Recurrence, target, _service.Calendar)))
            .ToList();

        var foldedParents = due
            .Where(t => StepCurrentSelector.Current(t, all) is not null)
            .Select(t => t.Id)
            .ToHashSet();
        var rows = new List<TodoTask>(due.Count);
        foreach (var task in due)
        {
            if (task.Kind == TaskKind.Step && task.ParentTaskId is { } parentId && foldedParents.Contains(parentId))
                continue;

            if (foldedParents.Contains(task.Id))
            {
                if (task.Status == TaskStatus.Active && !IsFront(task, byId)) continue;
                if (StepCurrentSelector.Current(task, all) is { } current)
                    rows.Add(current.Step);
                continue;
            }

            if (task.Status == TaskStatus.Active && !IsFront(task, byId)) continue;
            rows.Add(task);
        }

        return rows
            .OrderBy(t => t.Status)
            .ThenBy(t => t.DueAt ?? DateTimeOffset.MaxValue)
            .ToList();
    }

    public void ShowSnackManual(string text) => ShowSnack(text);

    private CancellationTokenSource? _snackCts;

    private void ShowSnack(string text)
    {
        _snackCts?.Cancel();
        var cts = new CancellationTokenSource();
        _snackCts = cts;
        var dispatcher = Application.Current?.Dispatcher;
        void Show()
        {
            SnackText = text;
            SnackHidden = false;
        }
        if (dispatcher is null) Show();
        else dispatcher.BeginInvoke(Show);

        _ = Task.Delay(4200, cts.Token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            void Hide() => SnackHidden = true;
            if (dispatcher is null) Hide();
            else dispatcher.BeginInvoke(Hide);
        }, TaskScheduler.Default);
    }

    // ===== 详情 =====
    /// <summary>打开详情纸。<paramref name="fieldsOnly"/> = 画布卡片点击（直接看任务详情，
    /// 不路由到时间线/画布背纸——2026-11-22 用户口径）。</summary>
    public void OpenDetail(Guid id, bool fieldsOnly = false)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null || task.DeletedAt is not null) return;

        var all = _service.All().Where(t => t.DeletedAt is null).ToList();
        var children = all.Where(t => t.ParentTaskId == id).ToList();
        var dependents = all.Count(t => t.PrerequisiteIds.Contains(id));
        // TD-4：画布链叶子 → 顺序视图；分步步骤叶子 → 普通详情（其顺序在父任务时间线里看）。
        // 2026-11-21 画布前置 DAG：无树关系但参与前置边（有后置 / 顶层带前置）→ 时间线（DAG 平铺视图，BuildDagTimeline）
        var mode = fieldsOnly
            ? DetailViewModel.DetailMode.TaskFields
            : children.Count > 0
            ? DetailViewModel.DetailMode.Timeline
            : task.ParentTaskId is not null && task.Kind == TaskKind.Link
                ? DetailViewModel.DetailMode.Chain
                : dependents > 0 || (task.PrerequisiteIds.Count > 0 && task.ParentTaskId is null)
                    ? DetailViewModel.DetailMode.Timeline
                    : DetailViewModel.DetailMode.TaskFields;

        Detail = new DetailViewModel(_service, id, mode);
        Detail.RefreshCollections();
        Refresh();
        LayoutInvalidated?.Invoke();
    }

    public void OpenStepDetail(DetailViewModel current, Guid parentId, Guid stepId)
    {
        Detail = new DetailViewModel(_service, parentId, DetailViewModel.DetailMode.Step, stepId, back: current);
        Refresh();
        LayoutInvalidated?.Invoke();
    }

    public void OpenNodeDetail(DetailViewModel current, Guid targetId)
    {
        if (current.Mode == DetailViewModel.DetailMode.Timeline && targetId != current.TaskId)
        {
            OpenStepDetail(current, current.TaskId, targetId);
            return;
        }
        Detail = new DetailViewModel(_service, targetId, DetailViewModel.DetailMode.TaskFields, back: current);
        Detail.RefreshCollections();
        Refresh();
        LayoutInvalidated?.Invoke();
    }

    public void DetailBack()
    {
        Detail = Detail?.Back;
        Detail?.RefreshCollections();
        Refresh();
        LayoutInvalidated?.Invoke();
    }

    /// <summary>收回节点详情纸，回到返回栈根（时间线/链）。</summary>
    public void CloseNodeDetail()
    {
        if (Detail is null || Detail.Back is null) return;
        var root = Detail;
        while (root.Back is { } back) root = back;
        Detail = root;
        root.RefreshCollections();
        Refresh();
        LayoutInvalidated?.Invoke();
    }

    public IReadOnlyList<TodoTask> AllTasks() =>
        _service.All().Where(t => t.DeletedAt is null).ToList();

    public void CloseDetail()
    {
        Detail = null;
        Refresh();
        LayoutInvalidated?.Invoke();
    }

    private static string GroupLabel(DateTimeOffset due, DateTimeOffset now)
    {
        if (due.LocalDateTime.Date == now.LocalDateTime.Date) return "今天";
        if (due.LocalDateTime.Date == now.LocalDateTime.Date.AddDays(1)) return "明天";
        var local = due.LocalDateTime;
        var wd = local.DayOfWeek switch
        {
            DayOfWeek.Sunday => "日",
            DayOfWeek.Monday => "一",
            DayOfWeek.Tuesday => "二",
            DayOfWeek.Wednesday => "三",
            DayOfWeek.Thursday => "四",
            DayOfWeek.Friday => "五",
            _ => "六",
        };
        return $"{local.Month}/{local.Day} 周{wd}";
    }
}
