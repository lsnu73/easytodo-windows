namespace easyTodo.App.Services;

/// <summary>托盘菜单文案：纯函数，便于回归测试。</summary>
public static class TrayMenuText
{
    public const string ShowMainWindow = "显示主窗";
    public const string CloseApp = "关闭软件";
    public const string RestartApp = "重启软件";

    public static string PairingCodeItem(string? code) =>
        string.IsNullOrWhiteSpace(code) ? "配对码 已停止" : $"配对码 {code}";

    public static string PairingCodeDialog(string code) =>
        $"局域网配对码：{code}{Environment.NewLine}客户端在「设置 → 同步连接」输入此码完成配对。";
}