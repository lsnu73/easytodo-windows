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
            Refresh(dataChanged: true);
            PulseSync();
        });
        Refresh();
    }

    // ===== 纸张视图 =====
    [ObservableProperty] private SheetViewId _currentView = SheetViewId.Today;

    public ObservableCollection<TaskItemViewModel> Items { get; } = [];

    /// <summary>纸堆预览计数（viewId → count，按顺序过滤后的可见数）。</summary>
    public IReadOnlyDictionary<SheetViewId, int> PreviewCounts { get; private set; } =
        new Dictionary<SheetViewId, int>();

    /// <summary>近 7 天视图按日期分组键（任务 Id → 组标题）。</summary>
    public IReadOnlyDictionary<Guid, string> WeekGroups { get; private set; } = new Dictionary<Guid, string>();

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

    [ObservableProperty] private string _syncText = "同步模型 · 已同步 " + DateTime.Now.ToString("HH:mm");

    // ===== 布局联动 =====
    public event Action? LayoutInvalidated;

    public event Action? ListRefreshed;

    /// <summary>数据版本号：真正有数据变化（TasksChangedMessage）时递增；仅切视图（SwitchView）不递增。
    /// MainWindow 的纸面控件树按 (视图, 版本) 缓存复用——切纸零重建（2026-11-19 内存优化）。</summary>
    public int DataVersion { get; private set; }

    private void PulseSync()
    {
        var dispatcher = Application.Current?.Dispatcher;
        void Busy()
        {
            SyncBusy = true;
            SyncText = "同步中…";
        }
        if (dispatcher is null) Busy();
        else dispatcher.BeginInvoke(Busy);

        _ = Task.Delay(600).ContinueWith(_ =>
        {
            void Idle()
            {
                SyncBusy = false;
                SyncText = "同步模型 · 已同步 " + DateTime.Now.ToString("HH:mm");
            }
            if (dispatcher is null) Idle();
            else dispatcher.BeginInvoke(Idle);
        });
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
        var weekGroups = new Dictionary<Guid, string>();

        if (filter is { } f)
        {
            var tasks = _service.Query(f).ToList();
            var frontView = CurrentView is SheetViewId.Today or SheetViewId.Tomorrow or SheetViewId.Week or SheetViewId.Undated;
            var ordered = frontView
                ? tasks.Where(t => t.Status == TaskStatus.Completed || IsFront(t, byId)).ToList()
                : tasks;
            // 列表按截止时间从早到晚（R2）；无时间的（未定时/回收站）保持原次序（新任务置顶）不参与排序
            if (CurrentView is SheetViewId.Today or SheetViewId.Tomorrow or SheetViewId.Week)
                ordered = ordered
                    .OrderBy(t => t.Status) // 活动任务在前（今天纸已完成组随后单独拆出）
                    .ThenBy(t => t.DueAt ?? DateTimeOffset.MaxValue)
                    .ToList();

            if (CurrentView == SheetViewId.Week)
            {
                foreach (var t in ordered)
                    weekGroups[t.Id] = GroupLabel(t.DueAt!.Value, now);
            }

            foreach (var t in ordered)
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
                    stepCount: stepCount)
                { ShowRestore = trash };
                vm.RefreshChips(now, _service.DeviceId);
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

        WeekGroups = weekGroups;
        OnPropertyChanged(nameof(WeekGroups));
        OnPropertyChanged(nameof(Items));

        var front = all.Where(t => IsFront(t, byId)).ToList();
        PreviewCounts = new Dictionary<SheetViewId, int>
        {
            [SheetViewId.Today] = front.Count(t => t.Status == TaskStatus.Active && t.DueAt is { } td && SameDay(td, now))
                + all.Count(t => t.Status == TaskStatus.Completed && (t.DueAt is null || t.DueAt.Value.LocalDateTime.Date >= now.LocalDateTime.Date)),
            [SheetViewId.Tomorrow] = front.Count(t => t.Status == TaskStatus.Active && t.DueAt is { } d && SameDay(d, now.AddDays(1))),
            [SheetViewId.Week] = front.Count(t => t.Status == TaskStatus.Active && t.DueAt is { } d && InRange(d, now, now.AddDays(7))),
            [SheetViewId.Calendar] = all.Count(t => t.DueAt is not null),
            [SheetViewId.Canvas] = 0,
            [SheetViewId.Undated] = front.Count(t => t.Status == TaskStatus.Active && t.DueAt is null),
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

    /// <summary>前置连通闭包（双向，2026-11-22 分步序号用）：从起点沿 PrerequisiteIds 与「以其为前置的边」
    /// 收整族（画布前置链分步任务的家族口径，与 CanvasViewModel.StepFamilyIds 同语义）；all 已滤墓碑。</summary>
    private static List<TodoTask> PrereqComponent(List<TodoTask> all, Guid id)
    {
        var byId = all.ToDictionary(t => t.Id);
        var set = new HashSet<Guid> { id };
        var stack = new Stack<Guid>();
        stack.Push(id);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            foreach (var next in byId[cur].PrerequisiteIds)
                if (byId.ContainsKey(next) && set.Add(next)) stack.Push(next);
            foreach (var t in all)
                if (t.PrerequisiteIds.Contains(cur) && set.Add(t.Id)) stack.Push(t.Id);
        }
        return set.Select(g => byId[g]).ToList();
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
    [ObservableProperty] private string _addInput = "";

    [ObservableProperty] private string? _addPreview;

    [ObservableProperty] private bool _addPreviewVisible;

    /// <summary>记下越界（easytodo.md 任务7）：新建代办的截止时间不在当前纸显示范围时通知主窗
    /// 放「小纸条飞向目标纸张」动画，并让撤销纸条说明去向；参数 =（目标纸, 任务标题）。</summary>
    public event Action<SheetViewId, string>? TaskAddedOutOfRange;

    public async Task AddFromInputAsync()
    {
        if (string.IsNullOrWhiteSpace(AddInput)) return;
        var parsed = NaturalTimeParser.Parse(AddInput, _clock.GetLocalNow());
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

        // 任务7：目标不在当前纸显示范围 → 小纸条飞向目标纸（今天纸加「明天…」不再让人疑惑代办去哪了）
        var now = _clock.GetLocalNow();
        if (!VisibleOnCurrentPaper(parsed.Time, now))
            TaskAddedOutOfRange?.Invoke(ViewForDue(parsed.Time, now), title);
    }

    /// <summary>新代办的截止时间是否落在当前纸的显示范围内（四张可建任务的列表纸）。</summary>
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

    public async Task DeleteAsync(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        await _service.DeleteAsync(id);
        ShowSnack($"已删除「{task.Title}」");
        if (Detail is { } d && d.TaskId == id) Detail = null;
    }

    public async Task RestoreAsync(Guid id)
    {
        await _service.RestoreAsync(id);
        ShowSnack("已恢复");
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
        ShowSnack(next?.DueAt is { } due ? $"已删除本次，下次：{due:M/d HH:mm}" : "已删除本次");
        return true;
    }

    /// <summary>「删除未来所有的代办」：保留当前一条，终止重复（Recurrence = None）。</summary>
    public async Task StopRecurrenceAsync(Guid id)
    {
        var task = _service.All().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        await _service.StopRecurrenceAsync(id);
        ShowSnack("已停止重复，当前一条保留");
    }

    /// <summary>某日（自然日）当日纸/日历落格的任务（不做顺序过滤）：该日到期的任务；
    /// 未来日不含已完成（提前完成的归属今天）；今天另含归属今天的已完成（未定时/未来到期）。
    /// 重复任务（任务4）：当前实例由 DueAt 直接匹配；之后的未来日期按规则虚拟展开
    /// （WorkdaysOnly/HolidaysOnly 用官方节假日数据，滚动模型不追溯历史）。</summary>
    public IReadOnlyList<TodoTask> TasksDueOn(DateTime date)
    {
        var now = _clock.GetLocalNow();
        var today = now.LocalDateTime.Date;
        var target = DateOnly.FromDateTime(date);
        return _service.All()
            .Where(t => t.DeletedAt is null && (
                (t.DueAt is { } d && d.LocalDateTime.Date == date &&
                 !(t.Status == TaskStatus.Completed && date > today)) ||
                (date == today && t.Status == TaskStatus.Completed &&
                 (t.DueAt is null || t.DueAt.Value.LocalDateTime.Date > today)) ||
                (t.Status == TaskStatus.Active && t.Recurrence != RecurrenceRule.None &&
                 t.DueAt is { } due && due.LocalDateTime.Date < date &&
                 RecurrenceCalculator.OccursOn(t.StartAt ?? due, t.Recurrence, target, _service.Calendar))))
            .OrderBy(t => t.Status)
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
