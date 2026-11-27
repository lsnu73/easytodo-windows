using System.Text.Json;
using System.Text.Json.Serialization;
using easyTodo.Core.Models;

namespace easyTodo.Core.Storage;

/// <summary>
/// 加载收敛（开发文档 4.2）：把磁盘上的任意 tasks.json 内容收敛为合法任务列表。
/// 纯函数，只丢弃、不抛错、逐条 warning；坏条目跳过，整个文件损坏由调用方改名备份后从空库启动。
/// </summary>
public static class LoadConvergence
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true, // tasks.json 本地可读可手编（与 settings.json 风格一致）
        Converters = { new JsonStringEnumConverter() },
    };

    public static string SerializeFile(IReadOnlyList<TodoTask> tasks) =>
        JsonSerializer.Serialize(new { schemaVersion = 2, tasks }, SerializerOptions);

    /// <summary>收敛结果。</summary>
    public sealed record ConvergedResult(IReadOnlyList<TodoTask> Tasks, IReadOnlyList<string> Warnings);

    /// <summary>文件内容不是合法 JSON 对象（含根不是对象）→ 整体不可用。</summary>
    public static bool IsFileUsable(string json, out List<string> warnings)
    {
        warnings = [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return true;
            warnings.Add("tasks.json 根节点不是对象，已按空库启动");
            return false;
        }
        catch (JsonException)
        {
            warnings.Add("tasks.json 不是合法 JSON，已按空库启动");
            return false;
        }
    }

    /// <summary>
    /// 从「tasks」数组收敛出任务列表：坏条目跳过 + warning；schemaVersion 1 → 2 自动迁移（4.1）。
    /// </summary>
    public static ConvergedResult ConvergeTasks(JsonElement tasksArray, int schemaVersion)
    {
        var tasks = new List<TodoTask>();
        var warnings = new List<string>();

        if (tasksArray.ValueKind != JsonValueKind.Array)
        {
            warnings.Add("tasks 字段不是数组，已按空库启动");
            return new ConvergedResult(tasks, warnings);
        }

        foreach (var entry in tasksArray.EnumerateArray())
        {
            try
            {
                var task = entry.Deserialize<TodoTask>(SerializerOptions);
                if (task is null) continue;
                if (schemaVersion < 2) task = MigrateV1ToV2(task, warnings);
                tasks.Add(task);
            }
            catch (JsonException ex)
            {
                warnings.Add($"跳过一个坏条目：{ex.Message}");
            }
        }

        return new ConvergedResult(tasks, warnings);
    }

    /// <summary>
    /// schemaVersion 1 → 2 迁移（唯一正确映射，开发文档 4.1）：
    /// 旧数据 StartAt = null、Recurrence = None；旧 ReminderAt 非空 → Reminder = OnTime 且 StartAt = ReminderAt。
    /// </summary>
    public static TodoTask MigrateV1ToV2(TodoTask task, List<string> warnings)
    {
        if (task.ReminderAt is not null)
        {
            warnings.Add($"任务「{task.Title}」按旧版提醒时刻自动迁移为准时提醒 + 开始时间");
            return task with { Reminder = new ReminderRule(ReminderMode.OnTime), StartAt = task.ReminderAt };
        }
        return task;
    }
}
