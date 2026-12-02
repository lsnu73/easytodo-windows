using System.Drawing;
using System.Windows;
using Application = System.Windows.Application;
using System.Windows.Forms;
using Microsoft.Win32;

namespace easyTodo.App.Services;

/// <summary>
/// 托盘常驻（开发文档 10.1 / P0 验收）：关主窗 ≠ 退出；托盘菜单 显示主窗 / 配对码 / 关闭软件 / 重启软件。
/// 用 WinForms NotifyIcon（无第三方依赖）。图标取应用资源 Assets/app.ico，加载失败回退系统默认。
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private NotifyIcon? _icon;

    public void Initialize(Action showMainWindow, Func<string?>? pairingCode = null,
        Action? restartApp = null, Action? closeApp = null)
    {
        if (_icon is not null) return;

        _icon = new NotifyIcon
        {
            Text = "easyTodo · 纸堆待办",
            Visible = true,
            Icon = LoadAppIcon(),
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add(TrayMenuText.ShowMainWindow, null, (_, _) => showMainWindow());
        if (pairingCode is not null)
        {
            var codeItem = new ToolStripMenuItem("配对码");
            codeItem.Click += (_, _) =>
            {
                var code = pairingCode() ?? "已停止";
                System.Windows.MessageBox.Show(TrayMenuText.PairingCodeDialog(code),
                    "easyTodo 同步配对", MessageBoxButton.OK, MessageBoxImage.Information);
            };
            menu.Items.Add(codeItem);
            menu.Opening += (_, _) => codeItem.Text = TrayMenuText.PairingCodeItem(pairingCode());
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(TrayMenuText.CloseApp, null, (_, _) =>
        {
            _icon.Visible = false;
            if (closeApp is not null) closeApp();
            else Application.Current.Shutdown();
        });
        if (restartApp is not null)
            menu.Items.Add(TrayMenuText.RestartApp, null, (_, _) => restartApp());
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => showMainWindow();
    }

    public void Dispose() => _icon?.Dispose();

    private static Icon LoadAppIcon()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (info is not null)
            {
                using var ms = new MemoryStream();
                info.Stream.CopyTo(ms);
                ms.Position = 0;
                // 按系统小图标实际像素（100% 缩放=16，125/150%=20/24）选帧，避免拉伸发虚
                var size = GetSystemMetrics(SM_CXSMICON);
                return new Icon(ms, size, size);
            }
        }
        catch
        {
            // 资源缺失/格式异常时保持托盘可用
        }
        return SystemIcons.Application;
    }

    private const int SM_CXSMICON = 49;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
}
