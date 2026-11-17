using System.Text.Json;
using System.Text.Json.Nodes;

namespace easyTodo.App.Ai;

/// <summary>
/// providers.json 收敛加载（开发文档 8.5，纯函数）：把"任意 JSON"收敛为合法配置。
/// 只丢弃、不抛错、逐条人话 warning；解密不在此做（解密失败 ≠ 解析失败，见 8.3 职责分离）。
/// </summary>
public static class ProviderCatalog
{
    public sealed record LoadResult(
        AiProvidersConfig Config,
        IReadOnlyList<string> Warnings,
        bool NeedsPlainKeyMigration);

    public static LoadResult Load(string json)
    {
        var warnings = new List<string>();
        var config = new AiProvidersConfig();
        var needsMigration = false;

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException ex)
        {
            warnings.Add($"providers.json 不是合法 JSON（{ex.Message}），已按空配置启动");
            return new LoadResult(config, warnings, false);
        }

        if (root is null || !root.TryGetPropertyValue("providers", out var providersNode) || providersNode is not JsonArray)
        {
            warnings.Add("providers.json 缺 providers 数组，已按空配置启动");
            return new LoadResult(config, warnings, false);
        }

        if (root["schemaVersion"] is JsonValue sv && sv.TryGetValue<int>(out var version))
            config.SchemaVersion = version;

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in ((JsonArray)providersNode).OfType<JsonObject>())
        {
            var provider = ConvergeProvider(entry, seenIds, warnings, ref needsMigration);
            if (provider is not null) config.Providers.Add(provider);
        }

        // activeProviderId 悬空 → 回落首个厂商
        if (root["activeProviderId"] is JsonValue apv && apv.TryGetValue<string>(out var activeId)
            && config.Providers.Any(p => p.Id == activeId))
        {
            config.ActiveProviderId = activeId;
        }
        else
        {
            if (config.Providers.Count > 0 && root["activeProviderId"] is not null)
                warnings.Add("activeProviderId 指向不存在的厂商，已回落首个厂商");
            config.ActiveProviderId = config.Providers.FirstOrDefault()?.Id;
        }

        return new LoadResult(config, warnings, needsMigration);
    }

    private static ProviderConfig? ConvergeProvider(JsonObject entry, HashSet<string> seenIds, List<string> warnings, ref bool needsMigration)
    {
        // 缺 id → 丢弃该条目
        if (entry["id"] is not JsonValue idv || !idv.TryGetValue<string>(out var id) || string.IsNullOrWhiteSpace(id))
        {
            warnings.Add("一条厂商配置缺 id，已丢弃");
            return null;
        }

        // id 重复 → 忽略后者
        if (!seenIds.Add(id))
        {
            warnings.Add($"厂商 id「{id}」重复，已忽略后者");
            return null;
        }

        var provider = new ProviderConfig { Id = id };
        provider.Label = StringOr(entry["label"], id);
        provider.BaseUrl = StringOr(entry["baseUrl"], "");

        if (entry["auth"] is JsonObject auth)
        {
            provider.AuthType = StringOr(auth["type"], "bearer");
        }

        // 密钥：明文 → 迁移标记；密文 base64 非法 → 丢弃标记不可用
        if (entry["apiKey"] is JsonValue plain && plain.TryGetValue<string>(out var plainKey) && !string.IsNullOrWhiteSpace(plainKey))
        {
            needsMigration = true;
            provider.KeyUnavailable = true; // 迁移完成前先不可用；由 AiConfigFileService 加密回写
            warnings.Add($"厂商「{id}」存在明文 apiKey，将自动加密迁移后移除明文");
        }
        else if (entry["apiKeyCipher"] is JsonValue cipher)
        {
            if (cipher.TryGetValue<string>(out var cipherText) && !string.IsNullOrWhiteSpace(cipherText))
            {
                try
                {
                    _ = Convert.FromBase64String(cipherText);
                    provider.ApiKeyCipher = cipherText;
                }
                catch (FormatException)
                {
                    provider.KeyUnavailable = true;
                    warnings.Add($"厂商「{id}」的 apiKeyCipher 不是合法 base64，已丢弃并标记密钥不可用，请重新录入");
                }
            }
        }

        provider.DefaultModelId = StringOrNull(entry["defaultModelId"]);

        // params：key 落受保护集合 → 剔除 + warning
        if (entry["params"] is JsonArray parr)
        {
            foreach (var pNode in parr.OfType<JsonObject>())
            {
                var key = pNode["key"] is JsonValue kv ? kv.GetValue<string>() : null;
                if (string.IsNullOrWhiteSpace(key)) continue;
                if (RequestBodyComposer.ProtectedKeys.Contains(key.Split('.')[0]))
                {
                    warnings.Add($"厂商「{id}」的参数 \"{key}\" 是传输独占键，已剔除");
                    continue;
                }
                provider.Params.Add(new AiParamDef { Key = key, Value = pNode["value"], Enabled = pNode["enabled"] is not JsonValue ev || !ev.TryGetValue<bool>(out var en) || en });
            }
        }

        provider.Ladder = ConvergeLadder(entry["ladder"], id, warnings);

        if (entry["activeLevelId"] is JsonValue alv && alv.TryGetValue<string>(out var activeLevel))
            provider.ActiveLevelId = activeLevel;

        // models
        if (entry["models"] is JsonArray marr)
        {
            var seenModelIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mNode in marr.OfType<JsonObject>())
            {
                if (mNode["id"] is not JsonValue mid || !mid.TryGetValue<string>(out var modelId) || string.IsNullOrWhiteSpace(modelId))
                {
                    warnings.Add($"厂商「{id}」一条模型配置缺 id，已丢弃");
                    continue;
                }
                if (!seenModelIds.Add(modelId))
                {
                    warnings.Add($"厂商「{id}」模型 id「{modelId}」重复，已忽略后者");
                    continue;
                }

                var model = new AiModelConfig { Id = modelId, Label = StringOr(mNode["label"], modelId) };
                if (mNode["params"] is JsonArray mparr)
                {
                    foreach (var pNode in mparr.OfType<JsonObject>())
                    {
                        var key = pNode["key"] is JsonValue kv2 ? kv2.GetValue<string>() : null;
                        if (string.IsNullOrWhiteSpace(key)) continue;
                        if (RequestBodyComposer.ProtectedKeys.Contains(key.Split('.')[0]))
                        {
                            warnings.Add($"模型「{modelId}」的参数 \"{key}\" 是传输独占键，已剔除");
                            continue;
                        }
                        model.Params.Add(new AiParamDef { Key = key, Value = pNode["value"], Enabled = pNode["enabled"] is not JsonValue ev2 || !ev2.TryGetValue<bool>(out var en2) || en2 });
                    }
                }

                // 模型级 ladder：null / 缺省 = 继承厂商阶梯；非法 → 丢弃恢复继承
                if (mNode["ladder"] is JsonNode ln && !IsExplicitNull(ln))
                {
                    model.Ladder = ConvergeLadder(ln, modelId, warnings);
                }

                // extra：任意点号键
                if (mNode["extra"] is JsonObject extra)
                {
                    foreach (var (k, v) in extra)
                        model.Extra[k] = v;
                }

                provider.Models.Add(model);
            }
        }

        // defaultModelId 悬空 → 回落首个可用模型
        if (provider.DefaultModelId is not null && provider.Models.All(m => m.Id != provider.DefaultModelId))
        {
            warnings.Add($"厂商「{id}」的 defaultModelId 指向不存在的模型，已回落首个模型");
            provider.DefaultModelId = provider.Models.FirstOrDefault()?.Id;
        }
        if (provider.DefaultModelId is null && provider.Models.Count > 0)
            provider.DefaultModelId = provider.Models[0].Id;

        return provider;
    }

    private static LadderConfig? ConvergeLadder(JsonNode? node, string owner, List<string> warnings)
    {
        if (node is not JsonObject obj) return null;

        // path 缺失 / levels 非数组或空 → 丢弃该阶梯，恢复继承语义
        if (obj["path"] is not JsonValue pv || !pv.TryGetValue<string>(out var path) || string.IsNullOrWhiteSpace(path))
        {
            warnings.Add($"{owner} 的思考阶梯缺 path，已丢弃（恢复继承语义）");
            return null;
        }
        if (obj["levels"] is not JsonArray levels || levels.Count == 0)
        {
            warnings.Add($"{owner} 的思考阶梯 levels 为空，已丢弃（恢复继承语义）");
            return null;
        }

        var ladder = new LadderConfig { Path = path };
        var seenLevelIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var lv in levels.OfType<JsonObject>())
        {
            if (lv["id"] is not JsonValue liv || !liv.TryGetValue<string>(out var levelId) || string.IsNullOrWhiteSpace(levelId))
            {
                warnings.Add($"{owner} 阶梯一条档位缺 id，已丢弃");
                continue;
            }
            if (!seenLevelIds.Add(levelId))
            {
                warnings.Add($"{owner} 阶梯档位 id「{levelId}」重复，已忽略后者");
                continue;
            }
            ladder.Levels.Add(new LadderLevel(levelId, StringOr(lv["label"], levelId), lv["value"]));
        }

        if (ladder.Levels.Count == 0)
        {
            warnings.Add($"{owner} 的思考阶梯没有有效档位，已丢弃（恢复继承语义）");
            return null;
        }

        if (obj["defaultLevelId"] is JsonValue dv && dv.TryGetValue<string>(out var def))
        {
            if (ladder.Levels.Any(l => l.Id == def)) ladder.DefaultLevelId = def;
            else warnings.Add($"{owner} 的 defaultLevelId「{def}」不存在，已回落最左档");
        }

        return ladder;
    }

    private static bool IsExplicitNull(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Null;

    private static string StringOr(JsonNode? node, string fallback) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : fallback;

    private static string? StringOrNull(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
