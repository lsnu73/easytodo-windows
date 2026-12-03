using easyTodo.Core.Models;
using easyTodo.Core.TimeParsing;

namespace easyTodo.App.Ai;

/// <summary>AI 重复规则归一：优先采用模型给出的有效值，缺失或无法识别时回退本地解析。</summary>
public static class AiRecurrencePolicy
{
    public static RecurrenceRule Resolve(string? modelValue, RecurrenceHint localHint) =>
        modelValue?.Trim().ToLowerInvariant() switch
        {
            "none" => RecurrenceRule.None,
            "daily" or "每天" => RecurrenceRule.Daily,
            "weekly" or "每周" => RecurrenceRule.Weekly,
            "monthly" or "每月" => RecurrenceRule.Monthly,
            "yearly" or "每年" => RecurrenceRule.Yearly,
            "workdays" or "工作日" => RecurrenceRule.WorkdaysOnly,
            "holidays" or "节假日" => RecurrenceRule.HolidaysOnly,
            _ => localHint.ToRule(),
        };
}