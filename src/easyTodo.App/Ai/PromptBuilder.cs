namespace easyTodo.App.Ai;

/// <summary>AI 生成系统提示词（开发文档 8.6）：提示词传输独占，不来自用户配置。</summary>
public static class PromptBuilder
{
    public const string StructuredOutputSchema = """
        {
          "type": "object",
          "required": ["tasks"],
          "properties": {
            "tasks": {
              "type": "array",
              "items": {
                "type": "object",
                "required": ["title"],
                "properties": {
                  "title": { "type": "string", "description": "任务标题（剔除时间词后的纯任务描述）" },
                  "dueAt": { "type": "string", "description": "本地时间 ISO8601，无时间则 null" },
                  "steps": { "type": "array", "items": { "type": "string" }, "description": "一层步骤列表，可为空" }
                }
              }
            }
          }
        }
        """;

    public static (string System, string User) Build(string userInput, DateTimeOffset now)
    {
        var system = """
            你是待办任务助手。把用户的自然语言拆解为结构化任务。
            规则：
            1. 严格输出 JSON，符合 tasks[{title, dueAt, steps[]}] 结构；
            2. dueAt 用本地时间 ISO8601（含时区），用户未说时间则为 null；
            3. 时间词（明天/周五/下午3点 等）写入 dueAt，不要残留在 title；
            4. 复杂任务拆出 steps（一层，不嵌套），简单任务 steps 为空数组；
            5. 不编造用户没说的信息。
            """;
        var user = $"当前时间：{now:yyyy-MM-dd HH:mm ddd}\n用户输入：{userInput}";
        return (system, user);
    }
}
