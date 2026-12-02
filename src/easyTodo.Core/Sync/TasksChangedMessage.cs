using CommunityToolkit.Mvvm.Messaging.Messages;

namespace easyTodo.Core.Sync;

/// <summary>
/// 任务集变化广播（开发文档 5.1）：列表 / 日历 / 桌面组件 / SyncTrigger 共享同一通知。
/// 同步远端应用后的刷新带有标记，避免被同步桥再次识别为本地变更。
/// </summary>
public sealed class TasksChangedMessage : ValueChangedMessage<int>
{
    public TasksChangedMessage(bool fromSync = false) : base(0) => FromSync = fromSync;

    public bool FromSync { get; }
}