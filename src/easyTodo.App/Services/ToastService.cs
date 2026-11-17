namespace easyTodo.App.Services;

/// <summary>
/// 系统通知（开发文档 10.2，P2）。? 现状：Microsoft.Toolkit.Uwp.Notifications 7.1.3 的 Compat/Show
/// 类型在本工程 TFM（net10.0-windows）下不可编译，已整体降级——到期提醒一律走应用内弹窗
/// （见 ReminderScheduler + ReminderPopupWindow）。
/// 待办：Velopack 安装器创建开始菜单快捷方式（应用身份）后，重新评估 Toolkit / WinRT 通知方案并接线
/// 按钮激活协议（action=complete&id=… / action=snooze&id=…&minutes=10）。
/// </summary>
public sealed class ToastService
{
    public bool Available => false;

    public ToastService(ReminderScheduler scheduler)
    {
        Console.WriteLine("[easyTodo][toast] 系统 Toast 暂不可用，使用应用内弹窗（? 待 Velopack 应用身份后接线）");
    }

    public void ShowReminder(string title, Guid taskId)
    {
        // 预留：未来在此发系统 Toast；当前应用内弹窗由 ReminderScheduler.ReminderDue 直接触发
    }
}
