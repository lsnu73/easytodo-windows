using System.Windows;

namespace easyTodo.App.Services;

/// <summary>应用退出原因，用于退出日志。</summary>
public enum ExitReason
{
    Unknown,
    TrayClose,
    TrayRestart,
    UpdateRestart,
    SaveFailure,
    SecondInstance,
    SystemShutdown,
    SystemLogoff,
    UnhandledException,
}

/// <summary>退出原因文案（纯函数）。</summary>
public static class ExitReasonText
{
    public static string Describe(ExitReason reason) => reason switch
    {
        ExitReason.TrayClose => "用户从托盘菜单关闭软件",
        ExitReason.TrayRestart => "用户从托盘菜单重启软件",
        ExitReason.UpdateRestart => "安装更新后重启",
        ExitReason.SaveFailure => "任务保存失败后由用户关闭软件",
        ExitReason.SecondInstance => "检测到已有实例，本次启动退出",
        ExitReason.SystemShutdown => "Windows 关机",
        ExitReason.SystemLogoff => "Windows 注销",
        ExitReason.UnhandledException => "未处理异常终止",
        _ => "未知原因",
    };

    public static ExitReason FromSessionEnding(ReasonSessionEnding reason) =>
        reason == ReasonSessionEnding.Logoff ? ExitReason.SystemLogoff : ExitReason.SystemShutdown;
}