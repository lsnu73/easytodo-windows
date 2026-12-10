using System.Runtime.InteropServices;
using Serilog;

namespace easyTodo.App.Services;

/// <summary>
/// ZposDesktop 原生库封装：注册窗口后，Win+D（显示桌面）期间窗口仍保持在桌面之上。
/// 必须在 UI 线程调用——库在调用线程创建隐藏窗口，并靠该线程的消息循环轮询桌面状态。
/// 库缺失或初始化失败时整体降级为无操作，组件退回原有前台可见性策略，绝不因此崩溃。
/// </summary>
public sealed class DesktopZOrderService
{
    private const string DllName = "ZposDesktop.dll";
    private const int NativeShowingDesktop = 1;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void NativeDesktopStateCallback(int state);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, SetLastError = true)]
    private static extern bool ZD_Initialize(IntPtr hInstance);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, SetLastError = true)]
    private static extern bool ZD_RegisterWindow(IntPtr hwnd);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, SetLastError = true)]
    private static extern bool ZD_UnregisterWindow(IntPtr hwnd);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern int ZD_GetDesktopState();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    private static extern void ZD_SetDesktopStateCallback(NativeDesktopStateCallback callback);

    /// <summary>原生回调委托必须长期持有：被 GC 回收后原生侧回调会直接崩溃进程。</summary>
    private readonly NativeDesktopStateCallback _callback;
    private bool _initialized;
    private bool _unavailable;

    public DesktopZOrderService()
    {
        _callback = OnNativeDesktopState;
    }

    /// <summary>桌面状态变化（true = 正在显示桌面）。库不可用时永不触发。</summary>
    public event Action<bool>? ShowingDesktopChanged;

    public bool IsAvailable => _initialized;

    /// <summary>当前是否处于「显示桌面」状态。</summary>
    public bool IsShowingDesktop
    {
        get
        {
            if (!_initialized) return false;
            try
            {
                return ZD_GetDesktopState() == NativeShowingDesktop;
            }
            catch (Exception ex)
            {
                MarkUnavailable(ex);
                return false;
            }
        }
    }

    /// <summary>初始化原生库并挂上桌面状态回调；重复调用只生效一次。</summary>
    public bool TryInitialize()
    {
        if (_initialized) return true;
        if (_unavailable) return false;
        try
        {
            if (!ZD_Initialize(IntPtr.Zero))
            {
                _unavailable = true;
                Log.Warning("桌面组件：ZposDesktop 初始化失败，Win+D 保持可见不可用");
                return false;
            }
            ZD_SetDesktopStateCallback(_callback);
            _initialized = true;
            WidgetLog.Write("ZposDesktop 初始化完成，桌面状态回调已挂载");
            return true;
        }
        catch (Exception ex)
        {
            MarkUnavailable(ex);
            return false;
        }
    }

    public bool Register(IntPtr hwnd)
    {
        if (!_initialized || hwnd == IntPtr.Zero) return false;
        try
        {
            return ZD_RegisterWindow(hwnd);
        }
        catch (Exception ex)
        {
            MarkUnavailable(ex);
            return false;
        }
    }

    public void Unregister(IntPtr hwnd)
    {
        if (!_initialized || hwnd == IntPtr.Zero) return;
        try
        {
            ZD_UnregisterWindow(hwnd);
        }
        catch (Exception ex)
        {
            MarkUnavailable(ex);
        }
    }

    private void OnNativeDesktopState(int state)
    {
        // 原生回调里绝不能抛异常穿透回非托管代码
        try
        {
            ShowingDesktopChanged?.Invoke(state == NativeShowingDesktop);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "桌面组件：处理桌面状态变化失败");
        }
    }

    private void MarkUnavailable(Exception ex)
    {
        _initialized = false;
        _unavailable = true;
        Log.Warning(ex, "桌面组件：ZposDesktop 不可用，Win+D 保持可见降级为原有前台判定");
    }
}
