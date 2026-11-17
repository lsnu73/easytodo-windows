using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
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
/// WS_EX_NOACTIVATE 不抢焦点；按住头部拖动，位置实时保存；贴边吸附 ?（未做）；
/// 可折叠成条；图钉切换置顶（覆盖可见性策略）。
/// </summary>
public partial class DesktopWidgetWindow : Window
{
    private readonly SettingsStore _settings;
    private readonly TodoService _service;
    private bool _collapsed;

    public DesktopWidgetWindow(SettingsStore settings, TodoService service)
    {
        InitializeComponent();
        _settings = settings;
        _service = service;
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

    public void RefreshTasks()
    {
        var today = DateTime.Today;
        var tasks = _service.All()
            .Where(t => t.DeletedAt is null && t.Status == TaskStatus.Active &&
                        (t.DueAt is null || t.DueAt.Value.LocalDateTime.Date == today))
            .OrderBy(t => t.DueAt)
            .Take(12)
            .ToList();
        TaskList.ItemsSource = tasks.Select(t => new { t.Title }).ToList();
    }

    // ===== 拖动 + 位置记忆 =====
    private void OnHeaderDrag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState != System.Windows.Input.MouseButtonState.Pressed) return;
        try
        {
            DragMove();
            SavePosition();
        }
        catch (InvalidOperationException)
        {
            // DragMove 在非按下期间调用会抛——忽略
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
        // 折叠后还原：重建内容树（列表数据在 RefreshTasks 重新拉取）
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

    // ===== 可见性（WidgetVisibilityService 驱动） =====
    public void SetVisible(bool visible)
    {
        var targetOpacity = visible ? 1.0 : 0.0;
        if (Math.Abs(Opacity - targetOpacity) < 0.01) return;
        Opacity = targetOpacity;
        IsHitTestVisible = visible;
        // ? 150ms 淡出动画未做（直接切换），见功能文档已知限制
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        MakeNoActivate();
        // 恢复记忆位置；无效值（NaN）→ 主屏右下
        if (!double.IsNaN(_settings.Settings.WidgetX) && !double.IsNaN(_settings.Settings.WidgetY))
        {
            Left = _settings.Settings.WidgetX;
            Top = _settings.Settings.WidgetY;
        }
        else
        {
            Left = SystemParameters.WorkArea.Right - Width - 20;
            Top = SystemParameters.WorkArea.Bottom - Height - 20;
        }
        Topmost = _settings.Settings.WidgetPinned;
        PinButton.Opacity = _settings.Settings.WidgetPinned ? 1 : 0.45;
    }

    private void OnDeactivated(object sender, EventArgs e)
    {
        // WS_EX_NOACTIVATE 下基本不会失焦；保留空实现占位
    }
}
