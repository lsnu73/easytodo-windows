using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using CommunityToolkit.Mvvm.Messaging;
using easyTodo.Core;
using easyTodo.Core.Relations;
using easyTodo.Core.Sync;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;

namespace easyTodo.App.Views;

/// <summary>
/// 桌面小组件覆盖窗（开发文档 11.1）：
/// WS_EX_NOACTIVATE 不抢焦点；按住头部拖动，位置实时保存 + 贴边吸附；
/// 多显示器物理坐标记忆，显示器拔除回落主屏（11.1）；
/// 「—」最小化成胶囊吸附屏幕右缘（点击恢复，会话级）；图钉切换置顶；显示范围由设置页控制；
/// 可见性切换带 150ms 淡入淡出。
/// </summary>
public partial class DesktopWidgetWindow : Window
{
    private readonly SettingsStore _settings;
    private readonly TodoService _service;
    private readonly TimeProvider _clock;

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

    /// <summary>行数据：圆圈的完成目标、单行标题与右侧时间信息。</summary>
    private sealed record WidgetRow(Guid CompleteId, string Title, string Meta);

    private void MakeNoActivate()
    {
        // WS_EX_NOACTIVATE：点组件不抢前台（可见性策略的前提，11.2）
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const uint SWP_NOSENDCHANGING = 0x0400;
    private static readonly IntPtr HwndTop = IntPtr.Zero;
    private static readonly IntPtr HwndTopmost = new(-1);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr hwndInsertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>窗口句柄（窗口显示后可用）。</summary>
    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    public void ApplyPinned(bool pinned)
    {
        Topmost = pinned;
        PinButton.Opacity = pinned ? 1 : 0.45;
    }

    /// <summary>把窗口抬回上层（不激活、不移动）：ZposDesktop 在非显示桌面状态下会把注册窗口压到 Z 序最底层，
    /// 图钉置顶时抬到 topmost，否则抬到普通窗口之上。</summary>
    public void RaiseToTop(bool topmost)
    {
        var hwnd = Handle;
        if (hwnd == IntPtr.Zero) return;
        if (Topmost != topmost) Topmost = topmost;
        SetWindowPos(hwnd, topmost ? HwndTopmost : HwndTop, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_NOSENDCHANGING);
    }

    /// <summary>窗口若被最小化则还原：ZposDesktop 只能调 Z 序，最小化窗口无法保持在桌面之上。</summary>
    public void EnsureRestored()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
    }

    public void RefreshTasks()
    {
        var today = _clock.GetLocalNow().LocalDateTime.Date;
        var all = _service.All();

        // 查询范围（11.3）：只显示今天到期的 Active 任务，未定时待办不进组件；
        // 列表限高约 5 行，超出滚轮查看（④）
        var candidates = WidgetTaskFilter.TodayCandidates(all, today);

        // 分步折叠（②）：候选集中「有未完成 Step 子任务」的父任务折叠成一行；
        // 无子步骤或全部子步骤已完成的父任务按普通行显示（圆圈完成父任务本身）
        var foldedParents = candidates
            .Where(t => StepCurrentSelector.Current(t, all) is not null)
            .Select(t => t.Id)
            .ToHashSet();

        var rows = new List<WidgetRow>(candidates.Count);
        foreach (var t in candidates)
        {
            // 被折叠父任务的 Step 子任务不再单独成行（跳过）；
            // 父不在候选集（如父到期日非今天）时 Step 子任务按普通行兜底显示，避免数据在组件里消失
            if (t.Kind == TaskKind.Step && t.ParentTaskId is Guid pid && foldedParents.Contains(pid))
                continue;

            var current = StepCurrentSelector.Current(t, all);
            if (current is { } found)
            {
                // 折叠行仍显示当前步骤，标题与时间保持同一行。
                var (step, index, total) = found;
                rows.Add(new WidgetRow(step.Id, $"第 {index}/{total} 步 · {step.Title}",
                    BuildMeta(step.DueAt, step.ReminderAt)));
            }
            else
            {
                rows.Add(new WidgetRow(t.Id, t.Title, BuildMeta(t.DueAt, t.ReminderAt)));
            }
        }

        TaskList.ItemsSource = rows;

        // 胶囊数字（⑥）：未完成待办数 = 组件查询范围内的 Active 任务数（折叠前口径），随刷新同步
        PillCount.Text = candidates.Count.ToString();
    }

    /// <summary>到期时间与相对提醒时间；提醒不展示具体时钟时间。</summary>
    private static string BuildMeta(DateTimeOffset? dueAt, DateTimeOffset? reminderAt)
    {
        var parts = new List<string>(2);
        if (dueAt is { } due) parts.Add(due.LocalDateTime.ToString("HH:mm"));
        if (reminderAt is { } reminder)
        {
            parts.Add(dueAt is null
                ? "提醒"
                : BuildReminderLabel(dueAt.Value, reminder));
        }
        return string.Join(" · ", parts);
    }

    private static string BuildReminderLabel(DateTimeOffset dueAt, DateTimeOffset reminderAt)
    {
        var minutes = (int)Math.Ceiling(Math.Abs((dueAt - reminderAt).TotalMinutes));
        if (minutes == 0) return "准时";
        var amount = minutes >= 1440 && minutes % 1440 == 0
            ? $"{minutes / 1440}天"
            : minutes >= 60 && minutes % 60 == 0
                ? $"{minutes / 60}小时"
                : $"{minutes}分钟";
        return reminderAt < dueAt ? $"提前{amount}" : $"延后{amount}";
    }

    /// <summary>圆圈点击完成（③）：普通行完成该任务、分步行完成当前步骤；写路径统一走 TodoService。</summary>
    private async void OnRowCircleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // 圆圈已消费点击，不让事件继续冒泡
        if (sender is FrameworkElement { Tag: WidgetRow row })
        {
            try
            {
                // CompleteAsync 内部：改状态 → 刷 UpdatedAt → Save → TasksChangedMessage → 本窗自动刷新
                await _service.CompleteAsync(row.CompleteId);
            }
            catch
            {
                // 收敛：完成失败不打断组件（不弹窗不崩溃）；列表下次刷新自然还原
            }
        }
    }

    // ===== 拖动 + 位置记忆 + 贴边吸附 =====
    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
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

    /// <summary>组件中心所在的显示器工作区（返回 DIP 坐标）：WinForms Screen 返回物理像素，WPF Left/Top 是 DIP——
    /// 必须按窗口 DPI 双向换算；缩放 ≠100% 时旧实现把物理值当 DIP 直接赋给 Left/Top，
    /// 贴右缘的胶囊会定位到屏幕外（胶囊消失根因）。多显示器；拿不到 → 主屏。</summary>
    private Rect CurrentWorkArea()
    {
        try
        {
            var center = new Point(Left + ActualWidth / 2, Top + ActualHeight / 2);
            var toDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice;
            var probe = toDevice is { } td ? td.Transform(center) : center; // 中心点换物理像素再找显示器
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)probe.X, (int)probe.Y));
            return DeviceRectToDip(screen.WorkingArea);
        }
        catch
        {
            return new Rect(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Top,
                SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
        }
    }

    /// <summary>物理像素矩形 → DIP（按窗口 DPI；拿不到变换 → 原样返回）。</summary>
    private Rect DeviceRectToDip(System.Drawing.Rectangle physical)
    {
        var fallback = new Rect(physical.X, physical.Y, physical.Width, physical.Height);
        if (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice is not { } fromDevice)
            return fallback;
        var tl = fromDevice.Transform(new Point(physical.Left, physical.Top));
        var br = fromDevice.Transform(new Point(physical.Right, physical.Bottom));
        return new Rect(tl, br);
    }

    private void SavePosition()
    {
        // 胶囊态不落盘：防止贴右缘的胶囊坐标污染 WidgetX/Y 记忆位置（恢复完整卡片时才写）
        if (_minimized) return;
        _settings.Settings.WidgetX = Left;
        _settings.Settings.WidgetY = Top;
        _settings.Save();
    }

    // ===== 最小化成胶囊（⑥） =====
    private bool _minimized;
    private double _restoreLeft, _restoreTop, _restoreWidth, _restoreHeight;
    private const double PillWidth = 40;
    private const double PillHeight = 88;

    /// <summary>头部「—」：最小化成胶囊（原「折叠成条」改为胶囊吸附右缘）。</summary>
    private void OnMinimizeClick(object sender, RoutedEventArgs e) => MinimizeToPill();

    /// <summary>头部「🏠」：唤回主界面。</summary>
    private void OnHomeClick(object sender, RoutedEventArgs e) => (Application.Current as App)?.ShowMainWindow();

    /// <summary>最小化：记住完整卡片几何 → 切到胶囊 → 缩窗并吸附所在显示器工作区右缘。会话级，不落盘。</summary>
    private void MinimizeToPill()
    {
        if (_minimized) return;
        _minimized = true;

        // 记住完整卡片的 Left/Top/Width/Height，恢复时按此还原
        _restoreLeft = Left;
        _restoreTop = Top;
        _restoreWidth = ActualWidth;
        _restoreHeight = ActualHeight;

        // 先按原几何取所在显示器工作区（缩窗后中心点会变，取错显示器）
        var area = CurrentWorkArea();
        RootCard.Visibility = Visibility.Collapsed;
        MinimizePill.Visibility = Visibility.Visible;
        Width = PillWidth;
        Height = PillHeight;
        // 默认右缘吸附（任务5⑥），Top 保持原值并 clamp 进工作区；用户曾拖拽停放 → 沿用停放处不跳回右缘
        if (_pillLeft is { } pl && _pillTop is { } pt)
        {
            Left = Clamp(pl, area.Left, area.Right - Width);
            Top = Clamp(pt, area.Top, area.Bottom - Height);
        }
        else
        {
            Left = Math.Max(area.Left, area.Right - Width - SnapGap);
            Top = Math.Min(Math.Max(_restoreTop, area.Top), Math.Max(area.Top, area.Bottom - Height));
        }
        WidgetLog.Write($"胶囊定位：工作区 {area.Width:0}×{area.Height:0}，记住的位置 ({_restoreLeft:0}, {_restoreTop:0})，尺寸 {_restoreWidth:0}×{_restoreHeight:0}，本次落位 ({Left:0}, {Top:0})");
    }

    // ===== 胶囊拖拽（按住超 4px 进入拖拽，贴最近边缘滑行；未拖拽松开 = 点击恢复） =====
    private bool _pillPressed;   // 按下中（尚未判定拖拽/点击）
    private bool _pillDragging;  // 已进入拖拽
    private Point _pillPressCursorScreen;        // 按下时光标（屏幕 DIP）
    private double _pillGrabOffsetX, _pillGrabOffsetY; // 按下时抓取偏移（光标→窗口左上）
    private double? _pillLeft, _pillTop;         // 拖拽停放处：下次最小化沿用，不再跳回右缘

    private const double PillDragThreshold = 4;

    /// <summary>光标屏幕位置换算成 DIP：拖拽位移绝不能用窗口相对坐标（窗口自己每帧都在动，
    /// 反馈环会让胶囊半速跟随并振荡——「阻尼感/晃动」根因，与 lore 画布手势坐标坑同类）。</summary>
    private Point CursorScreenDip()
    {
        var p = System.Windows.Forms.Control.MousePosition; // 物理像素
        if (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice is not { } m)
            return new Point(p.X, p.Y);
        return m.Transform(new Point(p.X, p.Y));
    }

    /// <summary>胶囊按下：记录屏幕坐标起点与抓取偏移，捕获鼠标；是否进入拖拽在 MouseMove 判定。</summary>
    private void OnPillPress(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        e.Handled = true;
        _pillPressed = true;
        _pillDragging = false;
        _pillPressCursorScreen = CursorScreenDip();
        _pillGrabOffsetX = _pillPressCursorScreen.X - Left;
        _pillGrabOffsetY = _pillPressCursorScreen.Y - Top;
        MinimizePill.CaptureMouse(); // 按住持续移动手势统一 CaptureMouse（lore 手势约定）
    }

    /// <summary>胶囊拖拽：目标位 = 光标屏幕位 - 抓取偏移（1:1 跟手），再贴最近边缘滑行。</summary>
    private void OnPillMove(object sender, MouseEventArgs e)
    {
        if (!_pillPressed) return;
        var cursor = CursorScreenDip();
        var dx = cursor.X - _pillPressCursorScreen.X;
        var dy = cursor.Y - _pillPressCursorScreen.Y;
        if (!_pillDragging)
        {
            if (Math.Abs(dx) < PillDragThreshold && Math.Abs(dy) < PillDragThreshold) return;
            _pillDragging = true;
        }
        var area = CurrentWorkArea();
        var targetLeft = cursor.X - _pillGrabOffsetX;
        var targetTop = cursor.Y - _pillGrabOffsetY;
        // 胶囊中心到四边距离取最近者贴边：沿该边滑行，另一轴跟随光标并 clamp 进工作区
        var centerX = targetLeft + Width / 2;
        var centerY = targetTop + Height / 2;
        var dLeft = Math.Abs(centerX - (area.Left + Width / 2));
        var dRight = Math.Abs(area.Right - Width / 2 - centerX);
        var dTop = Math.Abs(centerY - (area.Top + Height / 2));
        var dBottom = Math.Abs(area.Bottom - Height / 2 - centerY);
        var min = Math.Min(Math.Min(dLeft, dRight), Math.Min(dTop, dBottom));
        double left, top;
        if (min == dLeft) { left = area.Left + SnapGap; top = Clamp(targetTop, area.Top, area.Bottom - Height); }
        else if (min == dRight) { left = area.Right - Width - SnapGap; top = Clamp(targetTop, area.Top, area.Bottom - Height); }
        else if (min == dTop) { top = area.Top + SnapGap; left = Clamp(targetLeft, area.Left, area.Right - Width); }
        else { top = area.Bottom - Height - SnapGap; left = Clamp(targetLeft, area.Left, area.Right - Width); }
        Left = left;
        Top = top;
    }

    /// <summary>胶囊松开：未拖拽 = 点击恢复；拖拽过 = 停在贴边处并记住停放位置（下次最小化沿用）。
    /// 收尾顺序 = 先清手势状态再释放捕获（释放会同步触发 LostMouseCapture 兜底，见 lore 手势约定）。</summary>
    private void OnPillRelease(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var wasDragging = _pillDragging;
        _pillPressed = false;
        _pillDragging = false;
        MinimizePill.ReleaseMouseCapture();
        if (wasDragging)
        {
            _pillLeft = Left;
            _pillTop = Top;
            WidgetLog.Write($"胶囊拖拽结束，停放在 ({Left:0}, {Top:0})");
        }
        else
        {
            RestoreFromPill();
        }
    }

    /// <summary>捕获意外丢失（弹窗打断等）兜底清状态，避免拖拽卡死。</summary>
    private void OnPillLostCapture(object sender, MouseEventArgs e)
    {
        _pillPressed = false;
        _pillDragging = false;
    }

    private static double Clamp(double value, double min, double max)
        => Math.Min(Math.Max(value, min), Math.Max(min, max));

    private void RestoreFromPill()
    {
        if (!_minimized) return;
        _minimized = false;

        // 先尺寸后定位：Left/Top 的屏幕归属与贴边判断依赖完整卡片尺寸
        Width = _restoreWidth;
        Height = _restoreHeight;
        Left = _restoreLeft;
        Top = _restoreTop;
        MinimizePill.Visibility = Visibility.Collapsed;
        RootCard.Visibility = Visibility.Visible;
        SavePosition(); // 还原后的完整卡片位置重新持久化
        WidgetLog.Write($"胶囊恢复为完整卡片，位置 ({Left:0}, {Top:0})，尺寸 {Width:0}×{Height:0}");
    }

    private void OnTogglePin(object sender, RoutedEventArgs e)
    {
        var settings = _settings.Settings;
        settings.WidgetPinned = !settings.WidgetPinned;
        ApplyPinned(settings.WidgetPinned);
        _settings.Save();
    }

    // ===== 可见性（WidgetVisibilityService 驱动；150ms 淡入淡出） =====
    public void SetVisible(bool visible)
    {
        var target = visible ? 1.0 : 0.0;
        if (Math.Abs(Opacity - target) < 0.01) return;
        BeginAnimation(OpacityProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            Opacity = target;
            IsHitTestVisible = visible;
            return;
        }
        var anim = new DoubleAnimation(target, PaperMotion.Scale(TimeSpan.FromMilliseconds(150))) { FillBehavior = FillBehavior.HoldEnd };
        BeginAnimation(OpacityProperty, anim);
        IsHitTestVisible = visible;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        MakeNoActivate();
        RestorePosition();
        ApplyPinned(_settings.Settings.WidgetPinned);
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

    private bool IsOnAnyScreen(double x, double y, double w, double h)
    {
        try
        {
            // 头部条中心决定归属：DIP → 物理像素再比对（WinForms Screen 是物理坐标，混用会误判显示器归属）
            var toDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice;
            var probeDip = new Point(x + w / 2, y + 23);
            var probe = toDevice is { } td ? td.Transform(probeDip) : probeDip;
            var p = new System.Drawing.Point((int)probe.X, (int)probe.Y);
            return System.Windows.Forms.Screen.AllScreens
                .Any(s => s.WorkingArea.Contains(p) || s.Bounds.Contains(p));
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
