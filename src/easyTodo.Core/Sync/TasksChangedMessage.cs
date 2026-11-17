using CommunityToolkit.Mvvm.Messaging.Messages;

namespace easyTodo.Core.Sync;

/// <summary>
/// 任务集变化广播（开发文档 5.1）：列表 / 日历 / 桌面组件 / SyncTrigger 共享同一通知。
/// </summary>
public sealed class TasksChangedMessage : ValueChangedMessage<int>
{
    public TasksChangedMessage() : base(0)
    {
    }
}
