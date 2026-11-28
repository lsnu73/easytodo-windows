using System.Text.Json;
using System.Text.Json.Nodes;

namespace easyTodo.App.Ai;

public static class RequestBodyComposer
{
    public static readonly HashSet<string> ProtectedKeys = new(StringComparer.Ordinal)
    {
        "messages", "model", "stream", "tools", "tool_choice", "input", "response_format", "n",
    };

    public static (JsonObject UserLayer, List<string> Warnings) ComposeUserLayer(
        ProviderConfig provider, AiModelConfig? model, string? levelIdOverride = null)
    {
        var body = new JsonObject();
        var warnings = new List<string>();

        foreach (var param in MergeParams(provider.StaticParams, model?.StaticParams ?? []))
        {
            if (!param.Enabled || IsNullValue(param.Value)) continue;
            Apply(body, param.Key, param.Value!.DeepClone(), warnings, $"param \"{param.Key}\"");
        }

        var ladder = model?.Ladder ?? provider.Ladder;
        if (ladder is not null)
        {
            var levelId = levelIdOverride ?? (model?.Ladder is null ? provider.ActiveLevelId : model.ActiveLevelId);
            var level = ladder.ResolveLevel(levelId);
            if (level is not null && !IsNullValue(level.Value))
                Apply(body, ladder.Path, level.Value!.DeepClone(), warnings, $"level \"{level.Id}\"");
        }

        if (model is not null)
        {
            foreach (var (key, value) in model.Fallback)
                MergeAtPath(body, key, value?.DeepClone(), warnings);
        }

        return (body, warnings);
    }

    public static (JsonObject Body, List<string> Warnings) ComposeRequest(
        ProviderConfig provider,
        AiModelConfig? model,
        JsonObject transportBody,
        string? levelIdOverride = null)
    {
        var (userLayer, warnings) = ComposeUserLayer(provider, model, levelIdOverride);
        var body = transportBody.DeepClone().AsObject();
        ApplyRequestLayer(body, userLayer);
        return (body, warnings);
    }

    private static void ApplyRequestLayer(JsonObject target, JsonObject incoming)
    {
        foreach (var (key, node) in incoming)
        {
            if (IsNullValue(node))
            {
                target.Remove(key);
            }
            else if (node is JsonObject incomingObject)
            {
                if (target[key] is not JsonObject existing)
                {
                    existing = new JsonObject();
                    target[key] = existing;
                }
                ApplyRequestLayer(existing, incomingObject);
            }
            else
            {
                target[key] = node?.DeepClone();
            }
        }
    }

    private static List<AiParamDef> MergeParams(List<AiParamDef> providerLevel, List<AiParamDef> modelLevel)
    {
        var result = new List<AiParamDef>();
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var param in providerLevel.Concat(modelLevel))
        {
            if (positions.TryGetValue(param.Key, out var index)) result[index] = param;
            else
            {
                positions[param.Key] = result.Count;
                result.Add(param);
            }
        }
        return result;
    }

    private static bool IsNullValue(JsonNode? node) =>
        node is null || node is JsonValue value && value.GetValueKind() == JsonValueKind.Null;

    private static void Apply(JsonObject body, string key, JsonNode value, List<string> warnings, string source)
    {
        var path = NormalizePath(key);
        if (path.Length == 0)
        {
            warnings.Add($"{source} 的路径为空，已跳过");
            return;
        }
        if (ProtectedKeys.Contains(path.Split('.')[0]))
        {
            warnings.Add($"{source} 是传输独占键，已跳过");
            return;
        }
        SetAtPath(body, path, value);
    }

    private static void MergeAtPath(JsonObject body, string path, JsonNode? value, List<string> warnings)
    {
        path = NormalizePath(path);
        if (path.Length == 0)
        {
            warnings.Add("Fallback 的路径为空，已跳过");
            return;
        }
        if (ProtectedKeys.Contains(path.Split('.')[0]))
        {
            warnings.Add($"Fallback \"{path}\" 是传输独占键，已跳过");
            return;
        }

        if (IsNullValue(value))
        {
            SetAtPath(body, path, JsonValue.Create((object?)null)!);
            return;
        }

        if (value is not JsonObject incoming)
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

        var leaf = parts[^1];
        if (current[leaf] is JsonObject existing)
            DeepMerge(existing, incoming);
        else
        {
            var target = new JsonObject();
            DeepMerge(target, incoming);
            current[leaf] = target;
        }
    }

    private static void DeepMerge(JsonObject target, JsonObject incoming)
    {
        foreach (var (key, node) in incoming)
        {
            if (IsNullValue(node)) target[key] = JsonValue.Create((object?)null)!;
            else if (node is JsonObject incomingObject && target[key] is JsonObject existing)
                DeepMerge(existing, incomingObject);
            else if (node is JsonObject nestedObject)
            {
                var child = new JsonObject();
                DeepMerge(child, nestedObject);
                target[key] = child;
            }
            else target[key] = node?.DeepClone();
        }
    }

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

    private static string NormalizePath(string path) =>
        string.Join('.', path.Split('.').Where(part => part.Length > 0));
}
