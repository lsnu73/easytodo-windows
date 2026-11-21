using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core;
using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using easyTodo.Core.Sync;
using easyTodo.Core.TimeParsing;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using easyTodo.App.Services;

namespace easyTodo.App.ViewModels;

/// <summary>画布卡片（交互模型 .card）。</summary>
public sealed record CanvasCardViewModel(Guid TaskId, string Title, string StatusText, bool IsFree, double X, double Y);

/// <summary>画布连线边类型：树边（ParentTaskId，历史画布链）或前置边（PrerequisiteIds，2026-11-21 起连线手势新建前置）。</summary>
public enum CanvasEdgeKind
{
    Parent,
    Prerequisite,
}

/// <summary>画布连线（From → To，树边来自 ParentTaskId、前置边来自 PrerequisiteIds）。</summary>
public sealed record CanvasLinkViewModel(Guid FromId, Guid ToId, string FromTitle, string ToTitle, CanvasEdgeKind Kind);

/// <summary>
/// 画布 ViewModel（开发文档 9.2）：画布只是任务的另一种投影——标题/状态/父子/前置全来自 TodoService，
/// 2026-11-21 起连线手势写前置边（SetPrerequisitesAsync，一任务可收多条前置——用户口径
/// 「画布给一个代办添加多个前置代办」）；树边只读展示历史画布链。布局坐标进 CanvasLayoutStore（不进同步）。
/// </summary>
public partial class CanvasViewModel : ObservableObject
{
    private readonly TodoService _service;
    private readonly CanvasLayoutStore _layout;
    private readonly TaskListViewModel _snack; // 复用撤销纸条提示（? 复用主 VM 弹纸条，待解耦）
    private readonly TimeProvider _clock;

    public CanvasViewModel(TodoService service, CanvasLayoutStore layout, TaskListViewModel snack, TimeProvider? clock = null)
    {
        _service = service;
        _layout = layout;
        _snack = snack;
        _clock = clock ?? TimeProvider.System;
        WeakReferenceMessenger.Default.Register<TasksChangedMessage>(this, (_, _) => Refresh());
        Refresh();
    }

    public ObservableCollection<CanvasCardViewModel> Cards { get; } = [];

    public IReadOnlyList<CanvasLinkViewModel> Links { get; private set; } = [];

    /// <summary>连线校验失败提示（UI 闪红后弹回的文案）。</summary>
    [ObservableProperty] private string? _lastError;

    public CanvasLayoutStore LayoutStore => _layout;

    public void Refresh()
    {
        var tasks = _service.All().Where(t => t.DeletedAt is null).ToList();
        var byId = tasks.ToDictionary(t => t.Id);

        // 布局清理：任务墓碑到达 → 卡片清除
        var deleted = _service.All().Where(t => t.DeletedAt is not null).Select(t => t.Id).ToList();
        _layout.CleanupDeleted(deleted);

        Cards.Clear();
        foreach (var card in _layout.Cards)
        {
            if (!byId.TryGetValue(card.TaskId, out var task)) continue;
            var (statusText, free) = CardState(task, tasks);
            Cards.Add(new CanvasCardViewModel(task.Id, task.Title, statusText, free, card.X, card.Y));
        }

        // 连线两类：树边（父 → 子，历史画布链）+ 前置边（前置 → 依赖，2026-11-21 起连线手势写这类）
        var links = new List<CanvasLinkViewModel>();
        foreach (var t in tasks)
        {
            if (t.ParentTaskId is { } pid && byId.TryGetValue(pid, out var parent))
                links.Add(new CanvasLinkViewModel(pid, t.Id, parent.Title, t.Title, CanvasEdgeKind.Parent));
            foreach (var prereqId in t.PrerequisiteIds)
                if (byId.TryGetValue(prereqId, out var prereq))
                    links.Add(new CanvasLinkViewModel(prereqId, t.Id, prereq.Title, t.Title, CanvasEdgeKind.Prerequisite));
        }
        Links = links;
        OnPropertyChanged(nameof(Links));
    }

    /// <summary>卡片状态行（2026-11-21 改前置口径）：无阻塞 → "可执行 · 解锁 N 项"；被挡 → "↳ 等 N 项"
    /// （N = 直接前置 ∪ 父祖先链中未完成数，与详情纸 rail 同口径）。</summary>
    private (string Status, bool Free) CardState(TodoTask task, List<TodoTask> tasks)
    {
        if (task.Status == TaskStatus.Completed)
            return ("✓ 已完成", true);

        var wait = PrerequisiteGraph.IncompletePrerequisiteCount(tasks, task.Id);
        if (wait == 0)
            return ($"可执行 · 解锁 {UnlockedCount(task, tasks)} 项", true);
        return ($"↳ 等 {wait} 项", false);
    }

    /// <summary>「解锁 N 项」= 树子任务 ∪ 直接后置（以它为前置的任务）去重个数——画布 DAG 下它挡着谁就数谁。</summary>
    private static int UnlockedCount(TodoTask task, List<TodoTask> tasks)
    {
        var ids = new HashSet<Guid>();
        foreach (var t in tasks)
        {
            if (t.DeletedAt is not null) continue;
            if (t.ParentTaskId == task.Id || t.PrerequisiteIds.Contains(task.Id)) ids.Add(t.Id);
        }
        return ids.Count;
    }

    // ===== 放置 =====
    /// <summary>未上画布的未删除任务（拾取列表）。</summary>
    public IReadOnlyList<TodoTask> PickableTasks()
    {
        var placed = _layout.Cards.Select(c => c.TaskId).ToHashSet();
        return _service.All().Where(t => t.DeletedAt is null && !placed.Contains(t.Id)).ToList();
    }

    public bool Place(Guid taskId, double x, double y)
    {
        if (_layout.IsPlaced(taskId)) return false; // 同一任务在画布只出现一次
        _layout.Upsert(taskId, x, y);
        Refresh();
        return true;
    }

    public async Task CreateAndPlaceAsync(string rawTitle, double x, double y)
    {
        if (string.IsNullOrWhiteSpace(rawTitle)) return;
        var parsed = NaturalTimeParser.Parse(rawTitle, _clock.GetLocalNow());
        var task = await _service.AddAsync(parsed.CleanedText.Length > 0 ? parsed.CleanedText : rawTitle, parsed.Time);
        Place(task.Id, x, y);
    }

    public Task RemoveCardAsync(Guid taskId, double width, double height)
    {
        _ = width;
        _ = height;
        return RemoveCardsAsync([taskId]);
    }

    /// <summary>批量从画布移除（任务保留，§6.3）：先解开与留在画布上的卡片之间的父子/前置连线，再一次性落盘。</summary>
    public async Task RemoveCardsAsync(IReadOnlyList<Guid> taskIds)
    {
        if (taskIds.Count == 0) return;
        var removing = taskIds.ToHashSet();
        var onCanvas = _layout.Cards.Select(c => c.TaskId).ToHashSet();
        var staying = onCanvas.Where(id => !removing.Contains(id)).ToHashSet();
        var all = _service.All().ToList();
        foreach (var id in taskIds)
        {
            var task = all.FirstOrDefault(t => t.Id == id);
            if (task?.ParentTaskId is { } parentId && staying.Contains(parentId))
                await _service.SetParentAsync(id, null);
            foreach (var child in all.Where(t => t.ParentTaskId == id && staying.Contains(t.Id)).ToList())
                await _service.SetParentAsync(child.Id, null);

            // 前置边同样双向清理（只清两端都在画布上的连线，画布外关系不动）
            if (task is { } t && t.PrerequisiteIds.Count > 0)
            {
                var keep = t.PrerequisiteIds.Where(p => !staying.Contains(p)).ToList();
                if (keep.Count != t.PrerequisiteIds.Count)
                    await _service.SetPrerequisitesAsync(id, keep);
            }
            foreach (var other in all.Where(t => staying.Contains(t.Id) && t.PrerequisiteIds.Contains(id)).ToList())
                await _service.SetPrerequisitesAsync(other.Id, other.PrerequisiteIds.Where(p => p != id).ToList());
        }

        _layout.Save(_layout.Cards.Where(c => !removing.Contains(c.TaskId)));
        Refresh();
    }

    public void ResetLayout(double boardWidth, double boardHeight)
    {
        // 视口一并归位：只重排卡片的话，被平移/缩放拖出视野的卡片重置后仍在视野外
        _layout.SetView(1, 0, 0);
        var cards = _layout.Cards
            .Select((c, i) => new CanvasLayoutStore.CardLayout(c.TaskId,
                Math.Max(4, Math.Min(24 + (i % 3) * 190, boardWidth - 164)),
                Math.Max(4, Math.Min(30 + i / 3 * 100, boardHeight - 64))))
            .ToList();
        _layout.Save(cards);
        Refresh();
    }

    // ===== 连线（前置，2026-11-21）=====
    /// <summary>连线手势 = 建「前置边」（from 是 to 的前置要求，一任务可收多条——参考图 DAG）：
    /// 自引用/重复/环经 PrerequisiteGraph 校验（2026-11-21 起不限同父/Kind，画布跨树连边），非法弹纸条提示。</summary>
    public async Task<bool> ConnectAsync(Guid fromId, Guid toId)
    {
        if (fromId == toId)
        {
            LastError = "不能连向自己";
            return false;
        }

        var task = _service.All().FirstOrDefault(t => t.Id == toId && t.DeletedAt is null);
        if (task is null)
        {
            LastError = "任务不存在";
            return false;
        }
        if (task.PrerequisiteIds.Contains(fromId))
        {
            LastError = "这条连线已存在";
            return false;
        }

        try
        {
            await _service.SetPrerequisitesAsync(toId, task.PrerequisiteIds.Append(fromId).ToList());
            LastError = null;
            Refresh();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    /// <summary>断开连线（任务不受影响）：树边解父子、前置边移除该条前置要求。</summary>
    public async Task DisconnectAsync(Guid fromId, Guid toId, CanvasEdgeKind kind)
    {
        if (kind == CanvasEdgeKind.Parent)
        {
            await _service.SetParentAsync(toId, null);
        }
        else
        {
            var task = _service.All().FirstOrDefault(t => t.Id == toId);
            if (task is not null)
            {
                // 顺带过滤已失效引用（缺失/墓碑），免得移除一条边被残留脏 id 卡在校验上
                await _service.SetPrerequisitesAsync(toId, task.PrerequisiteIds
                    .Where(p => p != fromId && _service.All().Any(t => t.Id == p && t.DeletedAt is null))
                    .ToList());
            }
        }
        Refresh();
        _snack.ShowSnackManual("已断开连线（任务不受影响）");
    }

    public Task<TodoTask?> GetTaskAsync(Guid id) => Task.FromResult(_service.All().FirstOrDefault(t => t.Id == id));
}
