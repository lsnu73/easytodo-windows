namespace easyTodo.Core.TimeParsing;

using easyTodo.Core.Models;

/// <summary>解析状态（开发文档 6.1）。</summary>
public enum NaturalTimeStatus
{
    /// <summary>识别到时间（可能只有重复/提醒词而无具体时刻）。</summary>
    Parsed,

    /// <summary>识别到时间但落在过去（UI 弹确认"是否设为下周同时刻"，不静默丢弃）。</summary>
    PastTime,

    /// <summary>完全未识别（UI 不填充、回退手动选择器）。</summary>
    NotRecognized,

    /// <summary>歧义表达（? 预留，当前规则引擎未使用）。</summary>
    Ambiguous,
}

/// <summary>
/// 解析结果。开发文档 6.1 定义 Time/MatchedText/Status/Message；
/// 扩展字段（CleanedText/Reminder/Recurrence/ReminderOffset）由交互模型的建任务管线需要（见功能文档已知限制 ?）。
/// </summary>
public sealed record NaturalTimeResult(
    DateTimeOffset? Time,
    string? MatchedText,
    NaturalTimeStatus Status,
    string? Message)
{
    /// <summary>剔除时间词后的剩余文本，作为任务标题。</summary>
    public string CleanedText { get; init; } = string.Empty;

    /// <summary>识别到的提醒策略；null = 未识别到提醒词（有具体时间时默认准时提醒）。</summary>
    public ReminderHint? Reminder { get; init; }

    /// <summary>识别到的重复规则；None = 未识别。</summary>
    public RecurrenceHint Recurrence { get; init; } = RecurrenceHint.None;

    /// <summary>是否显式解析到时刻；只有日期时为 false，调用方应让用户手动选择时间。</summary>
    public bool HasExplicitTime { get; init; }

    /// <summary>命中词在传入文本中的位置（输入区据此分色高亮；位置相对调用方传入的原始字符串）。</summary>
    public IReadOnlyList<NaturalTokenSpan> Tokens { get; init; } = [];
}

/// <summary>提醒词解析结果。</summary>
public sealed record ReminderHint(bool Custom, int CustomAmount, CustomUnit Unit)
{
    public static ReminderHint OnTime { get; } = new(false, 0, CustomUnit.Minute);

    public static ReminderHint Before5Minutes { get; } = new(false, 5, CustomUnit.Minute);

    public static ReminderHint Before1Hour { get; } = new(false, 1, CustomUnit.Hour);
}

public enum CustomUnit
{
    Minute,
    Hour,
    Day,
}

public enum RecurrenceHint
{
    None,
    Daily,
    Weekly,
    Monthly,
    Yearly,
    WorkdaysOnly,
    HolidaysOnly,
}

public static class ReminderHintMapper
{
    /// <summary>识别提示 → 落库提醒规则；null 表示不提醒。</summary>
    public static ReminderRule? ToRule(this ReminderHint? hint) => hint switch
    {
        { Custom: false, CustomAmount: 5, Unit: CustomUnit.Minute } => new ReminderRule(ReminderMode.Before5Minutes),
        { Custom: false, CustomAmount: 1, Unit: CustomUnit.Hour } => new ReminderRule(ReminderMode.Before1Hour),
        { Custom: true } h => new ReminderRule(ReminderMode.Custom, TimeSpan.FromMinutes(h.Unit switch
        {
            CustomUnit.Minute => h.CustomAmount,
            CustomUnit.Hour => h.CustomAmount * 60,
            _ => h.CustomAmount * 24 * 60,
        })),
        { } => new ReminderRule(ReminderMode.OnTime),
        _ => null,
    };
}

/// <summary>重复词识别结果 → 任务字段/展示文本的统一映射（2026-11-22 用户口径「自动设置重复类型」）：
/// 建任务的各入口（列表加栏 / 画布放置 / AI 本地降级）共用同一映射，避免各写一份 switch 漂移。</summary>
public static class RecurrenceHintMapper
{
    /// <summary>识别提示 → 落库的重复规则；None → RecurrenceRule.None。</summary>
    public static RecurrenceRule ToRule(this RecurrenceHint hint) => hint switch
    {
        RecurrenceHint.Daily => RecurrenceRule.Daily,
        RecurrenceHint.Weekly => RecurrenceRule.Weekly,
        RecurrenceHint.Monthly => RecurrenceRule.Monthly,
        RecurrenceHint.Yearly => RecurrenceRule.Yearly,
        RecurrenceHint.WorkdaysOnly => RecurrenceRule.WorkdaysOnly,
        RecurrenceHint.HolidaysOnly => RecurrenceRule.HolidaysOnly,
        _ => RecurrenceRule.None,
    };

    /// <summary>识别提示 → 中文标签（预览芯片用；None → 空串）。</summary>
    public static string ToLabel(this RecurrenceHint hint) => hint switch
    {
        RecurrenceHint.Daily => "每天",
        RecurrenceHint.Weekly => "每周",
        RecurrenceHint.Monthly => "每月",
        RecurrenceHint.Yearly => "每年",
        RecurrenceHint.WorkdaysOnly => "只工作日",
        RecurrenceHint.HolidaysOnly => "只节假日",
        _ => "",
    };
}
