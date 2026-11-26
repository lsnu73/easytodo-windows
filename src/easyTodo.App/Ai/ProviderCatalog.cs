using System.Text.Json;
using System.Text.Json.Nodes;

namespace easyTodo.App.Ai;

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

        if (root is null || !TryGetArray(root, "vendors", out var vendors))
        {
            if (root is not null && root["vendors"] is not null)
                warnings.Add("vendors 不是数组，已尝试读取旧版 providers");
            if (root is null || !TryGetArray(root, "providers", out vendors))
            {
                warnings.Add("配置缺 vendors/providers 数组，已按空配置启动");
                return new LoadResult(config, warnings, false);
            }
        }

        if (root["schemaVersion"] is JsonValue version && version.TryGetValue<int>(out var value))
            config.SchemaVersion = value;

        var needsMigration = false;
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in vendors!.OfType<JsonObject>())
        {
            var provider = ConvergeProvider(entry, seenIds, warnings, ref needsMigration);
            if (provider is not null) config.Vendors.Add(provider);
        }

        var activeId = StringOf(root["activeVendorId"]) ?? StringOf(root["activeProviderId"]);
        if (activeId is not null && config.Vendors.Any(p => p.Id == activeId))
        {
            config.ActiveVendorId = activeId;
        }
        else
        {
            if (activeId is not null)
                warnings.Add("activeVendorId 指向不存在的厂商，已回落首个厂商");
            config.ActiveVendorId = config.Vendors.FirstOrDefault()?.Id;
        }

        return new LoadResult(config, warnings, needsMigration);
    }

    private static ProviderConfig? ConvergeProvider(
        JsonObject entry, HashSet<string> seenIds, List<string> warnings, ref bool needsMigration)
    {
        var id = StringOf(entry["id"])?.Trim();
        if (string.IsNullOrWhiteSpace(id))
        {
            warnings.Add("一条厂商配置缺 id，已丢弃");
            return null;
        }
        if (!seenIds.Add(id))
        {
            warnings.Add($"厂商 id「{id}」重复，已忽略后者");
            return null;
        }

        var provider = new ProviderConfig { Id = id, Label = StringOf(entry["label"]) ?? id };
        var baseUrl = StringOf(entry["baseUrl"]) ?? "";
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https"))
        {
            if (baseUrl.Length > 0)
                warnings.Add($"厂商「{id}」的 baseUrl 不是有效 http/https 地址，已标记为不可用");
            provider.BaseUrl = "";
        }
        else
        {
            provider.BaseUrl = baseUrl;
        }
        var protocol = StringOf(entry["protocol"]) ?? AiProtocols.OpenAiCompatible;
        if (protocol != AiProtocols.OpenAiCompatible)
        {
            warnings.Add($"厂商「{id}」的 protocol「{protocol}」暂不支持，已回退 OpenAI 兼容协议");
            protocol = AiProtocols.OpenAiCompatible;
        }
        provider.Protocol = protocol;

        if (entry["auth"] is JsonObject auth)
        {
            provider.Auth.Type = StringOf(auth["type"]) ?? "bearer";
            provider.Auth.HeaderName = StringOf(auth["headerName"]);
        }
        else
        {
            provider.Auth.Type = StringOf(entry["authType"]) ?? "bearer";
        }
        ConvergeAuth(provider, id, warnings);

        provider.KeyringAccount = StringOf(entry["keyringAccount"]);
        if (provider.KeyringAccount is not null && !CredentialStore.IsValidAccountName(provider.KeyringAccount))
        {
            warnings.Add($"厂商「{id}」的 keyringAccount 无效，已回退默认凭据账户");
            provider.KeyringAccount = null;
        }

        if (HasPlainKey(entry))
        {
            needsMigration = true;
            provider.KeyUnavailable = true;
            warnings.Add($"厂商「{id}」存在明文 apiKey，将自动加密迁移后移除明文");
        }
        else if (entry["apiKeyCipher"] is JsonValue cipher)
        {
            var cipherText = StringOf(cipher);
            if (!string.IsNullOrWhiteSpace(cipherText) && IsCipherShape(cipherText))
                provider.ApiKeyCipher = cipherText;
            else
            {
                provider.KeyUnavailable = true;
                warnings.Add($"厂商「{id}」的 apiKeyCipher 无效，已标记密钥不可用，请重新录入");
            }
        }

        provider.DefaultModelId = StringOf(entry["defaultModelId"]);
        provider.StaticParams = ConvergeParams(
            entry["staticParams"] is JsonArray staticParams ? staticParams : entry["params"] as JsonArray,
            id, warnings);
        provider.Ladder = ConvergeLadder(entry["ladder"], id, warnings);
        provider.ActiveLevelId = StringOf(entry["activeLevelId"]);

        if (entry["models"] is JsonArray modelEntries)
        {
            var seenModelIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var modelEntry in modelEntries.OfType<JsonObject>())
            {
                var modelId = StringOf(modelEntry["id"])?.Trim();
                if (string.IsNullOrWhiteSpace(modelId))
                {
                    warnings.Add($"厂商「{id}」一条模型配置缺 id，已丢弃");
                    continue;
                }
                if (!seenModelIds.Add(modelId))
                {
                    warnings.Add($"厂商「{id}」模型 id「{modelId}」重复，已忽略后者");
                    continue;
                }

                var model = new AiModelConfig { Id = modelId, Label = StringOf(modelEntry["label"]) ?? modelId };
                model.StaticParams = ConvergeParams(
                    modelEntry["staticParams"] is JsonArray modelParams ? modelParams : modelEntry["params"] as JsonArray,
                    modelId, warnings);
                if (modelEntry["ladder"] is JsonNode ladder && !IsExplicitNull(ladder))
                    model.Ladder = ConvergeLadder(ladder, modelId, warnings);
                if (modelEntry["fallback"] is JsonObject fallback)
                {
                    foreach (var (key, value) in fallback)
                        model.Fallback[NormalizePath(key)] = value?.DeepClone();
                }
                else if (modelEntry["extra"] is JsonObject extra)
                {
                    foreach (var (key, value) in extra)
                        model.Fallback[NormalizePath(key)] = value?.DeepClone();
                }
                model.ActiveLevelId = StringOf(modelEntry["activeLevelId"]);
                provider.Models.Add(model);
            }
        }

        if (provider.DefaultModelId is not null && provider.Models.All(m => m.Id != provider.DefaultModelId))
        {
            warnings.Add($"厂商「{id}」的 defaultModelId 指向不存在的模型，已回落首个模型");
            provider.DefaultModelId = provider.Models.FirstOrDefault()?.Id;
        }
        if (provider.DefaultModelId is null && provider.Models.Count > 0)
            provider.DefaultModelId = provider.Models[0].Id;

        return provider;
    }

    private static void ConvergeAuth(ProviderConfig provider, string owner, List<string> warnings)
    {
        var authType = provider.Auth.Type.Trim();
        string? header = null;
        if (authType.StartsWith("x-api-key:", StringComparison.Ordinal))
        {
            header = authType["x-api-key:".Length..].Trim();
            authType = "x-api-key";
        }
        if (authType is not ("bearer" or "x-api-key" or "none"))
        {
            warnings.Add($"厂商「{owner}」的鉴权类型「{authType}」无效，已回退 Bearer");
            authType = "bearer";
        }
        if (authType == "x-api-key")
        {
            header = provider.Auth.HeaderName?.Trim() ?? header ?? "x-api-key";
            if (!IsHeaderName(header))
            {
                warnings.Add($"厂商「{owner}」的 API Key 头名无效，已回退 x-api-key");
                header = "x-api-key";
            }
        }
        provider.Auth.Type = authType;
        provider.Auth.HeaderName = header;
    }

    private static List<AiParamDef> ConvergeParams(JsonArray? entries, string owner, List<string> warnings)
    {
        var result = new List<AiParamDef>();
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        if (entries is null) return result;

        foreach (var node in entries.OfType<JsonObject>())
        {
            var key = NormalizePath(StringOf(node["key"]) ?? "");
            if (key.Length == 0)
            {
                warnings.Add($"{owner} 的一条静态参数缺有效 key，已丢弃");
                continue;
            }
            if (RequestBodyComposer.ProtectedKeys.Contains(key.Split('.')[0]))
            {
                warnings.Add($"{owner} 的参数 \"{key}\" 是传输独占键，已剔除");
                continue;
            }
            var param = new AiParamDef
            {
                Key = key,
                Value = node["value"]?.DeepClone(),
                Enabled = node["enabled"] is not JsonValue enabled || !enabled.TryGetValue<bool>(out var on) || on,
            };
            if (positions.TryGetValue(key, out var index))
            {
                warnings.Add($"{owner} 的参数 \"{key}\" 重复，已保留后者");
                result[index] = param;
            }
            else
            {
                positions[key] = result.Count;
                result.Add(param);
            }
        }
        return result;
    }

    private static LadderConfig? ConvergeLadder(JsonNode? node, string owner, List<string> warnings)
    {
        if (node is not JsonObject obj) return null;
        if (obj["levels"] is not JsonArray levels || levels.Count == 0)
        {
            warnings.Add($"{owner} 的思考阶梯 levels 为空，已丢弃（恢复继承语义）");
            return null;
        }

        var path = StringOf(obj["path"]);
        var parsed = new List<LadderLevel>();
        var legacyKeys = new List<HashSet<string>?>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var levelNode in levels.OfType<JsonObject>())
        {
            var id = StringOf(levelNode["id"])?.Trim();
            if (string.IsNullOrWhiteSpace(id))
            {
                warnings.Add($"{owner} 阶梯一条档位缺 id，已丢弃");
                continue;
            }
            if (!seenIds.Add(id))
            {
                warnings.Add($"{owner} 阶梯档位 id「{id}」重复，已忽略后者");
                continue;
            }

            if (levelNode["value"] is null && levelNode["params"] is JsonObject legacyParams)
            {
                legacyKeys.Add(legacyParams.Count == 0
                    ? null
                    : legacyParams.Select(p => p.Key).ToHashSet(StringComparer.Ordinal));
                if (legacyParams.Count == 1)
                {
                    var pair = legacyParams.Single();
                    parsed.Add(new LadderLevel(id, StringOf(levelNode["label"]) ?? id, pair.Value?.DeepClone()));
                }
                else
                {
                    parsed.Add(new LadderLevel(id, StringOf(levelNode["label"]) ?? id, null));
                }
            }
            else
            {
                parsed.Add(new LadderLevel(id, StringOf(levelNode["label"]) ?? id, levelNode["value"]?.DeepClone()));
            }
        }

        if (legacyKeys.Count > 0)
        {
            var nonEmptyKeys = legacyKeys.OfType<HashSet<string>>().ToList();
            if (nonEmptyKeys.Count > 0)
            {
                var common = nonEmptyKeys[0];
                if (nonEmptyKeys.All(keys => keys.Count == 1 && keys.SetEquals(common)))
                {
                    path ??= common.Single();
                }
                else
                {
                    warnings.Add($"{owner} 的旧思考阶梯无法无损映射到单一路径，已丢弃，请重新配置");
                    return null;
                }
            }
        }

        path = NormalizePath(path ?? "");
        if (path.Length == 0)
        {
            warnings.Add($"{owner} 的思考阶梯缺 path，已丢弃（恢复继承语义）");
            return null;
        }
        if (parsed.Count == 0)
        {
            warnings.Add($"{owner} 的思考阶梯没有有效档位，已丢弃（恢复继承语义）");
            return null;
        }

        var ladder = new LadderConfig { Path = path, Levels = parsed };
        var defaultId = StringOf(obj["default"]) ?? StringOf(obj["defaultLevelId"]);
        if (defaultId is not null)
        {
            if (parsed.Any(level => level.Id == defaultId)) ladder.Default = defaultId;
            else warnings.Add($"{owner} 的 default「{defaultId}」不存在，已回落最左档");
        }
        return ladder;
    }

    private static bool HasPlainKey(JsonObject entry) =>
        !string.IsNullOrWhiteSpace(StringOf(entry["apiKey"]))
        || entry["auth"] is JsonObject auth && !string.IsNullOrWhiteSpace(StringOf(auth["apiKey"]));

    private static bool IsCipherShape(string value)
    {
        try
        {
            return Convert.FromBase64String(value).Length >= 28;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool TryGetArray(JsonObject? root, string name, out JsonArray? array)
    {
        array = root?[name] as JsonArray;
        return array is not null;
    }

    private static string? StringOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string NormalizePath(string path) =>
        string.Join('.', path.Split('.').Where(part => part.Length > 0));

    private static bool IsExplicitNull(JsonNode node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Null;

    private static bool IsHeaderName(string value) =>
        value.Length > 0 && value.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c));
}
