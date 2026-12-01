using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace easyTodo.App.Infrastructure;

/// <summary>通知浮层（WPF Popup / 无边框信纸窗口）默认带 WS_EX_TOOLWINDOW，
/// Task View（Win+Tab）不会把它们收进主窗分组，导致主窗隐藏后浮层仍留在切换界面上。
/// 去掉工具窗样式并挂上主窗 owner，使浮层随主窗一起分组、隐藏，同时不占任务栏与 Alt+Tab。</summary>
internal static class WindowTaskViewSupport
{
    private const int GwlExStyle = -20;
    private const int GwlpOwner = -8;
    private const long WsExToolWindow = 0x00000080;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    public static void FollowOwner(Window window, Window owner)
    {
        FollowOwner(new WindowInteropHelper(window).Handle, new WindowInteropHelper(owner).Handle);
    }

    public static void FollowOwner(IntPtr hwnd, IntPtr ownerHwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (ownerHwnd != IntPtr.Zero && GetWindowLongPtr(hwnd, GwlpOwner) != ownerHwnd)
        {
            SetWindowLongPtr(hwnd, GwlpOwner, ownerHwnd);
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
        var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        if ((exStyle & WsExToolWindow) == 0) return;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(exStyle & ~WsExToolWindow));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static void SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(hWnd, nIndex, value);
        else SetWindowLong32(hWnd, nIndex, value.ToInt32());
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint flags);
}