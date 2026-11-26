using easyTodo.App.Ai;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

/// <summary>ProviderCatalog 收敛器（开发文档 8.7 清单 6–8：喂损坏 JSON，永不抛异常）。</summary>
public class ProviderCatalogTests
{
    [Fact]
    public void Not_json_returns_empty_config_with_warning()
    {
        var r = ProviderCatalog.Load("这不是 JSON {{{");

        r.Config.Providers.ShouldBeEmpty();
        r.Warnings.ShouldNotBeEmpty();
    }

    [Fact]
    public void Root_not_object_returns_empty()
    {
        var r = ProviderCatalog.Load("[1,2,3]");
        r.Config.Providers.ShouldBeEmpty();
    }

    [Fact]
    public void Missing_providers_array_returns_empty()
    {
        var r = ProviderCatalog.Load("""{ "schemaVersion": 1 }""");
        r.Config.Providers.ShouldBeEmpty();
        r.Warnings.ShouldContain(w => w.Contains("providers"));
    }

    [Fact]
    public void Entry_without_id_is_dropped()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [ { "label": "无 id" } ] }
            """);
        r.Config.Providers.ShouldBeEmpty();
        r.Warnings.ShouldContain(w => w.Contains("缺 id"));
    }

    [Fact]
    public void Duplicate_ids_keep_first()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [ { "id": "a" }, { "id": "a", "label": "second" } ] }
            """);
        r.Config.Providers.Count.ShouldBe(1);
        r.Warnings.ShouldContain(w => w.Contains("重复"));
    }

    [Fact]
    public void Dangling_active_provider_falls_back_to_first()
    {
        var r = ProviderCatalog.Load("""
            { "activeProviderId": "ghost", "providers": [ { "id": "a" } ] }
            """);
        r.Config.ActiveProviderId.ShouldBe("a");
        r.Warnings.ShouldContain(w => w.Contains("回落首个厂商"));
    }

    [Fact]
    public void Protected_param_key_is_removed()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [ { "id": "a", "params": [ { "key": "model", "value": "hijack" } ] } ] }
            """);
        r.Config.Providers[0].Params.ShouldBeEmpty();
        r.Warnings.ShouldContain(w => w.Contains("传输独占键"));
    }

    [Fact]
    public void Plain_api_key_sets_migration_marker()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [ { "id": "a", "apiKey": "sk-plain" } ] }
            """);
        r.NeedsPlainKeyMigration.ShouldBeTrue();
        r.Config.Providers[0].KeyUnavailable.ShouldBeTrue();
    }

    [Fact]
    public void Invalid_cipher_base64_marks_unavailable()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [ { "id": "a", "apiKeyCipher": "!!!not-base64!!!" } ] }
            """);
        r.Config.Providers[0].ApiKeyCipher.ShouldBeNull();
        r.Config.Providers[0].KeyUnavailable.ShouldBeTrue();
        r.Warnings.ShouldContain(w => w.Contains("重新录入"));
    }

    [Fact]
    public void Invalid_ladder_is_dropped()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [ { "id": "a", "ladder": { "levels": [] } } ] }
            """);
        r.Config.Providers[0].Ladder.ShouldBeNull();
        r.Warnings.ShouldContain(w => w.Contains("阶梯"));
    }

    [Fact]
    public void Dangling_default_model_falls_back_to_first()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [ { "id": "a", "defaultModelId": "ghost", "models": [ { "id": "m1" }, { "id": "m2" } ] } ] }
            """);
        r.Config.Providers[0].DefaultModelId.ShouldBe("m1");
    }

    [Fact]
    public void Model_ladder_null_means_inherit()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [ { "id": "a", "ladder": { "path": "effort", "levels": [ { "id": "off", "value": null } ] }, "models": [ { "id": "m1", "ladder": null } ] } ] }
            """);
        r.Config.Providers[0].Models[0].Ladder.ShouldBeNull(); // 缺省即继承
    }

    [Fact]
    public void Canonical_vendor_schema_preserves_model_fallback_and_active_level()
    {
        var r = ProviderCatalog.Load("""
            {
              "schemaVersion": 2,
              "activeVendorId": "v2",
              "vendors": [{
                "id": "v2",
                "protocol": "openai-compatible",
                "auth": { "type": "x-api-key", "headerName": "X-Custom-Key" },
                "keyringAccount": "account/v2",
                "staticParams": [{ "key": "temperature", "value": 0.7 }],
                "models": [{
                  "id": "m2",
                  "staticParams": [{ "key": "temperature", "value": 0.2 }],
                  "fallback": { "options.a": null, "options.b": 2 },
                  "activeLevelId": "high",
                  "ladder": { "path": "reasoning_effort", "default": "off", "levels": [
                    { "id": "off", "value": null },
                    { "id": "high", "value": "high" }
                  ] }
                }]
              }]
            }
            """);

        r.Config.SchemaVersion.ShouldBe(2);
        r.Config.ActiveVendorId.ShouldBe("v2");
        var provider = r.Config.Vendors[0];
        provider.Auth.Type.ShouldBe("x-api-key");
        provider.Auth.HeaderName.ShouldBe("X-Custom-Key");
        provider.KeyringAccount.ShouldBe("account/v2");
        var model = provider.Models[0];
        model.StaticParams[0].Value!.ToJsonString().ShouldBe("0.2");
        model.Fallback.ContainsKey("options.a").ShouldBeTrue();
        model.Fallback["options.a"].ShouldBeNull();
        model.ActiveLevelId.ShouldBe("high");
        model.Ladder!.Default.ShouldBe("off");
    }

    [Fact]
    public void Legacy_single_key_ladder_is_migrated_losslessly()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [{ "id": "a", "ladder": { "levels": [
              { "id": "off", "params": {} },
              { "id": "high", "params": { "reasoning_effort": "high" } }
            ] } }] }
            """);

        var ladder = r.Config.Vendors[0].Ladder;
        ladder.ShouldNotBeNull();
        ladder.Path.ShouldBe("reasoning_effort");
        ladder.Levels[1].Value!.ToJsonString().ShouldBe("\"high\"");
    }

    [Fact]
    public void Legacy_multi_key_ladder_is_dropped_instead_of_guessed()
    {
        var r = ProviderCatalog.Load("""
            { "providers": [{ "id": "a", "ladder": { "levels": [
              { "id": "high", "params": { "reasoning_effort": "high", "temperature": 0.2 } }
            ] } }] }
            """);

        r.Config.Vendors[0].Ladder.ShouldBeNull();
        r.Warnings.ShouldContain(warning => warning.Contains("无法无损映射"));
    }

    [Fact]
    public void Malformed_nodes_are_skipped_without_crashing()
    {
        var r = ProviderCatalog.Load("""
            { "vendors": [
              null,
              5,
              { "id": 7 },
              {
                "id": "ok",
                "auth": { "type": 9 },
                "keyringAccount": "bad\naccount",
                "staticParams": [null, 3, { "key": 8 }, { "key": "temperature", "enabled": "yes", "value": 0.5 }],
                "models": [null, { "id": false }, { "id": "m", "fallback": 4 }]
              }
            ] }
            """);

        r.Config.Vendors.Count.ShouldBe(1);
        r.Config.Vendors[0].Auth.Type.ShouldBe("bearer");
        r.Config.Vendors[0].KeyringAccount.ShouldBeNull();
        r.Config.Vendors[0].StaticParams.Count.ShouldBe(1);
        r.Config.Vendors[0].Models.Count.ShouldBe(1);
        r.Warnings.ShouldNotBeEmpty();
    }

    [Fact]
    public void Invalid_base_url_is_marked_unavailable_with_warning()
    {
        var r = ProviderCatalog.Load("""
            { "vendors": [{ "id": "a", "baseUrl": "file:///tmp/not-http" }] }
            """);

        r.Config.Vendors[0].BaseUrl.ShouldBeEmpty();
        r.Warnings.ShouldContain(warning => warning.Contains("baseUrl"));
    }

    [Fact]
    public void Never_throws_on_garbage_input()
    {
        var samples = new[] { "", "null", "42", "\"str\"", "{}", "{ \"providers\": 5 }", "{ \"providers\": [ null ] }" };
        foreach (var sample in samples)
        {
            var r = ProviderCatalog.Load(sample);
            r.Config.ShouldNotBeNull();
        }
    }
}
