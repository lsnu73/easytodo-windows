using System.Windows.Threading;
using easyTodo.App.Views;
using easyTodo.Core;

namespace easyTodo.App.Services;

/// <summary>
/// 桌面组件可见性策略：关闭时完全停用；开启后可选择所有应用前台都显示，或仅在桌面显示。
/// 隐藏延迟用于吸收桌面壳浮层造成的瞬时前台切换。
/// </summary>
public sealed class WidgetVisibilityService
{
    private static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(2);

    private readonly SettingsStore _settings;
    private readonly TodoService _service;
    private readonly ForegroundWatcher _watcher;
    private DesktopWidgetWindow? _widget;
    private DispatcherTimer? _reconcile;
    private DispatcherTimer? _hideDelay;

    public WidgetVisibilityService(SettingsStore settings, TodoService service, ForegroundWatcher watcher)
    {
        _settings = settings;
        _service = service;
        _watcher = watcher;
        _watcher.ForegroundChanged += OnForegroundChanged;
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
            _watcher.Start();
            _reconcile ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _reconcile.Tick -= OnReconcileTick;
            _reconcile.Tick += OnReconcileTick;
            _reconcile.Start();
            WidgetLog.Write("可见性服务启动，组件窗口已创建");
        }

        _hideDelay?.Stop();
        _widget.ApplyPinned(settings.WidgetPinned);
        _widget.SetVisible(settings.WidgetShowInOtherApps || _watcher.IsForegroundDesktop());
    }

    private void OnReconcileTick(object? sender, EventArgs e) => _watcher.PollOnce();

    private void Stop()
    {
        _hideDelay?.Stop();
        _reconcile?.Stop();
        _widget?.Close();
        _widget = null;
        _watcher.Stop();
        WidgetLog.Write("可见性服务停止，组件窗口已关闭");
    }

    private void OnForegroundChanged(string processName, bool isDesktop)
    {
        if (_widget is null || !_settings.Settings.WidgetEnabled) return;

        if (_settings.Settings.WidgetShowInOtherApps)
        {
            _widget.Dispatcher.Invoke(() =>
            {
                _hideDelay?.Stop();
                _widget.SetVisible(true);
            });
            return;
        }

        _widget.Dispatcher.Invoke(() =>
        {
            if (isDesktop)
            {
                _hideDelay?.Stop();
                WidgetLog.Write($"前台 {processName} 是桌面，立即显示组件并取消待执行的隐藏");
                _widget.SetVisible(true);
            }
            else
            {
                WidgetLog.Write($"前台 {processName} 不是桌面，{HideDelay.TotalSeconds:0} 秒后隐藏组件");
                if (_hideDelay is null)
                {
                    _hideDelay = new DispatcherTimer { Interval = HideDelay };
                    _hideDelay.Tick += (_, _) => HideDelayElapsed();
                }
                _hideDelay.Stop();
                _hideDelay.Start();
            }
        });
    }

    private void HideDelayElapsed()
    {
        _hideDelay?.Stop();
        if (_widget is null || !_settings.Settings.WidgetEnabled || _settings.Settings.WidgetShowInOtherApps) return;
        if (_watcher.IsForegroundDesktop())
        {
            WidgetLog.Write("隐藏等待到期，前台已回到桌面，取消隐藏并保持显示");
            _widget.SetVisible(true);
            return;
        }
        WidgetLog.Write("隐藏等待到期，前台仍是普通应用，隐藏组件");
        _widget.SetVisible(false);
    }
}
