using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace easyTodo.App.Ai;

public sealed class AiConfigFileService
{
    private static readonly JsonSerializerOptions SaveOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _filePath;
    private readonly Func<string, byte[]> _masterKeyFactory;
    private readonly List<string> _warnings = [];
    private AiProvidersConfig _config = new();

    public AiConfigFileService(string? filePath = null, Func<string, byte[]>? masterKeyFactory = null)
    {
        _filePath = filePath
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "config", "providers.json");
        _masterKeyFactory = masterKeyFactory ?? CredentialStore.GetOrCreateMasterKey;
    }

    public string FilePath => _filePath;
    public IReadOnlyList<string> Warnings => _warnings;
    public AiProvidersConfig Config => _config;

    public void Load()
    {
        _warnings.Clear();
        if (!File.Exists(_filePath))
        {
            _config = new AiProvidersConfig();
            SaveInitialConfig();
            return;
        }

        string json;
        try
        {
            json = File.ReadAllText(_filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _config = new AiProvidersConfig();
            _warnings.Add($"AI 配置文件读取失败（保留原文件）：{ex.Message}");
            return;
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            _config = new AiProvidersConfig();
            SaveInitialConfig();
            return;
        }

        var result = ProviderCatalog.Load(json);
        _config = result.Config;
        _warnings.AddRange(result.Warnings);
        if (result.NeedsPlainKeyMigration)
            MigratePlainKeys(json);
    }

    private void MigratePlainKeys(string originalJson)
    {
        try
        {
            var root = JsonNode.Parse(originalJson) as JsonObject;
            var vendors = root?["vendors"] as JsonArray ?? root?["providers"] as JsonArray;
            if (root is null || vendors is null) return;

            var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var migrated = 0;
            foreach (var vendor in vendors.OfType<JsonObject>())
            {
                var plainKey = PlainKeyOf(vendor);
                if (plainKey is null) continue;

                var account = AccountOf(vendor);
                if (!keys.TryGetValue(account, out var masterKey))
                {
                    masterKey = _masterKeyFactory(account);
                    keys[account] = masterKey;
                }
                vendor["apiKeyCipher"] = ApiKeyCipher.Encrypt(plainKey, masterKey);
                vendor.Remove("apiKey");
                if (vendor["auth"] is JsonObject auth) auth.Remove("apiKey");
                migrated++;
            }

            if (migrated == 0) return;
            SaveRoot(root);
            Load();
            _warnings.Add($"{migrated} 条明文 API Key 已加密迁移，原文件只保留密文与凭据账户名");
        }
        catch (Exception ex)
        {
            _warnings.Add($"明文密钥迁移失败（保留原文件）：{ex.Message}");
        }
    }

    private void SaveInitialConfig()
    {
        try
        {
            Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _warnings.Add($"AI 配置文件初始化失败（保留原文件）：{ex.Message}");
        }
    }

    public void Save()
    {
        var node = JsonSerializer.SerializeToNode(_config, SaveOptions);
        if (node is JsonObject root) SaveRoot(root);
    }

    private void SaveRoot(JsonObject root)
    {
        var dir = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(dir);
        var tmp = _filePath + ".tmp";
        File.WriteAllText(tmp, root.ToJsonString(SaveOptions));
        File.Move(tmp, _filePath, overwrite: true);
    }

    public ProviderConfig? ActiveProvider() =>
        _config.Vendors.FirstOrDefault(p => p.Id == _config.ActiveVendorId) ?? _config.Vendors.FirstOrDefault();

    public ProviderConfig? FindProvider(string? id) =>
        _config.Vendors.FirstOrDefault(p => p.Id == id) ?? ActiveProvider();

    public AiModelConfig? DefaultModel(ProviderConfig provider) =>
        provider.Models.FirstOrDefault(m => m.Id == provider.DefaultModelId) ?? provider.Models.FirstOrDefault();

    public string? TryGetApiKey(ProviderConfig provider, out string? error)
    {
        error = null;
        if (provider.Auth.Type == "none") return "";
        if (provider.KeyUnavailable || provider.ApiKeyCipher is null)
        {
            error = "密钥不可用，请重新录入";
            return null;
        }

        try
        {
            return ApiKeyCipher.Decrypt(provider.ApiKeyCipher, _masterKeyFactory(AccountOf(provider)));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            provider.KeyUnavailable = true;
            error = "密文格式非法或已被篡改，请重新录入";
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            provider.KeyUnavailable = true;
            error = $"无法读取凭据管理器中的解密密钥：{ex.Message}";
            return null;
        }
    }

    public bool TrySetApiKey(ProviderConfig provider, string apiKey, out string? error)
    {
        error = null;
        if (provider.Auth.Type == "none" || string.IsNullOrWhiteSpace(apiKey))
        {
            provider.ApiKeyCipher = null;
            provider.KeyUnavailable = false;
            return true;
        }

        try
        {
            provider.ApiKeyCipher = ApiKeyCipher.Encrypt(apiKey.Trim(), _masterKeyFactory(AccountOf(provider)));
            provider.KeyUnavailable = false;
            return true;
        }
        catch (Exception ex)
        {
            provider.KeyUnavailable = true;
            error = $"密钥加密失败：{ex.Message}";
            return false;
        }
    }

    public void RotateMasterKeys()
    {
        var accounts = _config.Vendors.Select(AccountOf).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var account in accounts)
            CredentialStore.RegenerateMasterKey(account);
        foreach (var provider in _config.Vendors)
            provider.KeyUnavailable = true;
    }

    private static string AccountOf(ProviderConfig provider) =>
        CredentialStore.IsValidAccountName(provider.KeyringAccount) ? provider.KeyringAccount! : CredentialStore.AccountName;

    private static string AccountOf(JsonObject vendor)
    {
        var account = StringOf(vendor["keyringAccount"]);
        return CredentialStore.IsValidAccountName(account) ? account! : CredentialStore.AccountName;
    }

    private static string? PlainKeyOf(JsonObject vendor)
    {
        var key = StringOf(vendor["apiKey"]);
        if (!string.IsNullOrWhiteSpace(key)) return key;
        return vendor["auth"] is JsonObject auth ? StringOf(auth["apiKey"]) : null;
    }

    private static string? StringOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
