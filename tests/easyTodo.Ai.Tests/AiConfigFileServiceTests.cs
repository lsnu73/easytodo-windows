using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using easyTodo.App.Ai;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

public sealed class AiConfigFileServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-config-tests", Guid.NewGuid().ToString("N"));
    private readonly string _file;

    public AiConfigFileServiceTests()
    {
        _file = Path.Combine(_dir, "providers.json");
        Directory.CreateDirectory(_dir);
    }

    [Fact]
    public void Legacy_configuration_loads_and_saves_in_canonical_schema()
    {
        File.WriteAllText(_file, """
            {
              "activeProviderId": "legacy",
              "providers": [{
                "id": "legacy",
                "label": "旧厂商",
                "baseUrl": "https://example.test/v1",
                "authType": "bearer",
                "params": [{ "key": "temperature", "value": 0.7 }],
                "defaultModelId": "m1",
                "models": [{
                  "id": "m1",
                  "params": [{ "key": "top_p", "value": 0.9 }],
                  "extra": { "reasoning": { "enabled": true } },
                  "ladder": {
                    "path": "reasoning_effort",
                    "defaultLevelId": "off",
                    "levels": [{ "id": "off", "value": null }]
                  }
                }]
              }]
            }
            """);
        var service = new AiConfigFileService(_file, _ => new byte[32]);

        service.Load();
        service.Save();

        service.Config.ActiveVendorId.ShouldBe("legacy");
        service.Config.Vendors[0].DefaultModelId.ShouldBe("m1");
        service.Config.Vendors[0].Models[0].Fallback.ContainsKey("reasoning").ShouldBeTrue();
        var saved = JsonNode.Parse(File.ReadAllText(_file))!.AsObject();
        saved["schemaVersion"]!.GetValue<int>().ShouldBe(2);
        saved["providers"].ShouldBeNull();
        saved["vendors"].ShouldNotBeNull();
        saved["activeVendorId"]!.GetValue<string>().ShouldBe("legacy");
        var vendor = saved["vendors"]![0]!.AsObject();
        vendor["auth"].ShouldNotBeNull();
        vendor["params"].ShouldBeNull();
        var model = vendor["models"]![0]!.AsObject();
        model["fallback"].ShouldNotBeNull();
        model["extra"].ShouldBeNull();
        model["ladder"]!["defaultLevelId"].ShouldBeNull();
    }

    [Fact]
    public void Plain_keys_are_all_encrypted_before_file_is_replaced()
    {
        File.WriteAllText(_file, """
            {
              "activeVendorId": "a",
              "vendors": [
                { "id": "a", "baseUrl": "https://a.test/v1", "keyringAccount": "account/a", "apiKey": "sk-a" },
                { "id": "b", "baseUrl": "https://b.test/v1", "auth": { "type": "x-api-key", "apiKey": "sk-b" } }
              ]
            }
            """);
        var calls = new Dictionary<string, int>(StringComparer.Ordinal);
        var service = new AiConfigFileService(_file, account =>
        {
            calls[account] = calls.GetValueOrDefault(account) + 1;
            return SHA256.HashData(Encoding.UTF8.GetBytes(account));
        });

        service.Load();

        var text = File.ReadAllText(_file);
        text.ShouldNotContain("sk-a");
        text.ShouldNotContain("sk-b");
        text.ShouldNotContain("\"apiKey\"");
        calls["account/a"].ShouldBe(1);
        calls[CredentialStore.AccountName].ShouldBe(1);
        service.TryGetApiKey(service.FindProvider("a")!, out var aError).ShouldBe("sk-a");
        aError.ShouldBeNull();
        service.TryGetApiKey(service.FindProvider("b")!, out var bError).ShouldBe("sk-b");
        bError.ShouldBeNull();
    }

    [Fact]
    public void Failed_migration_preserves_original_plaintext_file()
    {
        const string original = """
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "apiKey": "sk-plain" }] }
            """;
        File.WriteAllText(_file, original);
        var service = new AiConfigFileService(_file, _ => throw new IOException("credential unavailable"));

        service.Load();

        File.ReadAllText(_file).ShouldBe(original);
        service.Warnings.ShouldContain(warning => warning.Contains("迁移失败"));
        service.Config.Vendors[0].KeyUnavailable.ShouldBeTrue();
    }

    [Fact]
    public void Invalid_numeric_account_uses_default_account_during_migration()
    {
        File.WriteAllText(_file, """
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "keyringAccount": 123, "apiKey": "sk-plain" }] }
            """);
        string? usedAccount = null;
        var service = new AiConfigFileService(_file, account =>
        {
            usedAccount = account;
            return new byte[32];
        });

        service.Load();

        usedAccount.ShouldBe(CredentialStore.AccountName);
        service.TryGetApiKey(service.Config.Vendors[0], out var error).ShouldBe("sk-plain");
        error.ShouldBeNull();
    }

    [Fact]
    public void Numeric_api_key_is_not_migrated_as_text()
    {
        const string original = """
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "apiKey": 12345 }] }
            """;
        File.WriteAllText(_file, original);
        var service = new AiConfigFileService(_file, _ => throw new InvalidOperationException("must not request a key"));

        service.Load();

        File.ReadAllText(_file).ShouldBe(original);
        service.Config.Vendors[0].ApiKeyCipher.ShouldBeNull();
    }

    [Fact]
    public void Master_key_credentials_persist_on_the_local_machine()
    {
        var field = typeof(CredentialStore).GetField("PersistLocalMachine", BindingFlags.Static | BindingFlags.NonPublic);
        field.ShouldNotBeNull();

        field.GetRawConstantValue().ShouldBe(2);
    }

    [Fact]
    public void Legacy_easyTodo_credential_comment_is_still_recognized_as_owned()
    {
        var method = typeof(CredentialStore).GetMethod("IsOwnedComment", BindingFlags.Static | BindingFlags.NonPublic);
        method.ShouldNotBeNull();

        method.Invoke(null, ["easyTodo providers.json API Key 加密主密钥"]).ShouldBe(true);
        method.Invoke(null, ["easyTodo AI 配置加密主密钥"]).ShouldBe(true);
        method.Invoke(null, ["another application"]).ShouldBe(false);
    }

    [Fact]
    public void Corrupt_cipher_marks_key_unavailable_without_throwing()
    {
        File.WriteAllText(_file, """
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "apiKeyCipher": "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" }] }
            """);
        var service = new AiConfigFileService(_file, _ => new byte[32]);
        service.Load();

        service.TryGetApiKey(service.Config.Vendors[0], out var error).ShouldBeNull();
        error.ShouldNotBeNullOrEmpty();
        service.Config.Vendors[0].KeyUnavailable.ShouldBeTrue();
    }

    [Fact]
    public void Missing_config_with_unwritable_parent_does_not_crash_load()
    {
        var blockedParent = Path.Combine(_dir, "blocked");
        File.WriteAllText(blockedParent, "not a directory");
        var service = new AiConfigFileService(Path.Combine(blockedParent, "providers.json"), _ => new byte[32]);

        service.Load();

        service.Config.Vendors.ShouldBeEmpty();
        service.Warnings.ShouldContain(warning => warning.Contains("初始化失败"));
        File.ReadAllText(blockedParent).ShouldBe("not a directory");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }
}
