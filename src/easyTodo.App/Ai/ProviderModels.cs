using System.Text.Json.Nodes;

namespace easyTodo.App.Ai;

/// <summary>providers.json 顶层（开发文档 8.2）。</summary>
public sealed class AiProvidersConfig
{
    public int SchemaVersion { get; set; } = 1;
    public string? ActiveProviderId { get; set; }
    public List<ProviderConfig> Providers { get; set; } = [];
}

public sealed class ProviderConfig
{
    public required string Id { get; set; }
    public string Label { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string AuthType { get; set; } = "bearer";   // bearer | x-api-key:<头名> | none
    public string? ApiKeyCipher { get; set; }          // AES-256-GCM 密文（base64(nonce+密文+tag)）
    public string? DefaultModelId { get; set; }
    public List<AiParamDef> Params { get; set; } = [];
    public LadderConfig? Ladder { get; set; }
    public string? ActiveLevelId { get; set; }
    public List<AiModelConfig> Models { get; set; } = [];

    /// <summary>密钥不可用标记（主密钥丢失/密文损坏；不崩溃，UI 提示重录）。</summary>
    public bool KeyUnavailable { get; set; }
}

public sealed class AiParamDef
{
    public required string Key { get; set; }
    public JsonNode? Value { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class AiModelConfig
{
    public required string Id { get; set; }
    public string Label { get; set; } = "";
    public List<AiParamDef> Params { get; set; } = [];
    public LadderConfig? Ladder { get; set; }          // null = 继承厂商阶梯（缺省即继承）
    public Dictionary<string, JsonNode?> Extra { get; set; } = [];  // 点号键名逃生口
}

public sealed class LadderConfig
{
    public required string Path { get; set; }
    public string? DefaultLevelId { get; set; }
    public List<LadderLevel> Levels { get; set; } = [];

    /// <summary>解析档位：指定 id 合法则用它；否则 defaultLevelId；否则最左档（关闭）。找不到 → null。</summary>
    public LadderLevel? ResolveLevel(string? levelId)
    {
        LadderLevel? Resolve(string? id) => id is null ? null : Levels.FirstOrDefault(l => l.Id == id);

        var level = Resolve(levelId) ?? Resolve(DefaultLevelId) ?? Levels.FirstOrDefault();
        return level;
    }
}

public sealed record LadderLevel(string Id, string Label, JsonNode? Value);
