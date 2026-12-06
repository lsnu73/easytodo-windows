namespace easyTodo.App.Ai;

/// <summary>AI 生成系统提示词（开发文档 8.6）：提示词传输独占，不来自用户配置。</summary>
public static class PromptBuilder
{
    private static readonly TimeSpan ChinaOffset = TimeSpan.FromHours(8);

    public const string StructuredOutputSchema = """
        {
          "type": "object",
          "required": ["tasks"],
          "properties": {
            "tasks": {
              "type": "array",
              "items": {
                "type": "object",
                "required": ["title", "details"],
                "properties": {
                  "title": { "type": "string", "description": "经过提炼的简短任务标题，保留动作与对象，不照抄用户原句" },
                  "details": { "type": "string", "description": "按用户实际提供的信息用【地点】【时间】【事件】等标签分行列出，未提及的项省略；末尾附“原文依据：”并原样引用用户输入" },
                  "dueAt": { "type": "string", "description": "东八区 UTC+8 时间 ISO8601（+08:00）；有日期但无具体时刻时取当日 09:00；完全没有日期则为 null" },
                  "recurrence": { "type": "string", "enum": ["none", "daily", "weekly", "monthly", "yearly", "workdays", "holidays"], "description": "重复规则：每天 daily / 每周 weekly / 每月 monthly / 每年 yearly / 只工作日 workdays / 只节假日 holidays；没有重复词写 none" },
                  "steps": { "type": "array", "items": { "type": "string" }, "description": "一层步骤列表；只放同一任务的细分动作，不要用步骤表达多件独立待办，可为空" },
                  "prerequisiteIndexes": { "type": "array", "items": { "type": "integer" }, "description": "前置任务在本次 tasks 数组中的下标（从 0 开始），表示必须先完成后本任务；无前置写空数组" }
                }
              }
            }
          }
        }
        """;

    public static (string System, string User) Build(string userInput, DateTimeOffset now) => Build(userInput, null, now);

    public static (string System, string User) Build(string title, string? details, DateTimeOffset now)
    {
        var system = """
            你是待办任务助手。把用户的自然语言整理成结构化任务，只写与待办直接相关的内容，不要套用固定模板。
            规则：
            1. 严格输出 JSON，符合 tasks[{title, details, dueAt, recurrence, steps[], prerequisiteIndexes[]}] 结构；
            2. 所有时间统一使用东八区（UTC+8）；dueAt 用 ISO8601 并固定带 +08:00 时区；用户给出日期但没有具体时刻时，dueAt 取该日 09:00；完全没有日期则为 null；
            3. 时间词（明天/周五/下午3点 等）按东八区解释并写入 dueAt，不要残留在 title；
            4. 输入含重复词时，recurrence 写对应值：每天 daily、每周 weekly、每月 monthly、每年 yearly、只工作日 workdays、只节假日 holidays；没有重复词写 none；dueAt 仍取最近一次发生时间；
            5. 每个 title 都必须经过处理提炼：用“动作 + 对象”形成简短、明确的标题，删除寒暄、口语、时间、提醒和重复词，不得直接照抄用户输入；steps 中每个步骤标题同样需要提炼；
            6. details 按输入中实际存在的信息分行列出，每行以【地点】【时间】【事件】等标签开头；用户没提到的项直接省略，不要写“未提及”，不要补全、推测或为了凑格式而编造；
            7. details 最后一行写“原文依据：”，后接用户原始输入，原样引用，不拆解、不解释、不逐项对应；
            8. 不要输出与待办无关的内容，例如注意事项、分析、推理或说明；
            9. 只有同一个任务需要拆出细分动作时才使用 steps（一层，不嵌套），steps 里的每一项不得是另一件独立待办；若用户描述的是先后发生的多件独立事情（例如“A，然后 B，然后 C”），必须为每件事输出独立任务，并把前一任务在 tasks 数组中的下标写入后一任务的 prerequisiteIndexes（从 0 开始）；第一件事的 prerequisiteIndexes 为空数组；
            10. 严禁生成“任务总结”“总任务”“汇总”“安排”等只用于汇总其他任务的父任务，也不要用一个父任务把多件独立待办包进 steps；
            11. 不编造用户没说的信息。
            """;
        var chinaNow = now.ToOffset(ChinaOffset);
        var user = $"当前时间（东八区）：{chinaNow:yyyy-MM-dd HH:mm ddd zzz}\n任务标题：{title}";
        if (!string.IsNullOrWhiteSpace(details)) user += $"\n任务细节：{details}";
        return (system, user);
    }
}
