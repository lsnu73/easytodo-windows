using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace easyTodo.App.Ai;

public static class AiProtocols
{
    public const string OpenAiCompatible = "openai-compatible";
}

public sealed class AiProvidersConfig
{
    public int SchemaVersion { get; set; } = 2;
    public string? ActiveVendorId { get; set; }
    public List<ProviderConfig> Vendors { get; set; } = [];

    [JsonIgnore]
    public string? ActiveProviderId
    {
        get => ActiveVendorId;
        set => ActiveVendorId = value;
    }

    [JsonIgnore]
    public List<ProviderConfig> Providers
    {
        get => Vendors;
        set => Vendors = value;
    }
}

public sealed class ProviderConfig
{
    public required string Id { get; set; }
    public string Label { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string Protocol { get; set; } = AiProtocols.OpenAiCompatible;
    public ProviderAuthConfig Auth { get; set; } = new();
    public string? KeyringAccount { get; set; }
    public string? ApiKeyCipher { get; set; }
    public string? DefaultModelId { get; set; }
    public List<AiParamDef> StaticParams { get; set; } = [];
    public LadderConfig? Ladder { get; set; }
    public string? ActiveLevelId { get; set; }
    public List<AiModelConfig> Models { get; set; } = [];

    [JsonIgnore]
    public bool KeyUnavailable { get; set; }

    [JsonIgnore]
    public string AuthType
    {
        get => Auth.Type == "x-api-key" && !string.IsNullOrWhiteSpace(Auth.HeaderName)
            ? $"x-api-key:{Auth.HeaderName}"
            : Auth.Type;
        set
        {
            if (value.StartsWith("x-api-key:", StringComparison.Ordinal))
            {
                Auth.Type = "x-api-key";
                Auth.HeaderName = value["x-api-key:".Length..].Trim();
            }
            else
            {
                Auth.Type = value;
            }
        }
    }

    [JsonIgnore]
    public List<AiParamDef> Params
    {
        get => StaticParams;
        set => StaticParams = value;
    }
}

public sealed class ProviderAuthConfig
{
    public string Type { get; set; } = "bearer";
    public string? HeaderName { get; set; }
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
    public List<AiParamDef> StaticParams { get; set; } = [];
    public LadderConfig? Ladder { get; set; }
    public Dictionary<string, JsonNode?> Fallback { get; set; } = [];
    public string? ActiveLevelId { get; set; }

    [JsonIgnore]
    public List<AiParamDef> Params
    {
        get => StaticParams;
        set => StaticParams = value;
    }

    [JsonIgnore]
    public Dictionary<string, JsonNode?> Extra
    {
        get => Fallback;
        set => Fallback = value;
    }
}

public sealed class LadderConfig
{
    public required string Path { get; set; }
    public string? Default { get; set; }
    public List<LadderLevel> Levels { get; set; } = [];

    [JsonIgnore]
    public string? DefaultLevelId
    {
        get => Default;
        set => Default = value;
    }

    public LadderLevel? ResolveLevel(string? levelId)
    {
        LadderLevel? Resolve(string? id) => id is null ? null : Levels.FirstOrDefault(l => l.Id == id);
        return Resolve(levelId) ?? Resolve(Default) ?? Levels.FirstOrDefault();
    }
}

public sealed record LadderLevel(string Id, string Label, JsonNode? Value);

public sealed record AiProviderTemplate(
    string Id,
    string Label,
    string BaseUrl,
    string AuthType = "bearer",
    LadderConfig? Ladder = null)
{
    public ProviderConfig CreateProvider() => new()
    {
        Id = Id,
        Label = Label,
        BaseUrl = BaseUrl,
        AuthType = AuthType,
        Ladder = Ladder is null
            ? null
            : new LadderConfig
            {
                Path = Ladder.Path,
                Default = Ladder.Default,
                Levels = Ladder.Levels.Select(level =>
                    new LadderLevel(level.Id, level.Label, level.Value?.DeepClone())).ToList(),
            },
    };
}

public static class AiProviderTemplates
{
    public static IReadOnlyList<AiProviderTemplate> All { get; } =
    [
        new("zhipu-glm", "智谱 GLM", "https://open.bigmodel.cn/api/paas/v4", Ladder: Thinking("reasoning_effort", "off",
            ("off", "关闭", "null"), ("low", "低", "\"low\""), ("high", "高", "\"high\""), ("max", "最高", "\"max\""))),
        new("deepseek", "DeepSeek", "https://api.deepseek.com/v1"),
        new("aliyun-qwen", "阿里云百炼 Qwen", "https://dashscope.aliyuncs.com/compatible-mode/v1", Ladder: Thinking("enable_thinking", "off",
            ("off", "关闭", "false"), ("on", "开启", "true"))),
        new("moonshot-kimi", "月之暗面 Kimi", "https://api.moonshot.cn/v1"),
        new("volcengine-ark", "火山方舟 豆包", "https://ark.cn-beijing.volces.com/api/v3", Ladder: Thinking("thinking.type", "disabled",
            ("disabled", "关闭", "\"disabled\""), ("auto", "自动", "\"auto\""), ("enabled", "开启", "\"enabled\""))),
        new("siliconflow", "硅基流动 SiliconFlow", "https://api.siliconflow.cn/v1"),
        new("minimax", "MiniMax", "https://api.minimax.chat/v1"),
        new("stepfun", "阶跃星辰 StepFun", "https://api.stepfun.com/v1"),
        new("tencent-hunyuan", "腾讯混元", "https://api.hunyuan.cloud.tencent.com/v1"),
        new("baidu-qianfan", "百度千帆", "https://qianfan.baidubce.com/v2"),
        new("custom", "自定义 / 本地", "", "none"),
    ];

    public static AiProviderTemplate? Find(string? id) =>
        All.FirstOrDefault(template => template.Id == id);

    private static LadderConfig Thinking(string path, string defaultId, params (string Id, string Label, string Json)[] levels) => new()
    {
        Path = path,
        Default = defaultId,
        Levels = levels.Select(level => new LadderLevel(level.Id, level.Label, JsonNode.Parse(level.Json))).ToList(),
    };
}
