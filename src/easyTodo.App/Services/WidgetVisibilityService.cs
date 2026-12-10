using System.Windows.Threading;
using easyTodo.App.Infrastructure;
using easyTodo.App.Views;
using easyTodo.Core;

namespace easyTodo.App.Services;

/// <summary>
/// 桌面组件可见性策略：关闭时完全停用；开启后可选择所有应用前台都显示，或仅在桌面显示。
/// 隐藏延迟用于吸收桌面壳浮层造成的瞬时前台切换。
/// Win+D（显示桌面）由 ZposDesktop 的桌面状态回调补齐：显示桌面期间组件强制显示，退出后回到前台判定；
/// 库在非显示桌面状态下会把注册窗口压到 Z 序最底层，每次它重排之后按现有设置把窗口抬回上层。
/// </summary>
public sealed class WidgetVisibilityService
{
    private static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(2);

    private readonly SettingsStore _settings;
    private readonly TodoService _service;
    private readonly ForegroundWatcher _watcher;
    private readonly DesktopZOrderService? _zOrder;
    private DesktopWidgetWindow? _widget;
    private DispatcherTimer? _reconcile;
    private DispatcherTimer? _hideDelay;
    private bool _visible;
    private bool _reassertOnNextTick;

    public WidgetVisibilityService(
        SettingsStore settings,
        TodoService service,
        ForegroundWatcher watcher,
        DesktopZOrderService? zOrder = null)
    {
        _settings = settings;
        _service = service;
        _watcher = watcher;
        _zOrder = zOrder;
        _watcher.ForegroundChanged += OnForegroundChanged;
        if (_zOrder is not null) _zOrder.ShowingDesktopChanged += OnShowingDesktopChanged;
    }

    public void Start() => Refresh();

    /// <summary>设置页变更后立即创建、关闭或更新组件。</summary>
    public void Refresh()
    {
        var settings = _settings.Settings;
        if (!settings.WidgetEnabled)
        {
            Stop();
            return;
        }

        if (_widget is null)
        {
            _widget = new DesktopWidgetWindow(_settings, _service);
            _widget.Show();
            SubscribeShellEvents();
            RegisterWidget();
            _watcher.Start();
            _reconcile ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _reconcile.Tick -= OnReconcileTick;
            _reconcile.Tick += OnReconcileTick;
            _reconcile.Start();
            WidgetLog.Write("可见性服务启动，组件窗口已创建");
        }

        _hideDelay?.Stop();
        _widget.ApplyPinned(settings.WidgetPinned);
        ApplyVisibility();
    }

    private void OnReconcileTick(object? sender, EventArgs e)
    {
        _watcher.PollOnce();
        // 库在休眠恢复后会延迟 1 秒重排窗口，下一拍再抬一次兜住它
        if (!_reassertOnNextTick) return;
        _reassertOnNextTick = false;
        ReassertZOrder();
    }

    private void Stop()
    {
        _hideDelay?.Stop();
        _reconcile?.Stop();
        UnsubscribeShellEvents();
        if (_widget is not null) _zOrder?.Unregister(_widget.Handle);
        _widget?.Close();
        _widget = null;
        _visible = false;
        _reassertOnNextTick = false;
        _watcher.Stop();
        WidgetLog.Write("可见性服务停止，组件窗口已关闭");
    }

    /// <summary>把组件窗口交给 ZposDesktop 托管，Win+D 显示桌面时保持在桌面之上。</summary>
    private void RegisterWidget()
    {
        if (_zOrder is null || _widget is null) return;
        if (!_zOrder.TryInitialize()) return;
        if (_zOrder.Register(_widget.Handle))
            WidgetLog.Write("组件窗口已注册到 ZposDesktop，显示桌面时保持可见");
    }

    private void ApplyVisibility()
    {
        if (_widget is null) return;
        var settings = _settings.Settings;
        _visible = WidgetVisibilityPolicy.ShouldShow(
            settings.WidgetShowInOtherApps,
            _watcher.IsForegroundDesktop(),
            _zOrder?.IsShowingDesktop == true);
        _widget.SetVisible(_visible);
        ReassertZOrder();
    }

    /// <summary>库把注册窗口压到底层后按现有设置抬回上层（显示桌面期间由库接管）。</summary>
    private void ReassertZOrder()
    {
        if (_widget is null || _zOrder is null || !_zOrder.IsAvailable) return;
        if (!WidgetVisibilityPolicy.ShouldRaise(_visible, _zOrder.IsShowingDesktop)) return;
        _widget.RaiseToTop(_settings.Settings.WidgetPinned);
    }

    private void OnShowingDesktopChanged(bool showingDesktop)
    {
        if (_widget is null || !_settings.Settings.WidgetEnabled) return;
        _widget.Dispatcher.Invoke(() =>
        {
            if (showingDesktop)
            {
                _hideDelay?.Stop();
                _widget.EnsureRestored();
            }
            ApplyVisibility();
        });
    }

    /// <summary>库在这些系统事件里会重排窗口（对应它的 WM_DISPLAYCHANGE / WM_SETTINGCHANGE / 电源恢复）。</summary>
    private void OnShellLayoutChanged(object? sender, EventArgs e)
    {
        if (_widget is null || !_settings.Settings.WidgetEnabled) return;
        _widget.Dispatcher.Invoke(() =>
        {
            _reassertOnNextTick = true;
            ReassertZOrder();
        });
    }

    private void SubscribeShellEvents()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnShellLayoutChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnShellLayoutChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnShellLayoutChanged;
    }

    private void UnsubscribeShellEvents()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnShellLayoutChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnShellLayoutChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnShellLayoutChanged;
    }

    private void OnForegroundChanged(string processName, bool isDesktop)
    {
        if (_widget is null || !_settings.Settings.WidgetEnabled) return;

        _widget.Dispatcher.Invoke(() =>
        {
            if (WidgetVisibilityPolicy.ShouldDeferHide(
                    _settings.Settings.WidgetShowInOtherApps,
                    isDesktop,
                    _zOrder?.IsShowingDesktop == true))
            {
                _hideDelay ??= new DispatcherTimer { Interval = HideDelay };
                _hideDelay.Tick -= OnHideDelayTick;
                _hideDelay.Tick += OnHideDelayTick;
                _hideDelay.Stop();
                _hideDelay.Start();
            }
            else
            {
                _hideDelay?.Stop();
                ApplyVisibility();
            }
        });
    }

    private void OnHideDelayTick(object? sender, EventArgs e)
    {
        _hideDelay?.Stop();
        if (_widget is null || !_settings.Settings.WidgetEnabled) return;
        ApplyVisibility();
    }
}
