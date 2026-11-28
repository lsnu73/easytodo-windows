using System.Text.Json.Nodes;
using System.Text.Json;
using easyTodo.App.Ai;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

/// <summary>RequestBodyComposer 合并引擎（开发文档 8.7 清单 1–5）。</summary>
public class RequestBodyComposerTests
{
    private static ProviderConfig Provider(params AiParamDef[] ps)
    {
        var p = new ProviderConfig { Id = "test", Label = "测试", BaseUrl = "http://x/v1" };
        p.Params.AddRange(ps);
        return p;
    }

    private static AiParamDef Param(string key, object? value, bool enabled = true) => new()
    {
        Key = key,
        Value = value is null ? null : JsonSerializer.SerializeToNode(value),
        Enabled = enabled,
    };

    [Fact]
    public void Provider_params_then_model_params_override_same_key()
    {
        var provider = Provider(Param("temperature", 0.7));
        var model = new AiModelConfig { Id = "m" };
        model.Params.Add(Param("temperature", 0.2));

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, model);

        body["temperature"]!.ToJsonString().ShouldBe("0.2"); // 同键整体替换
    }

    [Fact]
    public void Protected_key_from_params_is_skipped_with_warning()
    {
        var provider = Provider(Param("messages", "劫持"));

        var (body, warnings) = RequestBodyComposer.ComposeUserLayer(provider, null);

        body.ContainsKey("messages").ShouldBeFalse();
        warnings.ShouldContain(w => w.Contains("传输独占键"));
    }

    [Fact]
    public void Protected_key_from_ladder_path_is_skipped()
    {
        var provider = Provider();
        provider.Ladder = new LadderConfig
        {
            Path = "model",
            Levels = [new LadderLevel("high", "深度", JsonSerializer.SerializeToNode("high"))],
        };

        var (body, warnings) = RequestBodyComposer.ComposeUserLayer(provider, null);

        body.ContainsKey("model").ShouldBeFalse();
        warnings.ShouldContain(w => w.Contains("传输独占键"));
    }

    [Fact]
    public void Protected_key_from_extra_is_skipped()
    {
        var provider = Provider();
        var model = new AiModelConfig { Id = "m" };
        model.Extra["stream"] = JsonSerializer.SerializeToNode(true);

        var (body, warnings) = RequestBodyComposer.ComposeUserLayer(provider, model);

        body.ContainsKey("stream").ShouldBeFalse();
        warnings.ShouldContain(w => w.Contains("传输独占键"));
    }

    [Fact]
    public void Fallback_overrides_provider_model_and_ladder_values()
    {
        var provider = Provider(Param("temperature", 0.7));
        provider.Ladder = new LadderConfig
        {
            Path = "temperature",
            Levels = [new LadderLevel("high", "高", JsonSerializer.SerializeToNode(0.4))],
        };
        provider.ActiveLevelId = "high";
        var model = new AiModelConfig { Id = "m" };
        model.StaticParams.Add(Param("temperature", 0.2));
        model.Fallback["temperature"] = JsonSerializer.SerializeToNode(0.1);

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, model);

        body["temperature"]!.ToJsonString().ShouldBe("0.1");
    }

    [Fact]
    public void Fallback_deep_merge_keeps_siblings_and_skips_protected_key()
    {
        var provider = Provider(Param("options.a", 1));
        var model = new AiModelConfig { Id = "m" };
        model.Fallback["options.b"] = JsonSerializer.SerializeToNode(2);
        model.Fallback["stream"] = JsonSerializer.SerializeToNode(true);

        var (body, warnings) = RequestBodyComposer.ComposeUserLayer(provider, model);

        var options = body["options"]!.AsObject();
        options["a"]!.ToJsonString().ShouldBe("1");
        options["b"]!.ToJsonString().ShouldBe("2");
        body.ContainsKey("stream").ShouldBeFalse();
        warnings.ShouldContain(w => w.Contains("Fallback") && w.Contains("传输独占键"));
    }

    [Fact]
    public void Ladder_off_level_emits_nothing()
    {
        var provider = Provider();
        provider.Ladder = new LadderConfig
        {
            Path = "reasoning_effort",
            DefaultLevelId = "off",
            Levels = [new LadderLevel("off", "关闭", null), new LadderLevel("high", "深度", JsonSerializer.SerializeToNode("high"))],
        };
        provider.ActiveLevelId = "off";

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, null);

        body.ContainsKey("reasoning_effort").ShouldBeFalse(); // 关闭档 value=null → 整键不发
    }

    [Fact]
    public void Ladder_active_level_applies()
    {
        var provider = Provider();
        provider.Ladder = new LadderConfig
        {
            Path = "reasoning_effort",
            DefaultLevelId = "off",
            Levels = [new LadderLevel("off", "关闭", null), new LadderLevel("high", "深度", JsonSerializer.SerializeToNode("high"))],
        };
        provider.ActiveLevelId = "high";

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, null);

        body["reasoning_effort"]!.ToJsonString().ShouldBe("\"high\"");
    }

    [Fact]
    public void Invalid_level_id_falls_back_to_default_then_leftmost()
    {
        var provider = Provider();
        provider.Ladder = new LadderConfig
        {
            Path = "reasoning_effort",
            DefaultLevelId = "off",
            Levels = [new LadderLevel("off", "关闭", null), new LadderLevel("high", "深度", JsonSerializer.SerializeToNode("high"))],
        };
        provider.ActiveLevelId = "不存在的档";

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, null);

        body.ContainsKey("reasoning_effort").ShouldBeFalse(); // 回落 off（null）→ 不发
    }

    [Fact]
    public void Model_ladder_overrides_provider_ladder()
    {
        var provider = Provider();
        provider.Ladder = new LadderConfig { Path = "p_ladder", Levels = [new LadderLevel("a", "A", JsonSerializer.SerializeToNode(1))] };
        var model = new AiModelConfig
        {
            Id = "m",
            Ladder = new LadderConfig { Path = "m_ladder", Levels = [new LadderLevel("b", "B", JsonSerializer.SerializeToNode(2))] },
        };

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, model);

        body.ContainsKey("p_ladder").ShouldBeFalse();
        body["m_ladder"]!.ToJsonString().ShouldBe("2");
    }

    [Fact]
    public void Model_level_is_ignored_when_model_inherits_provider_ladder()
    {
        var provider = Provider();
        provider.Ladder = new LadderConfig
        {
            Path = "reasoning_effort",
            Levels = [new LadderLevel("off", "关闭", null), new LadderLevel("high", "深度", JsonSerializer.SerializeToNode("high"))],
        };
        provider.ActiveLevelId = "off";
        var model = new AiModelConfig { Id = "m", ActiveLevelId = "high" };

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, model);

        body.ContainsKey("reasoning_effort").ShouldBeFalse();
    }

    [Fact]
    public void Dot_path_creates_nested_object()
    {
        var provider = Provider(Param("provider_options.truncate", true));

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, null);

        body["provider_options"]!.AsObject()["truncate"]!.ToJsonString().ShouldBe("true");
    }

    [Fact]
    public void Extra_object_deep_merge_keeps_sibling_keys()
    {
        var provider = Provider(Param("options.a", 1));
        var model = new AiModelConfig { Id = "m" };
        model.Extra["options.b"] = JsonSerializer.SerializeToNode(2);

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, model);

        var options = body["options"]!.AsObject();
        options["a"]!.ToJsonString().ShouldBe("1");
        options["b"]!.ToJsonString().ShouldBe("2");
    }

    [Fact]
    public void Extra_null_is_tombstone_and_removes_key_from_final_request()
    {
        var provider = Provider(Param("options.a", 1));
        var model = new AiModelConfig { Id = "m" };
        model.Extra["options.a"] = null;

        var (patch, _) = RequestBodyComposer.ComposeUserLayer(provider, model);
        var (body, _) = RequestBodyComposer.ComposeRequest(
            provider,
            model,
            JsonSerializer.SerializeToNode(new { options = new { a = 1, b = 2 } })!.AsObject());

        patch["options"]!.AsObject().ContainsKey("a").ShouldBeTrue();
        patch["options"]!.AsObject()["a"].ShouldBeNull();
        body["options"]!.AsObject().ContainsKey("a").ShouldBeFalse();
        body["options"]!.AsObject()["b"]!.ToJsonString().ShouldBe("2");
    }

    [Fact]
    public void Disabled_and_null_params_are_skipped()
    {
        var provider = Provider(Param("temperature", 0.5, enabled: false), Param("top_p", null));

        var (body, _) = RequestBodyComposer.ComposeUserLayer(provider, null);

        body.ContainsKey("temperature").ShouldBeFalse();
        body.ContainsKey("top_p").ShouldBeFalse();
    }
}
