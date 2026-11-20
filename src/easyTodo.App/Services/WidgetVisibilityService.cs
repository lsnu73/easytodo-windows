using System.Windows.Threading;
using easyTodo.App.Views;
using easyTodo.Core;

namespace easyTodo.App.Services;

/// <summary>
/// 桌面组件可见性策略（开发文档 11.2 / 任务5⑤ 收紧）：只在「正在看桌面」时显示——
/// 前台是桌面壳（Progman/WorkerW/GetShellWindow）或任务栏/壳浮层（Shell_TrayWnd/CoreWindow 等）→ 显示；
/// 其他任何应用前台（含 easyTodo 自身，用户实测反馈：主页面不应出现组件）→ 隐藏。
/// 钉住（WidgetPinned）覆盖策略；开关关闭（HideWhenOtherAppActive=false）→ 常显。
///
/// 隐藏去抖（2026-11-21 用户实测修复）：显示立即生效，隐藏延迟 HideDelay 且到点按当前前台重判——
/// 任务栏角弹层（XamlIsland）等壳浮层会瞬时抢一下前台，机器上还存在持续焦点风暴
/// （实测每秒 2 次前台抖动），瞬时事件不应把组件闪没；桌面事件会取消挂起的隐藏，
/// 到点时若已回桌面也取消，仍在应用前台才真正隐藏。
/// 事件驱动 + 1s 轮询对账双路：兜前台事件漏发的一般场景（前台 hwnd 未变时 PollOnce 内部直接跳过）。
/// ⚠️ Win+D 明确不在支持范围（2026-11-21 用户定案，见 lore decisions/2026-11-21-WinD返回桌面组件可见性不再支持.md）：
/// 判定只跟随前台类名，不为 Win+D 做任何特殊识别。
/// </summary>
public sealed class WidgetVisibilityService
{
    /// <summary>非桌面前台的隐藏延迟：吸收壳浮层抢前台/焦点风暴的瞬时事件，持续 2s 仍是应用前台才隐藏。</summary>
    private static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(2);

    private readonly SettingsStore _settings;
    private readonly TodoService _service;
    private readonly ForegroundWatcher _watcher;
    private DesktopWidgetWindow? _widget;
    private DispatcherTimer? _reconcile;
    private DispatcherTimer? _hideDelay; // 挂起的延迟隐藏（桌面事件取消，到点重判）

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
        _watcher.PollOnce(); // 启动立即对账一次：easyTodo 自己在前台 → 组件即刻隐藏，不等首个事件
        // 1s 对账轮询：兜前台事件漏发的一般场景；前台未变时 PollOnce 内部跳过
        _reconcile = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _reconcile.Tick += (_, _) => _watcher.PollOnce();
        _reconcile.Start();
        WidgetLog.Write("service: started");
    }

    /// <summary>设置页开关变更后立即应用（钉住/常显直接显示；未钉走策略者等下次前台事件纠正）。</summary>
    public void Refresh()
    {
        if (_widget is null) return;
        var settings = _settings.Settings;
        _widget.Dispatcher.Invoke(() =>
        {
            _hideDelay?.Stop(); // 常显/钉住切换后，挂起的延迟隐藏不能再执行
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
                // 桌面壳/任务栏前台 → 立即显示，并取消挂起的延迟隐藏
                _hideDelay?.Stop();
                WidgetLog.Write($"policy: process=\"{processName}\" isDesktop=True → show=True (cancel pending hide)");
                _widget.SetVisible(true);
            }
            else
            {
                // 非桌面前台 → 延迟隐藏（去抖）：到点按当前前台重判，已回桌面则取消
                WidgetLog.Write($"policy: process=\"{processName}\" isDesktop=False → hide in {HideDelay.TotalSeconds:0}s");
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

    /// <summary>隐藏延迟到点：重判当前前台——已回桌面（壳/任务栏）→ 取消隐藏并显示；仍在应用 → 真隐藏。</summary>
    private void HideDelayElapsed()
    {
        _hideDelay?.Stop();
        if (_widget is null) return;
        if (_watcher.IsForegroundDesktop())
        {
            WidgetLog.Write("policy: hide-delay elapsed, foreground is desktop again → cancel hide");
            _widget.SetVisible(true); // 幂等：多数时候已可见
            return;
        }
        WidgetLog.Write("policy: hide-delay elapsed, still app foreground → show=False");
        _widget.SetVisible(false);
    }
}
