using Serilog;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace easyTodo.App.Services;

/// <summary>
/// 前台窗口切换监听（开发文档 11.2）：SetWinEventHook(EVENT_SYSTEM_FOREGROUND) 事件驱动。
/// 三级降级：事件 → 500ms GetForegroundWindow 轮询 → 常显（绝不因可见性逻辑崩溃）。
/// 「桌面可见」判定 = 壳窗口（GetShellWindow）或类名属于桌面壳/任务栏/壳浮层（IsDesktopShellClass）。
/// ⚠️ Win+D 明确不在支持范围（2026-11-21 用户定案，见 lore decisions/2026-11-21-WinD返回桌面组件可见性不再支持.md）：
/// Win+D 是「最小化/还原」切换而非前台切换，常不发前台事件且前台句柄不变，识别它需要 IsIconic/状态翻转去重等
/// 一整套机制，实测仍无法稳定区分「Win+D 回桌面」与「还原窗口盖住桌面」，故放弃——组件只跟随前台类名判定。
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0;

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventProc proc, uint idProcess, uint idThread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    private IntPtr _hook = IntPtr.Zero;
    private WinEventProc? _proc;
    private System.Windows.Threading.DispatcherTimer? _pollTimer;
    private bool _pollingFallback;

    /// <summary>前台变化事件（参数：前台窗口句柄、进程名小写、是否桌面层）。</summary>
    public event Action<string, bool>? ForegroundChanged;

    public bool UsingPollingFallback => _pollingFallback;

    public void Start()
    {
        try
        {
            _proc = OnWinEvent;
            _hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
            if (_hook == IntPtr.Zero) throw new Win32Exception("SetWinEventHook 失败");
            WidgetLog.Write("前台窗口事件监听钩子安装成功");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "前台窗口事件监听安装失败，改为 500ms 轮询");
            StartPolling();
        }
    }

    private void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            Report(hwnd);
        }
        catch (Exception ex)
        {
            Warn($"前台处理异常（忽略本次）?：{ex.Message}");
        }
    }

    private void StartPolling()
    {
        _pollingFallback = true;
        _pollTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        // 去重统一走 Report（按 hwnd），此处不再自设 last 变量
        _pollTimer.Tick += (_, _) => Report(GetForegroundWindow());
        _pollTimer.Start();
    }

    private IntPtr _lastHwnd; // 最近一次报告的前台窗口（事件+轮询双路去重）

    /// <summary>轮询对账：前台窗口与上次报告相同则跳过，变了走 Report——
    /// 兜前台事件漏发的一般场景（可见性服务 1s 调一次）。Win+D 不在支持范围（类注释）。</summary>
    public void PollOnce()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == _lastHwnd) return;
        Report(hwnd);
    }

    /// <summary>当前是否「桌面可见」（隐藏延迟到点重判用；不经过 Report/事件，纯查询）。</summary>
    public bool IsForegroundDesktop()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        return hwnd == GetShellWindow() || IsDesktopShellClass(GetWindowClassName(hwnd));
    }

    /// <summary>报告前台窗口信息（同一前台 hwnd 不重复报告）。</summary>
    public void Report(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (hwnd == _lastHwnd) return;
        _lastHwnd = hwnd;
        var className = GetWindowClassName(hwnd);
        var isDesktop = hwnd == GetShellWindow() || IsDesktopShellClass(className);
        string processName;
        try
        {
            _ = GetWindowThreadProcessId(hwnd, out var pid);
            processName = pid == 0 ? "" : Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
        }
        catch
        {
            processName = "";
        }
        WidgetLog.Write(DescribeForeground(processName, className, isDesktop));
        ForegroundChanged?.Invoke(processName, isDesktop);
    }

    /// <summary>前台切换的可读日志句：进程名为主语，窗口类名括注，桌面判定直接说结论。</summary>
    public static string DescribeForeground(string processName, string className, bool isDesktop)
    {
        var who = string.IsNullOrEmpty(processName) ? "未知进程" : processName;
        var shell = isDesktop ? "属于桌面层，组件应显示" : "属于普通应用，组件按显示范围策略处理";
        return string.IsNullOrEmpty(className)
            ? $"前台窗口切换为 {who}，{shell}"
            : $"前台窗口切换为 {who}（窗口类 {className}），{shell}";
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        try
        {
            var sb = new System.Text.StringBuilder(256);
            return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// 桌面壳/任务栏/壳浮层类名名单：Progman/WorkerW = 桌面层；
    /// Shell_TrayWnd/Shell_SecondaryTrayWnd = 任务栏（桌面可见时点任务栏前台落到这里，组件不应消失）；
    /// Windows.UI.Core.CoreWindow = 开始菜单/搜索/操作中心等壳浮层；TopLevelWindowForOverflowXamlIsland = 任务栏角落弹层。
    /// 文件资源管理器窗口类名是 CabinetWClass，不在此列，不会误判成桌面。
    /// </summary>
    private static bool IsDesktopShellClass(string className) =>
        className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "TopLevelWindowForOverflowXamlIsland";

    private static void Warn(string message) => Log.Warning("桌面组件：{Message}", message);

    public void Stop()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
        _pollTimer?.Stop();
        _pollTimer = null;
        _pollingFallback = false;
        _lastHwnd = IntPtr.Zero;
    }

    public void Dispose() => Stop();
}
