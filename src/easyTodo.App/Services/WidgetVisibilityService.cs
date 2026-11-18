using System.Windows;
using easyTodo.App.Views;
using easyTodo.Core;

namespace easyTodo.App.Services;

/// <summary>
/// 桌面组件可见性策略（开发文档 11.2）：默认仅桌面显示——
/// 前台是桌面/easyTodo 自身 → 显示；其他应用 → 隐藏（Opacity 0 + IsHitTestVisible=false，不销毁窗口）。
/// 钉住（WidgetPinned）覆盖策略；开关关闭（HideWhenOtherAppActive=false）→ 常显。
/// 兜底链：WinEventHook → 500ms 轮询 → 常显 + warning（ForegroundWatcher 内部处理前两级）。
/// </summary>
public sealed class WidgetVisibilityService
{
    private readonly SettingsStore _settings;
    private readonly TodoService _service;
    private readonly ForegroundWatcher _watcher;
    private DesktopWidgetWindow? _widget;

    public WidgetVisibilityService(SettingsStore settings, TodoService service, ForegroundWatcher watcher)
    {
        _settings = settings;
        _service = service;
        _watcher = watcher;
        _watcher.ForegroundChanged += OnForegroundChanged;
    }

    /// <summary>创建组件窗并开始监听（UI 线程调用，App 启动时）。</summary>
    public void Start()
    {
        _widget = new DesktopWidgetWindow(_settings, _service);
        _widget.Show();
        _watcher.Start();
    }

    /// <summary>设置页开关变更后立即应用（钉住/常显直接显示；未钉走策略者等下次前台事件纠正）。</summary>
    public void Refresh()
    {
        if (_widget is null) return;
        var settings = _settings.Settings;
        var show = settings.WidgetPinned || !settings.WidgetHideWhenOtherAppActive;
        _widget.Dispatcher.Invoke(() =>
        {
            _widget.SetVisible(true);
            _widget.ApplyPinned(settings.WidgetPinned);
        });
    }

    private void OnForegroundChanged(string processName, bool isDesktop)
    {
        if (_widget is null) return;

        var settings = _settings.Settings;
        if (settings.WidgetPinned || !settings.WidgetHideWhenOtherAppActive)
        {
            _widget.Dispatcher.Invoke(() => _widget.SetVisible(true));
            return;
        }

        // 桌面层（Win+D / GetShellWindow）或 easyTodo 自身进程 → 显示；其余隐藏
        var show = isDesktop || processName.Contains("easytodo");
        _widget.Dispatcher.Invoke(() => _widget.SetVisible(show));
    }
}
