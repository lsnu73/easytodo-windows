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
                  "details": { "type": "string", "description": "按地点、事件、注意事项整理任务细节，并在末尾列出每项提炼信息对应的原文" },
                  "dueAt": { "type": "string", "description": "东八区 UTC+8 时间 ISO8601（+08:00），无时间则 null" },
                  "steps": { "type": "array", "items": { "type": "string" }, "description": "一层步骤列表，可为空" }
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
            你是待办任务助手。把用户的自然语言拆解为结构化任务。
            规则：
            1. 严格输出 JSON，符合 tasks[{title, details, dueAt, steps[]}] 结构；
            2. 所有时间统一使用东八区（UTC+8）；dueAt 用 ISO8601 并固定带 +08:00 时区，用户未说时间则为 null；
            3. 时间词（明天/周五/下午3点 等）按东八区解释并写入 dueAt，不要残留在 title；
            4. 每个 title 都必须经过处理提炼：用“动作 + 对象”形成简短、明确的标题，删除寒暄、口语、时间、提醒和重复词，不得直接照抄用户输入；steps 中每个步骤标题同样需要提炼；
            5. 每个任务的 details 根据用户输入提取并整理“地点、事件、注意事项”三项，未提及的项写“未提及”；不得编造；
            6. details 末尾必须增加“原文依据”，逐项列出所有提炼信息来自哪段原文，格式为“原文片段 → 地点/事件/注意事项”，引用必须能在用户输入中找到；
            7. 复杂任务拆出 steps（一层，不嵌套），简单任务 steps 为空数组；
            8. 不编造用户没说的信息。
            """;
        var chinaNow = now.ToOffset(ChinaOffset);
        var user = $"当前时间（东八区）：{chinaNow:yyyy-MM-dd HH:mm ddd zzz}\n任务标题：{title}";
        if (!string.IsNullOrWhiteSpace(details)) user += $"\n任务细节：{details}";
        return (system, user);
    }
}
