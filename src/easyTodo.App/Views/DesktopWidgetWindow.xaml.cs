using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core;
using easyTodo.Core.Sync;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.App.Services;

namespace easyTodo.App.Views;

/// <summary>
/// 桌面小组件覆盖窗（开发文档 11.1）：
/// WS_EX_NOACTIVATE 不抢焦点；按住头部拖动，位置实时保存 + 贴边吸附；
/// 多显示器物理坐标记忆，显示器拔除回落主屏（11.1）；
/// 可折叠成条；图钉切换置顶（覆盖可见性策略）；可见性切换带 150ms 淡入淡出。
/// </summary>
public partial class DesktopWidgetWindow : Window
{
    private readonly SettingsStore _settings;
    private readonly TodoService _service;
    private readonly TimeProvider _clock;
    private bool _collapsed;

    /// <summary>贴边吸附阈值与边缘留缝（px）。</summary>
    private const double SnapThreshold = 20;
    private const double SnapGap = 8;

    public DesktopWidgetWindow(SettingsStore settings, TodoService service, TimeProvider? clock = null)
    {
        InitializeComponent();
        _settings = settings;
        _service = service;
        _clock = clock ?? TimeProvider.System;
        SourceInitialized += (_, _) => MakeNoActivate();
        RefreshTasks();
        WeakReferenceMessenger.Default.Register<TasksChangedMessage>(this, (_, _) =>
            Dispatcher.Invoke(RefreshTasks));
    }

    private void MakeNoActivate()
    {
        // WS_EX_NOACTIVATE：点组件不抢前台（可见性策略的前提，11.2）
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    /// <summary>设置页钉住开关即时生效（11.2，C4）。</summary>
    public void ApplyPinned(bool pinned)
    {
        Topmost = pinned;
        PinButton.Opacity = pinned ? 1 : 0.45;
    }

    public void RefreshTasks()
    {
        var today = _clock.GetLocalNow().LocalDateTime.Date;
        var tasks = _service.All()
            .Where(t => t.DeletedAt is null && t.Status == TaskStatus.Active &&
                        (t.DueAt is null || t.DueAt.Value.LocalDateTime.Date == today))
            .OrderBy(t => t.DueAt)
            .Take(12)
            .ToList();
        TaskList.ItemsSource = tasks.Select(t => new { t.Title }).ToList();
    }

    // ===== 拖动 + 位置记忆 + 贴边吸附 =====
    private void OnHeaderDrag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState != System.Windows.Input.MouseButtonState.Pressed) return;
        try
        {
            DragMove();
            SnapToEdge();
            SavePosition();
        }
        catch (InvalidOperationException)
        {
            // DragMove 在非按下期间调用会抛——忽略
        }
    }

    /// <summary>贴边吸附（11.1）：距任一工作区边缘不足阈值 → 吸到边缘留缝处（11.1 未做项）。</summary>
    private void SnapToEdge()
    {
        var area = CurrentWorkArea();
        if (Left - area.Left < SnapThreshold) Left = area.Left + SnapGap;
        else if (area.Right - (Left + ActualWidth) < SnapThreshold) Left = area.Right - SnapGap - ActualWidth;
        if (Top - area.Top < SnapThreshold) Top = area.Top + SnapGap;
        else if (area.Bottom - (Top + ActualHeight) < SnapThreshold) Top = area.Bottom - SnapGap - ActualHeight;
    }

    /// <summary>组件中心所在的显示器工作区（多显示器；拿不到 → 主屏）。</summary>
    private Rect CurrentWorkArea()
    {
        try
        {
            var center = new Point(Left + ActualWidth / 2, Top + ActualHeight / 2);
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)center.X, (int)center.Y));
            var bounds = screen.WorkingArea;
            return new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
        catch
        {
            return new Rect(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Top,
                SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
        }
    }

    private void SavePosition()
    {
        _settings.Settings.WidgetX = Left;
        _settings.Settings.WidgetY = Top;
        _settings.Save();
    }

    // ===== 钉住 / 折叠 =====
    private void OnTogglePin(object sender, RoutedEventArgs e)
    {
        var settings = _settings.Settings;
        settings.WidgetPinned = !settings.WidgetPinned;
        Topmost = settings.WidgetPinned;
        PinButton.Opacity = settings.WidgetPinned ? 1 : 0.45;
        _settings.Save();
    }

    private void OnToggleCollapse(object sender, RoutedEventArgs e)
    {
        _collapsed = !_collapsed;
        if (_collapsed)
        {
            Height = 46;
            // HeaderBar 仍在内部 Grid 的逻辑树里，先断开再换 Child，否则抛"已是另一个元素的逻辑子元素"
            if (RootCard.Child is Grid grid) grid.Children.Remove(HeaderBar);
            RootCard.Child = HeaderBar; // 折叠成条：只剩头部
        }
        else
        {
            Height = 380;
            if (RootCard.Child != FindGrid()) RestoreContent();
        }
        CollapseButton.Content = _collapsed ? "▣" : "—";
    }

    private void RestoreContent()
    {
        // 折叠后还原：重建内容树（列表数据在 RefreshTasks 重新拉取）。
        // HeaderBar 此刻的逻辑父可能是内部 Grid（展开态）或 RootCard（折叠态）——先断开，再挂新 Grid，
        // 否则 AddLogicalChild 抛"指定的元素已经是另一个元素的逻辑子元素"（折叠→展开崩溃）
        if (RootCard.Child is Grid oldGrid) oldGrid.Children.Remove(HeaderBar);
        if (ReferenceEquals(RootCard.Child, HeaderBar)) RootCard.Child = null;
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(HeaderBar, 0);
        grid.Children.Add(HeaderBar);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) };
        scroll.Content = TaskList;
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);
        RootCard.Child = grid;
        Grid.SetRow(HeaderBar, 0);
        Grid.SetRow(scroll, 1);
        RefreshTasks();
        _ = FindGrid();
    }

    private Grid? FindGrid() => RootCard.Child as Grid;

    // ===== 可见性（WidgetVisibilityService 驱动；150ms 淡入淡出） =====
    public void SetVisible(bool visible)
    {
        var target = visible ? 1.0 : 0.0;
        if (Math.Abs(Opacity - target) < 0.01) return;
        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(150)) { FillBehavior = FillBehavior.HoldEnd };
        BeginAnimation(OpacityProperty, anim);
        IsHitTestVisible = visible;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        MakeNoActivate();
        RestorePosition();
        Topmost = _settings.Settings.WidgetPinned;
        PinButton.Opacity = _settings.Settings.WidgetPinned ? 1 : 0.45;
    }

    /// <summary>恢复记忆位置（11.1）：物理坐标必须落在现存显示器内，拔显示器/坐标失效 → 回落主屏右下。</summary>
    private void RestorePosition()
    {
        var x = _settings.Settings.WidgetX;
        var y = _settings.Settings.WidgetY;
        if (!double.IsNaN(x) && !double.IsNaN(y) && IsOnAnyScreen(x, y, ActualWidth, ActualHeight))
        {
            Left = x;
            Top = y;
        }
        else
        {
            Left = SystemParameters.WorkArea.Right - Width - 20;
            Top = SystemParameters.WorkArea.Bottom - Height - 20;
            SavePosition();
        }
    }

    private static bool IsOnAnyScreen(double x, double y, double w, double h)
    {
        try
        {
            // 记忆位置的四角/头部任一点落在现存显示器工作区 → 有效
            var probe = new System.Drawing.Point((int)(x + w / 2), (int)(y + 23)); // 头部条中心决定归属
            return System.Windows.Forms.Screen.AllScreens
                .Any(s => s.WorkingArea.Contains(probe) || s.Bounds.Contains(probe));
        }
        catch
        {
            return false;
        }
    }

    private void OnDeactivated(object sender, EventArgs e)
    {
        // WS_EX_NOACTIVATE 下基本不会失焦；保留空实现占位
    }
}
