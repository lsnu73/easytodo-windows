using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace easyTodo.App.Ai;

/// <summary>
/// providers.json 文件服务：收敛加载 → 明文密钥自动加密迁移回写 → 解密取 Key（8.3/8.5）。
/// 收敛器只做结构收敛；解密失败 ≠ 解析失败——密文不可解时厂商标记"密钥不可用，请重新录入"，不崩溃。
/// </summary>
public sealed class AiConfigFileService
{
    private readonly string _filePath;
    private readonly List<string> _warnings = [];
    private AiProvidersConfig _config = new();

    public AiConfigFileService(string? filePath = null)
    {
        _filePath = filePath
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "config", "providers.json");
    }

    public IReadOnlyList<string> Warnings => _warnings;
    public AiProvidersConfig Config => _config;

    public void Load()
    {
        _warnings.Clear();
        if (!File.Exists(_filePath))
        {
            _config = new AiProvidersConfig();
            return;
        }

        var json = File.ReadAllText(_filePath);
        var result = ProviderCatalog.Load(json);
        _config = result.Config;
        _warnings.AddRange(result.Warnings);

        if (result.NeedsPlainKeyMigration)
            MigratePlainKeys(json);
    }

    /// <summary>明文 apiKey → 主密钥加密回写（唯一正确映射，自动迁移；迁移后请求结果与迁移前一致）。</summary>
    private void MigratePlainKeys(string originalJson)
    {
        try
        {
            var masterKey = CredentialStore.GetOrCreateMasterKey();
            var root = JsonNode.Parse(originalJson) as JsonObject;
            if (root?["providers"] is not JsonArray providers) return;

            var migrated = 0;
            foreach (var p in providers.OfType<JsonObject>())
            {
                if (p["apiKey"] is not JsonValue plain || !plain.TryGetValue<string>(out var plainKey) || string.IsNullOrWhiteSpace(plainKey))
                    continue;
                var id = p["id"] is JsonValue idv ? idv.GetValue<string>() : "?";
                p["apiKeyCipher"] = ApiKeyCipher.Encrypt(plainKey, masterKey);
                p.Remove("apiKey");
                migrated++;
                _warnings.Add($"厂商「{id}」明文密钥已加密迁移（文件中不再存在明文）");
            }

            if (migrated > 0)
            {
                SaveRoot(root);
                Load(); // 重新收敛（此时已无明文）
            }
        }
        catch (Exception ex)
        {
            _warnings.Add($"明文密钥迁移失败（保留原文件）?：{ex.Message}");
        }
    }

    /// <summary>保存配置（原子写）。</summary>
    public void Save()
    {
        var node = JsonSerializer.SerializeToNode(_config);
        if (node is JsonObject root) SaveRoot(root);
    }

    private void SaveRoot(JsonObject root)
    {
        var dir = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(dir);
        var tmp = _filePath + ".tmp";
        File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, _filePath, overwrite: true);
    }

    /// <summary>当前激活厂商；无可用配置 → null（AI 降级链入口）。</summary>
    public ProviderConfig? ActiveProvider() =>
        _config.Providers.FirstOrDefault(p => p.Id == _config.ActiveProviderId) ?? _config.Providers.FirstOrDefault();

    /// <summary>解密激活厂商的 API Key；未配置/不可用 → null（触发降级链）。</summary>
    public string? TryGetApiKey(ProviderConfig provider, out string? error)
    {
        error = null;
        if (provider.AuthType == "none") return ""; // 本地 Ollama 免鉴权
        if (provider.KeyUnavailable || provider.ApiKeyCipher is null)
        {
            error = "密钥不可用，请重新录入";
            return null;
        }

        try
        {
            var masterKey = CredentialStore.GetOrCreateMasterKey();
            return ApiKeyCipher.Decrypt(provider.ApiKeyCipher, masterKey);
        }
        catch (FormatException)
        {
            provider.KeyUnavailable = true;
            error = "密文格式非法，请重新录入";
            return null;
        }
        catch (CryptographicException)
        {
            provider.KeyUnavailable = true;
            error = "密钥无法解密（主密钥可能已轮换/丢失），请重新录入";
            return null;
        }
    }
}
