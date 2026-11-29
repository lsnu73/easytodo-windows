using System.Drawing;
using System.Windows;
using Application = System.Windows.Application;
using System.Windows.Forms;
using Microsoft.Win32;

namespace easyTodo.App.Services;

/// <summary>
/// 托盘常驻（开发文档 10.1 / P0 验收）：关主窗 ≠ 退出；托盘菜单 显示主窗 / 测试提醒 / 退出。
/// 用 WinForms NotifyIcon（无第三方依赖）。? 图标暂用系统默认，应用图标（ico 资源）待打包时补。
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private NotifyIcon? _icon;

    public void Initialize(Action showMainWindow, string? pairingCode = null, Action? testReminder = null,
        Action? testNotification = null)
    {
        if (_icon is not null) return;

        _icon = new NotifyIcon
        {
            Text = "easyTodo · 纸堆待办",
            Visible = true,
            Icon = SystemIcons.Application,
        };

        var menu = new ContextMenuStrip();
        if (pairingCode is { } code)
            menu.Items.Add($"配对码 {code}（局域网客户端配对用）", null, (_, _) =>
                System.Windows.MessageBox.Show($"局域网配对码：{code}{Environment.NewLine}客户端输入此码完成配对。",
                    "easyTodo 同步配对", MessageBoxButton.OK, MessageBoxImage.Information));
        menu.Items.Add("显示主窗", null, (_, _) => showMainWindow());
        if (testReminder is not null)
            menu.Items.Add("测试提醒", null, (_, _) => testReminder());
        if (testNotification is not null)
            menu.Items.Add("测试通知", null, (_, _) => testNotification());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) =>
        {
            _icon.Visible = false;
            Application.Current.Shutdown();
        });
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => showMainWindow();
    }

    public void Dispose() => _icon?.Dispose();
}
