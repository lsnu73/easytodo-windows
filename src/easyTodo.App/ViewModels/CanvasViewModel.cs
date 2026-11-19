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

/// <summary>画布连线（父 → 子，数据源即 ParentTaskId）。</summary>
public sealed record CanvasLinkViewModel(Guid FromId, Guid ToId, string FromTitle, string ToTitle);

/// <summary>
/// 画布 ViewModel（开发文档 9.2）：画布只是任务的另一种投影——标题/状态/父子全来自 TodoService，
/// 连线即写库（SetParentAsync 经 7.1 校验）；布局坐标进 CanvasLayoutStore（不进同步）。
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

        // 连线 = ParentTaskId（父 → 子）
        Links = tasks
            .Where(t => t.ParentTaskId is { } pid && byId.ContainsKey(pid))
            .Select(t => new CanvasLinkViewModel(t.ParentTaskId!.Value, t.Id,
                byId[t.ParentTaskId.Value].Title, t.Title))
            .ToList();
        OnPropertyChanged(nameof(Links));
    }

    /// <summary>卡片状态行（HTML cardState）：无父 → "可执行 · 解锁 N 项"；被阻塞 → "↩ 等 1 项 · 父标题"。</summary>
    private (string Status, bool Free) CardState(TodoTask task, List<TodoTask> tasks)
    {
        var children = tasks.Count(t => t.ParentTaskId == task.Id && t.DeletedAt is null);
        if (task.ParentTaskId is not { } pid)
            return ($"可执行 · 解锁 {children} 项", true);

        var parent = tasks.FirstOrDefault(t => t.Id == pid);
        if (parent is null || parent.DeletedAt is not null)
            return ("可执行 · 解锁 " + children + " 项", true);
        if (parent.Status == TaskStatus.Completed)
            return ("已解锁", true);
        return ($"↩ 等 1 项 · {parent.Title}", false);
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

    /// <summary>批量从画布移除（任务保留，§6.3）：先解开与留在画布上的卡片之间的父子连线，再一次性落盘。</summary>
    public async Task RemoveCardsAsync(IReadOnlyList<Guid> taskIds)
    {
        if (taskIds.Count == 0) return;
        var removing = taskIds.ToHashSet();
        var onCanvas = _layout.Cards.Select(c => c.TaskId).ToHashSet();
        var staying = onCanvas.Where(id => !removing.Contains(id)).ToHashSet();
        foreach (var id in taskIds)
        {
            var task = _service.All().FirstOrDefault(t => t.Id == id);
            if (task?.ParentTaskId is { } parentId && staying.Contains(parentId))
                await _service.SetParentAsync(id, null);
            foreach (var child in _service.All().Where(t => t.ParentTaskId == id && staying.Contains(t.Id)).ToList())
                await _service.SetParentAsync(child.Id, null);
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

    // ===== 连线（父子） =====
    /// <summary>连线校验（HTML validLink 同语义）：自引用/环 → 拒绝；再经 TaskRelationValidator 确认后写库。</summary>
    public async Task<bool> ConnectAsync(Guid fromId, Guid toId)
    {
        if (fromId == toId)
        {
            LastError = "不能连向自己";
            return false;
        }

        // 环检测：沿 to 的父链上溯遇到 from 则成环
        var tasks = _service.All();
        var cursor = toId;
        var depth = 0;
        while (cursor != Guid.Empty && depth++ < TaskRelationValidator.MaxDepth)
        {
            if (cursor == fromId)
            {
                LastError = "会形成循环";
                return false;
            }
            cursor = tasks.FirstOrDefault(t => t.Id == cursor)?.ParentTaskId ?? Guid.Empty;
        }

        // 一个任务已有父任务 → 替换现有父任务（9.2，仍是一棵树）
        try
        {
            await _service.SetParentAsync(toId, fromId, TaskKind.Link); // 画布连线 = 前置顺序（TD-4）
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

    /// <summary>断开连线 = 解除父子关系（任务不受影响）。</summary>
    public async Task DisconnectAsync(Guid parentId, Guid childId)
    {
        await _service.SetParentAsync(childId, null);
        Refresh();
        _snack.ShowSnackManual("已断开连线（任务不受影响）");
    }

    public Task<TodoTask?> GetTaskAsync(Guid id) => Task.FromResult(_service.All().FirstOrDefault(t => t.Id == id));
}
