using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace easyTodo.App.Services;

/// <summary>
/// 前台窗口切换监听（开发文档 11.2）：SetWinEventHook(EVENT_SYSTEM_FOREGROUND) 事件驱动。
/// 三级降级：事件 → 500ms GetForegroundWindow 轮询 → 常显（绝不因可见性逻辑崩溃）。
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
        }
        catch (Exception ex)
        {
            Warn($"前台钩子安装失败，降级 500ms 轮询?：{ex.Message}");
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
        var last = IntPtr.Zero;
        _pollTimer.Tick += (_, _) =>
        {
            var current = GetForegroundWindow();
            if (current == last) return;
            last = current;
            Report(current);
        };
        _pollTimer.Start();
    }

    /// <summary>报告前台窗口信息。</summary>
    public void Report(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        var isDesktop = hwnd == GetShellWindow();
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
        ForegroundChanged?.Invoke(processName, isDesktop);
    }

    private static void Warn(string message) =>
        Console.WriteLine($"[easyTodo][widget] {message}  ({DateTimeOffset.Now:HH:mm:ss})");

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
        _pollTimer?.Stop();
    }
}
