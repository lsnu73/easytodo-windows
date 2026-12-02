namespace easyTodo.App.Services;

public enum ReminderScanAction
{
    Popup,
    NotificationCenter,
    Skip,
}

/// <summary>
/// 到期提醒的落点判定（纯函数）：应用运行中弹桌面提醒；应用未运行的启动补偿写入通知中心。
/// 启动补偿保留 7 天与通知记录一致；运行期仍按 24h 防骚扰。
/// </summary>
public static class ReminderScanPolicy
{
    public static readonly TimeSpan StartupWindow = TimeSpan.FromDays(7);
    public static readonly TimeSpan RunningWindow = TimeSpan.FromHours(24);

    public static ReminderScanAction Classify(TimeSpan age, bool startup)
    {
        if (age < TimeSpan.Zero) return startup ? ReminderScanAction.NotificationCenter : ReminderScanAction.Popup;
        return startup
            ? age > StartupWindow ? ReminderScanAction.Skip : ReminderScanAction.NotificationCenter
            : age > RunningWindow ? ReminderScanAction.Skip : ReminderScanAction.Popup;
    }
}