using easyTodo.Core.Models;
using easyTodo.Core.TimeParsing;

namespace easyTodo.App.Ai;

/// <summary>AI 生成任务的提醒策略归一：用户明确说了提醒方式（准时 / 提前N分钟·小时·天）就用本地规则解析结果；
/// 没说时，有截止时间默认准时，没有时间则不提醒（无基准时刻，提醒无法推导）。</summary>
public static class AiReminderPolicy
{
    public static ReminderRule? Resolve(ReminderHint? localHint, DateTimeOffset? dueAt) =>
        localHint?.ToRule() ?? (dueAt is null ? null : new ReminderRule(ReminderMode.OnTime));
}
