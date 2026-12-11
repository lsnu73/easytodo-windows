using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.ViewModels;

/// <summary>
/// 列表纸「逾期」分组判定（纯函数）：未完成、未删除，且实际展示时间早于当前时刻。
/// 逾期不再把时间芯片染红，而是归入纸张顶部的「逾期」分类。
/// </summary>
public static class OverdueGroupPolicy
{
    public const string Header = "逾期";

    public static bool Belongs(DateTimeOffset? effectiveDue, TaskStatus status, bool deleted, DateTimeOffset now) =>
        !deleted && status == TaskStatus.Active && effectiveDue is { } due && due < now;
}