using System.Text.Json;
using System.Text.Json.Nodes;

namespace easyTodo.App.Ai;

/// <summary>
/// 请求体合并引擎（开发文档 8.4，纯函数）。
/// 叠加顺序：厂商参数 → 模型参数（同键整体替换）→ 当前思考档位 → extra（点号路径深合并）。
/// 受保护键任何来源都写不进去（真实请求与设置页"参数预览"共用本实现）。
/// </summary>
public static class RequestBodyComposer
{
    /// <summary>传输独占键：任何用户配置不得覆盖（按 easyTodo 实际协议盘点，宁多勿少）。</summary>
    public static readonly HashSet<string> ProtectedKeys = new(StringComparer.Ordinal)
    {
        "messages", "model", "stream", "tools", "tool_choice", "input", "response_format", "n",
    };

    public static (JsonObject UserLayer, List<string> Warnings) ComposeUserLayer(
        ProviderConfig provider, AiModelConfig? model, string? levelIdOverride = null)
    {
        var body = new JsonObject();
        var warnings = new List<string>();

        // 1 + 2. 厂商级参数 → 模型级参数（同键整体替换 = 后写覆盖）；禁用/null 值跳过
        var mergedParams = MergeParams(provider.Params, model?.Params ?? []);
        foreach (var p in mergedParams)
        {
            if (!p.Enabled || IsNullValue(p.Value)) continue;
            Apply(body, p.Key, p.Value!.DeepClone(), warnings, $"param \"{p.Key}\"");
        }

        // 3. 当前思考档位：模型阶梯 ?? 厂商阶梯（缺省即继承）；档位 id = 调用覆盖 ?? 厂商 activeLevelId；
        //    无效档位回落 defaultLevelId → 最左档（ResolveLevel 内）；"关闭"档（value=null）→ 整个参数不发
        var ladder = model?.Ladder ?? provider.Ladder;
        if (ladder is not null)
        {
            var level = ladder.ResolveLevel(levelIdOverride ?? provider.ActiveLevelId);
            if (level is not null && !IsNullValue(level.Value))
                Apply(body, ladder.Path, level.Value!.DeepClone(), warnings, $"level \"{level.Id}\"");
        }

        // 4. 逃生口 extra：对象深合并保留兄弟键，标量/数组覆盖，null 删除该键
        if (model is not null)
        {
            foreach (var (key, value) in model.Extra)
                MergeAtPath(body, key, value?.DeepClone(), warnings);
        }

        return (body, warnings);
    }

    private static bool IsNullValue(JsonNode? node) =>
        node is null || (node is JsonValue v && v.GetValueKind() == JsonValueKind.Null);

    private static List<AiParamDef> MergeParams(List<AiParamDef> providerLevel, List<AiParamDef> modelLevel)
    {
        // 模型级与厂商级同键 → 整体替换（值+启用状态一起换，不做字段级合并）
        var result = providerLevel.Where(p => modelLevel.All(m => m.Key != p.Key)).ToList();
        result.AddRange(modelLevel);
        return result;
    }

    private static void Apply(JsonObject body, string key, JsonNode value, List<string> warnings, string source)
    {
        if (ProtectedKeys.Contains(key.Split('.')[0]))
        {
            warnings.Add($"{source} 是传输独占键，已跳过");
            return;
        }
        SetAtPath(body, key, value);
    }

    /// <summary>点号路径写入，沿途创建嵌套对象。</summary>
    private static void SetAtPath(JsonObject body, string path, JsonNode value)
    {
        var parts = path.Split('.');
        var current = body;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (current[parts[i]] is not JsonObject next)
            {
                next = new JsonObject();
                current[parts[i]] = next;
            }
            current = next;
        }
        current[parts[^1]] = value;
    }

    /// <summary>extra 写入：null → 删除该键；对象 → 与已有对象深合并保留兄弟键；标量/数组 → 覆盖。</summary>
    private static void MergeAtPath(JsonObject body, string path, JsonNode? value, List<string> warnings)
    {
        if (ProtectedKeys.Contains(path.Split('.')[0]))
        {
            warnings.Add($"extra \"{path}\" 是传输独占键，已跳过");
            return;
        }

        if (IsNullValue(value))
        {
            RemoveAtPath(body, path);
            return;
        }

        if (value is not JsonObject incomingObj)
        {
            SetAtPath(body, path, value!);
            return;
        }

        var parts = path.Split('.');
        var current = body;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (current[parts[i]] is not JsonObject next)
            {
                next = new JsonObject();
                current[parts[i]] = next;
            }
            current = next;
        }
        var last = parts[^1];
        if (current[last] is JsonObject existing)
            DeepMerge(existing, incomingObj);
        else
            current[last] = incomingObj.DeepClone();
    }

    private static void DeepMerge(JsonObject target, JsonObject incoming)
    {
        foreach (var (key, node) in incoming)
        {
            if (node is JsonObject inObj && target[key] is JsonObject tObj)
                DeepMerge(tObj, inObj);
            else if (node is JsonValue nv && nv.GetValueKind() == JsonValueKind.Null)
                target.Remove(key);
            else
                target[key] = node?.DeepClone();
        }
    }

    private static void RemoveAtPath(JsonObject body, string path)
    {
        var parts = path.Split('.');
        var current = body;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (current[parts[i]] is not JsonObject next) return;
            current = next;
        }
        current.Remove(parts[^1]);
    }
}
