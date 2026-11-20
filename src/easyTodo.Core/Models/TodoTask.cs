using System.Text.Json.Serialization;

namespace easyTodo.Core.Models;

public enum TaskStatus
{
    Active,
    Completed,
}

/// <summary>提醒策略：准时 / 提前5分钟 / 提前1小时 / 自定义提前量（开发文档 4.1）。</summary>
public enum ReminderMode
{
    OnTime,
    Before5Minutes,
    Before1Hour,
    Custom,
}

public sealed record ReminderRule(ReminderMode Mode, TimeSpan? CustomOffset = null)
{
    [JsonIgnore]
    public TimeSpan Offset => Mode switch
    {
        ReminderMode.OnTime => TimeSpan.Zero,
        ReminderMode.Before5Minutes => TimeSpan.FromMinutes(5),
        ReminderMode.Before1Hour => TimeSpan.FromHours(1),
        ReminderMode.Custom => CustomOffset ?? TimeSpan.Zero,   // Custom 缺提前量 → 收敛为准时
        _ => TimeSpan.Zero
    };
}

/// <summary>父子关系语义（TD-4 拆分）：Link = 画布链（前置顺序，子被父挡住）；
/// Step = 分步任务步骤（列表正常出现）。存量 ParentTaskId 数据默认 Link，保持原有隐藏行为。</summary>
public enum TaskKind
{
    Link,
    Step,
}

/// <summary>重复规则；None = 一次性任务（开发文档 4.1 / 10.4）。</summary>
public enum RecurrenceRule
{
    None,
    Daily,
    Weekly,
    Monthly,
    Yearly,
    WorkdaysOnly,
    HolidaysOnly,
}

/// <summary>
/// 任务唯一权威模型（开发文档 4.1）。
/// 序列化约定：枚举存字符串（用户可读）；DateTimeOffset 存 ISO8601。
/// </summary>
public sealed record TodoTask
{
    public required Guid Id { get; init; }
    public required string Title { get; set; }
    public Guid? ParentTaskId { get; set; }        // 父引用：多级链、每任务至多一父、禁止环
    public TaskKind Kind { get; set; } = TaskKind.Link; // 父子语义：画布链前置 / 分步步骤（TD-4）
    public List<Guid> PrerequisiteIds { get; set; } = new(); // 前置要求（DAG 边，与单父树两套边独立）：仅同父 Kind=Step 兄弟；
                                                             // 全部前置完成才可做。旧文件缺字段 → 反序列化取空列表（收敛加载不受影响）
    public DateTimeOffset? StartAt { get; set; }    // 开始时间（提醒策略的基准时间）
    public DateTimeOffset? DueAt { get; set; }      // 发生/截止时间，驱动视图与日历落格
    public ReminderRule? Reminder { get; set; }     // 提醒策略；null = 不提醒
    public DateTimeOffset? ReminderAt { get; set; } // 下次提醒时刻：由策略推导，延期时直接改写
    public RecurrenceRule Recurrence { get; set; }
    public TaskStatus Status { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }  // 墓碑：非 null 即已删除
    public string Note { get; set; } = "";          // 正文备注（交互模型详情纸 textarea；? 开发文档 4.1 模型外扩展）
    public DateTimeOffset UpdatedAt { get; set; }   // LWW 决胜字段
    public required string DeviceId { get; set; }   // 决胜平局拆分
    public long Revision { get; set; }              // 主机分配的增量同步游标（客户端本地为 0/自增）
}
