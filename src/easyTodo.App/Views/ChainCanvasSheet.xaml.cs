using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using easyTodo.App.Infrastructure;
using easyTodo.App.ViewModels;
using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using Path = System.Windows.Shapes.Path;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.Views;

/// <summary>
/// 时间线纸背面的「画布」纸：同一棵分步子树的卡片 + 连线投影。
/// 卡片摆位为会话级；连线（2026-11-21 起为前置边）/断开经主窗路由到 CanvasViewModel（写路径仍走 TodoService）。
/// </summary>
public partial class ChainCanvasSheet : UserControl
{
    private const double CardW = 158;

    private Guid _rootId;
    private List<TodoTask> _subtree = [];
    private List<TodoTask> _all = [];
    private bool _dagMode; // 画布前置 DAG 平铺投影（根任务无树子任务但参与前置边，2026-11-21）
    private readonly HashSet<Guid> _extraIds = []; // 「放置任务」手动放上的任务（会话级，不属于子树）
    private readonly Random _rng = new();
    private readonly Dictionary<Guid, (double X, double Y)> _autoPos = new();
    private readonly Dictionary<Guid, (double X, double Y)> _dragPos = new();
    private readonly Dictionary<Guid, (double X, double Y)> _pos = new();
    private readonly Dictionary<Guid, double> _heights = new();

    private (Guid Id, Point Offset, Border Element)? _drag;
    private Point _dragStart;
    private bool _dragMoved;
    private Guid? _connectFrom;
    private Path? _tempPath;

    public event Action? SwitchRequested;
    public event Action? CloseRequested;
    public event Action? LeftRequested;
    public event Action? ExpandRequested;
    public event Action? PlaceRequested;
    public event Action<Guid>? NodeClicked;
    public event Action<Guid, Guid>? ConnectRequested;
    public event Action<Guid, Guid, CanvasEdgeKind>? DisconnectRequested;

    private string? _leftTarget;
    private bool _compact;
    private bool _expanded;
    private readonly PaperShadowUpdater _shadowUpdater = new();

    public ChainCanvasSheet()
    {
        InitializeComponent();
        BoardHost.Background = ArtBrushes.WhiteboardDots;
        SizeChanged += (_, _) => _shadowUpdater.Update(UpdateShadow, defer: true);
    }

    private void UpdateShadow()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var s = ArtBrushes.PaperShadow(ActualWidth, ActualHeight, "detail");
        ShadowImage.Source = s.Source;
        ShadowImage.Margin = new Thickness(-s.Pad, -s.Pad, -s.Pad, -(s.Pad + s.ExtraBottom));
    }

    /// <summary>重建子树投影；根任务变化时清空会话级摆位与手动放置的任务（并收掉放置面板）。</summary>
    public void SetData(Guid rootId, IReadOnlyList<TodoTask> all)
    {
        if (rootId != _rootId)
        {
            _rootId = rootId;
            _dragPos.Clear();
            _extraIds.Clear();
            ClearPicker();
        }
        _dagMode = false;
        _all = [.. all];
        _subtree = [];
        var byId = all.ToDictionary(t => t.Id);
        if (!byId.TryGetValue(rootId, out var root)) { Rebuild(); return; }

        var visited = new HashSet<Guid>();
        var stack = new Stack<TodoTask>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node.Id)) continue;
            _subtree.Add(node);
            var children = all.Where(t => t.ParentTaskId == node.Id).OrderBy(t => t.UpdatedAt).ToList();
            for (var i = children.Count - 1; i >= 0; i--) stack.Push(children[i]);
        }

        // 画布前置 DAG（2026-11-21；2026-11-22 节点集改前置连通闭包，与详情时间线 BuildDagTimeline 同口径）：
        // 根任务无树子任务但参与前置边 → 整族可见（旧方向视图把已完成的前置隐藏，A→B→C→D 点 B 只剩 B→C→D）。经典树形投影不受影响
        if (_subtree.Count <= 1 && (root.PrerequisiteIds.Count > 0 || all.Any(t => t.PrerequisiteIds.Contains(rootId))))
        {
            // 同步按记录级 LWW 合并，可能拉回「引用了已删除前置」的记录；缺失/墓碑节点跳过
            _subtree.AddRange(PrerequisiteGraph.ConnectedComponent(all, rootId)
                .Where(id => id != rootId && byId.TryGetValue(id, out var node) && node.DeletedAt is null)
                .Select(id => byId[id]));
            _dagMode = true;
        }

        // 「放置任务」手动放上的任务（2026-11-22）：不属于子树也一并投影，摆位走会话级 _dragPos
        foreach (var id in _extraIds)
            if (!_subtree.Any(t => t.Id == id) && byId.TryGetValue(id, out var extra) && extra.DeletedAt is null)
                _subtree.Add(extra);
        Rebuild();
    }

    /// <summary>当前投影里是否已有该任务（子树成员或手动放置），放置面板据此过滤候选。</summary>
    public bool ContainsTask(Guid id) => _subtree.Any(t => t.Id == id);

    /// <summary>把任务放上画布（「放置任务」按钮面板选中后由主窗调用）：落在当前视口中心附近，
    /// 位置记入会话级 _dragPos，自动布局不重排。</summary>
    public void PlaceTask(Guid id)
    {
        if (_subtree.Any(t => t.Id == id)) return;
        _extraIds.Add(id);
        var vw = BoardScroll.ViewportWidth > 1 ? BoardScroll.ViewportWidth : BoardHost.ActualWidth;
        var vh = BoardScroll.ViewportHeight > 1 ? BoardScroll.ViewportHeight : BoardHost.ActualHeight;
        var x = Math.Max(2, BoardScroll.HorizontalOffset + vw / 2 - CardW / 2 + _rng.Next(-25, 26));
        var y = Math.Max(2, BoardScroll.VerticalOffset + vh / 2 - 31 + _rng.Next(-20, 21));
        _dragPos[id] = (x, y);
        SetData(_rootId, _all);
    }

    /// <summary>收掉放置面板（主窗在选中/Esc/详情关闭时调用）。</summary>
    public void ClearPicker()
    {
        PickerHost.Children.Clear();
        PickerHost.Visibility = Visibility.Collapsed;
    }

    /// <summary>挂上放置面板（主窗装配的面板：控件不持服务，面板内容与关闭时机由主窗管理）。</summary>
    public void HostPicker(FrameworkElement panel)
    {
        PickerHost.Children.Add(panel);
        PickerHost.Visibility = Visibility.Visible;
    }

    private void OnPlaceClick(object sender, RoutedEventArgs e)
    {
        PlaceRequested?.Invoke();
        e.Handled = true;
    }

    private void Rebuild()
    {
        CardLayer.Children.Clear();
        LinkLayer.Children.Clear();
        _pos.Clear();
        _heights.Clear();
        _drag = null;
        _connectFrom = null;
        _tempPath = null;

        EmptyHint.Visibility = _subtree.Count <= 1 ? Visibility.Visible : Visibility.Collapsed;
        if (_subtree.Count == 0)
        {
            Board.Width = Board.Height = 0;
            return;
        }

        ComputeAutoLayout();
        foreach (var task in _subtree)
        {
            var pos = _dragPos.TryGetValue(task.Id, out var p) ? p : _autoPos[task.Id];
            _pos[task.Id] = pos;
        }

        foreach (var task in _subtree)
        {
            var (status, free) = CardState(task);
            var card = BuildCard(task, status, free);
            var pos = _pos[task.Id];
            Canvas.SetLeft(card, pos.X);
            Canvas.SetTop(card, pos.Y);
            card.Measure(new Size(CardW, double.PositiveInfinity));
            var height = Math.Max(62, card.DesiredSize.Height);
            _heights[task.Id] = height;
            CardLayer.Children.Add(card);

            var port = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = (Brush)FindResource("BrassButton"),
                Stroke = new SolidColorBrush(Color.FromRgb(0x5F, 0x4B, 0x10)),
                StrokeThickness = 1.5,
                Cursor = Cursors.Cross,
                Tag = task.Id,
                ToolTip = "拖到目标卡片上设为它的前置（可多条）",
                RenderTransformOrigin = new Point(.5, .5),
                RenderTransform = new ScaleTransform(1, 1),
            };
            var scale = (ScaleTransform)port.RenderTransform;
            port.MouseEnter += (_, _) => scale.ScaleX = scale.ScaleY = 1.25;
            port.MouseLeave += (_, _) => scale.ScaleX = scale.ScaleY = 1;
            port.MouseLeftButtonDown += OnPortDown;
            Canvas.SetLeft(port, pos.X + CardW - 7);
            Canvas.SetTop(port, pos.Y + height / 2 - 7);
            CardLayer.Children.Add(port);
        }

        var maxX = _pos.Values.Max(p => p.X) + CardW + 24;
        var maxY = _pos.Max(kv => kv.Value.Y + _heights[kv.Key]) + 24;
        Board.Width = Math.Max(maxX, BoardHost.ActualWidth);
        Board.Height = Math.Max(maxY, BoardHost.ActualHeight);
        DrawLinks();
    }

    /// <summary>按深度分列、叶子排行的整齐树布局（会话级拖拽位优先）。</summary>
    private void ComputeAutoLayout()
    {
        _autoPos.Clear();
        var root = _subtree.FirstOrDefault(t => t.Id == _rootId);
        if (root is null) return;

        // DAG 平铺布局（2026-11-21）：前置就绪分层（LayerTopologicalOrder，与详情时间线同口径），
        // 层内 y 步进 96，x = 16 + 层序 × 220——分叉/汇聚以层表达
        if (_dagMode)
        {
            var layers = PrerequisiteGraph.LayerTopologicalOrder(_subtree);
            var y = 16.0;
            for (var d = 0; d < layers.Count; d++)
            {
                var x = 16 + d * 220;
                foreach (var t in layers[d])
                {
                    _autoPos[t.Id] = (x, y);
                    y += 96;
                }
            }
            return;
        }

        var nextY = 16.0;
        var placed = new HashSet<Guid>();

        double Place(TodoTask node, int depth)
        {
            if (!placed.Add(node.Id)) return nextY;
            var children = _subtree.Where(t => t.ParentTaskId == node.Id).OrderBy(t => t.UpdatedAt).ToList();
            double y;
            if (children.Count == 0)
            {
                y = nextY;
                nextY += 96;
            }
            else
            {
                var ys = children.Select(c => Place(c, depth + 1)).ToList();
                y = ys.Average();
            }
            _autoPos[node.Id] = (16 + depth * 220, y);
            return y;
        }

        Place(root, 0);
        foreach (var t in _subtree)
            if (!_autoPos.ContainsKey(t.Id))
            {
                _autoPos[t.Id] = (16, nextY);
                nextY += 96;
            }
    }

    private (string Status, bool Free) CardState(TodoTask task)
    {
        if (task.Status == TaskStatus.Completed) return ("✓ 已完成", true);
        // 2026-11-21 与全局画布/详情 rail 同口径：直接前置 ∪ 父祖先链中未完成数；解锁数 = 树子 ∪ 直接后置
        var wait = PrerequisiteGraph.IncompletePrerequisiteCount(_all, task.Id);
        if (wait == 0)
            return ($"可执行 · 解锁 {UnlockedCount(task)} 项", true);
        return ($"↳ 等 {wait} 项", false);
    }

    /// <summary>「解锁 N 项」= 树子任务 ∪ 直接后置（以它为前置的任务）去重个数（全量任务集 _all 内统计）。</summary>
    private int UnlockedCount(TodoTask task)
    {
        var ids = new HashSet<Guid>();
        foreach (var t in _all)
        {
            if (t.DeletedAt is not null) continue;
            if (t.ParentTaskId == task.Id || t.PrerequisiteIds.Contains(task.Id)) ids.Add(t.Id);
        }
        return ids.Count;
    }

    private Border BuildCard(TodoTask task, string status, bool free)
    {
        var grid = new Grid();
        var title = new TextBlock
        {
            Text = task.Title,
            FontFamily = (FontFamily)FindResource("ReadableFont"),
            FontSize = 14,
            LineHeight = 19,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("InkBrush"),
        };
        var statusText = new TextBlock
        {
            Text = status,
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 0),
            Foreground = free ? (Brush)FindResource("GreenBrush") : (Brush)FindResource("Ink2Brush"),
            TextWrapping = TextWrapping.Wrap,
        };
        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(statusText);
        grid.Children.Add(stack);
        grid.Children.Add(ArtBrushes.StickyMagnet(task.Id));

        var border = new Border
        {
            Width = CardW,
            MinHeight = 62,
            Padding = new Thickness(11, 8, 11, 8),
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            BorderBrush = free ? (Brush)FindResource("GreenBrush") : ArtBrushes.StickyBorder,
            Background = (Brush)FindResource(free ? "StickyNoteFree" : "StickyNote"),
            Cursor = Cursors.Hand,
            Tag = task.Id,
            Child = grid,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(ArtBrushes.StickyTilt(task.Id)),
        };
        border.MouseLeftButtonDown += OnCardDown;
        border.MouseMove += OnCardMove;
        border.MouseLeftButtonUp += OnCardUp;
        return border;
    }

    private void DrawLinks()
    {
        LinkLayer.Children.Clear();
        if (_tempPath is { } temp) LinkLayer.Children.Add(temp);
        foreach (var (fromId, toId, kind) in SubtreeEdges())
        {
            if (!_pos.TryGetValue(fromId, out var from) || !_pos.TryGetValue(toId, out var to)) continue;
            var fromH = _heights.TryGetValue(fromId, out var fh) ? fh : 62;
            var toH = _heights.TryGetValue(toId, out var th) ? th : 62;
            var x1 = from.X + CardW;
            var y1 = from.Y + fromH / 2;
            var x2 = Math.Max(3, to.X - 3);
            var y2 = to.Y + toH / 2;
            var dx = Math.Max(30, Math.Abs(x2 - x1) * 0.45);
            var data = Geometry.Parse($"M{x1},{y1} C{x1 + dx},{y1} {x2 - dx},{y2} {x2},{y2}");

            var hit = new Path
            {
                Data = data,
                Stroke = Brushes.Transparent,
                StrokeThickness = 14,
                Cursor = Cursors.Hand,
                Tag = (fromId, toId, kind),
                ToolTip = "点击断开连线",
            };
            hit.MouseLeftButtonDown += OnLinkClick;
            LinkLayer.Children.Add(hit);
            LinkLayer.Children.Add(new Path
            {
                Data = data,
                Stroke = ArtBrushes.MarkerStroke,
                StrokeThickness = 2.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false,
            });

            var arrow = new Polygon
            {
                Fill = ArtBrushes.MarkerStroke,
                IsHitTestVisible = false,
                Points = new PointCollection { new(-7, -3.5), new(0, 0), new(-7, 3.5) },
            };
            Canvas.SetLeft(arrow, x2);
            Canvas.SetTop(arrow, y2);
            LinkLayer.Children.Add(arrow);
        }
    }

    /// <summary>子树内两类边：树边（ParentTaskId）+ 前置边（PrerequisiteIds，2026-11-21 起连线手势写这类）。</summary>
    private IEnumerable<(Guid From, Guid To, CanvasEdgeKind Kind)> SubtreeEdges()
    {
        var ids = _pos.Keys.ToHashSet();
        foreach (var task in _subtree)
        {
            if (task.ParentTaskId is { } pid && ids.Contains(pid) && ids.Contains(task.Id))
                yield return (pid, task.Id, CanvasEdgeKind.Parent);
            foreach (var prereqId in task.PrerequisiteIds)
                if (ids.Contains(prereqId) && ids.Contains(task.Id))
                    yield return (prereqId, task.Id, CanvasEdgeKind.Prerequisite);
        }
    }

    // ===== 卡片拖拽 / 点击 =====
    private void OnCardDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border { Tag: Guid id } el || !_pos.TryGetValue(id, out var pos)) return;
        var p = e.GetPosition(Board);
        _drag = (id, new Point(p.X - pos.X, p.Y - pos.Y), el);
        _dragStart = p;
        _dragMoved = false;
        el.CaptureMouse();
        Panel.SetZIndex(el, 9);
        el.BorderBrush = (Brush)FindResource("BrassBrush");
        e.Handled = true;
    }

    private void OnCardMove(object sender, MouseEventArgs e)
    {
        if (_drag is not { } drag || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(Board);
        if (!_dragMoved && Math.Abs(p.X - _dragStart.X) + Math.Abs(p.Y - _dragStart.Y) > 3)
            _dragMoved = true;
        var x = Math.Max(2, p.X - drag.Offset.X);
        var y = Math.Max(2, p.Y - drag.Offset.Y);
        Canvas.SetLeft(drag.Element, x);
        Canvas.SetTop(drag.Element, y);
        _pos[drag.Id] = (x, y);
        foreach (var child in CardLayer.Children.OfType<Ellipse>().Where(el => el.Tag is Guid g && g == drag.Id))
        {
            var h = _heights.TryGetValue(drag.Id, out var hh) ? hh : 62;
            Canvas.SetLeft(child, x + CardW - 7);
            Canvas.SetTop(child, y + h / 2 - 7);
        }
        DrawLinks();
        e.Handled = true;
    }

    private void OnCardUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag is not { } drag) return;
        drag.Element.ReleaseMouseCapture();
        Panel.SetZIndex(drag.Element, 0);
        var task = _subtree.FirstOrDefault(t => t.Id == drag.Id);
        var free = task is not null && CardState(task).Free;
        drag.Element.BorderBrush = free ? (Brush)FindResource("GreenBrush") : ArtBrushes.StickyBorder;
        var id = drag.Id;
        var moved = _dragMoved;
        _drag = null;
        if (moved)
            _dragPos[id] = _pos[id];
        else
            NodeClicked?.Invoke(id);
        e.Handled = true;
    }

    // ===== 铜点连线 =====
    private void OnPortDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as Ellipse)?.Tag is not Guid fromId) return;
        _connectFrom = fromId;
        _tempPath = new Path
        {
            Stroke = (Brush)FindResource("RedBrush"),
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 5, 4 },
            IsHitTestVisible = false,
        };
        LinkLayer.Children.Add(_tempPath);
        Board.CaptureMouse();
        Board.MouseMove += OnConnectMove;
        Board.MouseLeftButtonUp += OnConnectUp;
        e.Handled = true;
    }

    private void OnConnectMove(object sender, MouseEventArgs e)
    {
        if (_connectFrom is not { } fromId || _tempPath is null || !_pos.TryGetValue(fromId, out var from)) return;
        var p = e.GetPosition(Board);
        var fromH = _heights.TryGetValue(fromId, out var fh) ? fh : 62;
        var x1 = from.X + CardW;
        var y1 = from.Y + fromH / 2;
        var dx = Math.Max(28, Math.Abs(p.X - x1) * 0.4);
        _tempPath.Data = Geometry.Parse($"M{x1},{y1} C{x1 + dx},{y1} {p.X - dx},{p.Y} {p.X},{p.Y}");
    }

    private void OnConnectUp(object sender, MouseButtonEventArgs e)
    {
        Board.MouseMove -= OnConnectMove;
        Board.MouseLeftButtonUp -= OnConnectUp;
        Board.ReleaseMouseCapture();
        if (_tempPath is { } temp)
        {
            LinkLayer.Children.Remove(temp);
            _tempPath = null;
        }
        if (_connectFrom is not { } fromId) return;
        _connectFrom = null;

        var p = e.GetPosition(Board);
        var hit = _pos.FirstOrDefault(kv =>
        {
            var h = _heights.TryGetValue(kv.Key, out var s) ? s : 62;
            return kv.Key != fromId &&
                   p.X >= kv.Value.X - 6 && p.X <= kv.Value.X + CardW + 6 &&
                   p.Y >= kv.Value.Y - 6 && p.Y <= kv.Value.Y + h + 6;
        });
        if (hit.Key != Guid.Empty)
            ConnectRequested?.Invoke(fromId, hit.Key);
        e.Handled = true;
    }

    private void OnLinkClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as Path)?.Tag is not (Guid fromId, Guid toId, CanvasEdgeKind kind)) return;
        DisconnectRequested?.Invoke(fromId, toId, kind);
        e.Handled = true;
    }

    private void OnSwitchClick(object sender, RoutedEventArgs e)
    {
        SwitchRequested?.Invoke();
        e.Handled = true;
    }

    private void OnExpandClick(object sender, RoutedEventArgs e)
    {
        ExpandRequested?.Invoke();
        e.Handled = true;
    }

    public void SetExpandState(bool expanded)
    {
        _expanded = expanded;
        ExpandText.Text = _compact ? (expanded ? "⤡" : "⤢") : (expanded ? "⤡ 收起" : "⤢ 展开");
    }

    public void SetLeftTarget(string? target)
    {
        _leftTarget = target;
        LeftBtn.Visibility = string.IsNullOrEmpty(target) ? Visibility.Collapsed : Visibility.Visible;
        LeftText.Text = target is null ? "" : _compact ? "←" : $"← {target}";
        LeftBtn.ToolTip = target is null ? null : $"跳转到{target}";
    }

    public void ApplyMob(bool mob)
    {
        _compact = mob;
        HeaderHint.Visibility = mob ? Visibility.Collapsed : Visibility.Visible;
        HeaderTitle.Text = mob ? "画布" : "画布 · 分步";
        HeaderTitle.FontSize = mob ? 14 : 17;
        PlaceText.Text = mob ? "＋" : "＋ 放置任务";
        SwitchText.Text = mob ? "⇄" : "⇄ 时间线";
        LeftBtn.Margin = new Thickness(0, 0, mob ? 4 : 8, 0);
        PlaceBtn.Margin = new Thickness(0, 0, mob ? 4 : 8, 0);
        ExpandBtn.Margin = new Thickness(0, 0, mob ? 4 : 8, 0);
        SwitchBtn.Margin = new Thickness(0, 0, mob ? 4 : 8, 0);
        SetLeftTarget(_leftTarget);
        SetExpandState(_expanded);
    }

    private void OnLeftClick(object sender, RoutedEventArgs e)
    {
        LeftRequested?.Invoke();
        e.Handled = true;
    }

    /// <summary>点击是否落在画板交互区（卡片/连线/滚动条/放置面板）——展开态下这些点击不应触发折叠。</summary>
    public bool IsBoardSource(DependencyObject? source) =>
        source is not null && ((ReferenceEquals(source, BoardHost) || BoardHost.IsAncestorOf(source))
            || (ReferenceEquals(source, PickerHost) || PickerHost.IsAncestorOf(source)));

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke();
        e.Handled = true;
    }
}