using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using easyTodo.App.Ai;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class SettingsAiConfigurationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "easyTodo-settings-ai-tests", Guid.NewGuid().ToString("N"));
    private readonly string _configPath;
    private readonly SettingsStore _settings;

    public SettingsAiConfigurationTests()
    {
        Directory.CreateDirectory(_dir);
        _configPath = Path.Combine(_dir, "providers.json");
        _settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
    }

    [Fact]
    public void Model_and_level_selection_are_loaded_from_configuration()
    {
        WriteConfig("""
            {
              "activeVendorId": "a",
              "vendors": [{
                "id": "a",
                "label": "厂商 A",
                "baseUrl": "https://a.test/v1",
                "defaultModelId": "m1",
                "models": [
                  { "id": "m1", "activeLevelId": "high", "ladder": {
                    "path": "reasoning_effort", "default": "off",
                    "levels": [{ "id": "off", "value": null }, { "id": "high", "label": "深度", "value": "high" }]
                  } },
                  { "id": "m2", "ladder": {
                    "path": "reasoning_effort", "default": "off",
                    "levels": [{ "id": "off", "value": null }, { "id": "high", "label": "深度", "value": "high" }]
                  } }
                ]
              }]
            }
            """);

        var vm = NewViewModel();

        vm.AiProviderId.ShouldBe("a");
        vm.AiDefaultModelId.ShouldBe("m1");
        vm.SelectedLevel.ShouldBe("high");
        vm.AiModels.Select(model => model.Id).ShouldBe(["m1", "m2"]);
        vm.AiSelectionSummary.ShouldContain("思考：深度");
    }

    [Fact]
    public void Selecting_model_persists_default_and_level_on_that_model()
    {
        WriteConfig("""
            { "activeVendorId": "a", "vendors": [{
              "id": "a", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "activeLevelId": "off",
              "models": [
                { "id": "m1", "activeLevelId": "high" },
                { "id": "m2", "activeLevelId": "off", "ladder": { "path": "effort", "default": "off",
                  "levels": [{ "id": "off", "value": null }, { "id": "high", "value": "high" }] } }
              ]
            }] }
            """);
        var vm = NewViewModel();

        vm.SelectModel("m2").ShouldBeTrue();
        vm.SelectedLevel.ShouldBe("off");
        vm.SaveProvider(notify: false).ShouldBeTrue();

        var service = NewService();
        service.Load();
        var provider = service.FindProvider("a")!;
        provider.DefaultModelId.ShouldBe("m2");
        provider.Models.Single(model => model.Id == "m1").ActiveLevelId.ShouldBe("high");
        provider.Models.Single(model => model.Id == "m2").ActiveLevelId.ShouldBe("off");
        provider.ActiveLevelId.ShouldBe("off");
    }

    [Fact]
    public void Empty_key_input_does_not_erase_saved_cipher()
    {
        var service = NewService();
        service.Load();
        var provider = new ProviderConfig
        {
            Id = "a",
            Label = "厂商 A",
            BaseUrl = "https://a.test/v1",
            DefaultModelId = "m1",
            Models = [new AiModelConfig { Id = "m1" }],
        };
        service.Config.Vendors.Add(provider);
        service.TrySetApiKey(provider, "sk-existing", out _).ShouldBeTrue();
        service.Save();
        var vm = NewViewModel();

        vm.AiApiKey.ShouldBeEmpty();
        vm.SaveProvider(notify: false).ShouldBeTrue();

        var reloaded = NewService();
        reloaded.Load();
        reloaded.TryGetApiKey(reloaded.FindProvider("a")!, out var error).ShouldBe("sk-existing");
        error.ShouldBeNull();
    }

    [Fact]
    public void Entered_key_is_encrypted_and_input_is_cleared()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "models": [{ "id": "m1" }] }] }
            """);
        var vm = NewViewModel();
        vm.AiApiKey = "sk-new-secret";

        vm.SaveProvider(notify: false).ShouldBeTrue();

        vm.AiApiKey.ShouldBeEmpty();
        File.ReadAllText(_configPath).ShouldNotContain("sk-new-secret");
        var service = NewService();
        service.Load();
        service.TryGetApiKey(service.FindProvider("a")!, out var error).ShouldBe("sk-new-secret");
        error.ShouldBeNull();
    }

    [Fact]
    public void Reload_discovers_manually_added_provider()
    {
        WriteConfig("""
            { "activeVendorId": "a", "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1" }] }
            """);
        var vm = NewViewModel();
        File.WriteAllText(_configPath, """
            { "activeVendorId": "manual", "vendors": [{ "id": "manual", "label": "手工厂商", "baseUrl": "https://manual.test/v1" }] }
            """);

        vm.ReloadAiConfiguration();

        vm.AiProviderId.ShouldBe("manual");
        vm.AiLabel.ShouldBe("手工厂商");
        vm.AiProviders.Single().Id.ShouldBe("manual");
    }

    [Fact]
    public void Failed_model_edit_is_rolled_back_and_reports_error()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "models": [{ "id": "m1" }] }] }
            """);
        var original = File.ReadAllText(_configPath);
        var vm = NewViewModel();

        vm.AiBaseUrl = "invalid";
        vm.AddModel("m2");

        vm.AiConfigStatus.ShouldContain("http/https");
        vm.AiModels.Select(model => model.Id).ShouldBe(["m1"]);
        File.ReadAllText(_configPath).ShouldBe(original);

        vm.AiBaseUrl = "invalid";
        vm.RemoveModel();

        vm.AiConfigStatus.ShouldContain("http/https");
        vm.AiDefaultModelId.ShouldBe("m1");
        File.ReadAllText(_configPath).ShouldBe(original);
    }

    [Fact]
    public void Builtin_provider_template_is_only_written_after_save()
    {
        var vm = NewViewModel();

        vm.NewProviderFromTemplate("zhipu-glm").ShouldBeTrue();

        vm.AiProviderId.ShouldBe("zhipu-glm");
        vm.AiLabel.ShouldBe("智谱 GLM");
        vm.AiBaseUrl.ShouldBe("https://open.bigmodel.cn/api/paas/v4");
        vm.AiThinkingPath.ShouldBe("reasoning_effort");
        vm.SelectedLevel.ShouldBe("off");
        var unsaved = NewService();
        unsaved.Load();
        unsaved.Config.Vendors.ShouldBeEmpty();

        vm.SaveProvider(notify: false).ShouldBeTrue();

        var service = NewService();
        service.Load();
        var provider = service.FindProvider("zhipu-glm")!;
        provider.Ladder!.Path.ShouldBe("reasoning_effort");
        provider.Ladder.Levels.Select(level => level.Id).ShouldBe(["off", "low", "high", "max"]);
    }

    [Fact]
    public async Task Fetch_models_saves_key_and_adds_selected_models()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "label": "厂商 A", "baseUrl": "https://a.test/v1", "models": [{ "id": "existing" }] }] }
            """);
        string? authorization = null;
        var handler = new StubHandler(request =>
        {
            authorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":[{"id":"m1"},{"id":"m2"},{"id":"existing"}]}"""),
            };
        });
        using var http = new HttpClient(handler);
        var vm = new SettingsViewModel(_settings, NewService(), modelClient: new AiModelListClient(http));
        vm.AiApiKey = "sk-fetch";

        var result = await vm.FetchModelsAsync();

        result.Success.ShouldBeTrue();
        authorization.ShouldBe("Bearer sk-fetch");
        vm.AvailableAiModels.Select(model => model.Id).ShouldBe(["existing", "m1", "m2"]);
        vm.AvailableAiModels.Single(model => model.Id == "existing").IsAdded.ShouldBeTrue();
        vm.AvailableAiModels.Single(model => model.Id == "m1").IsSelected = true;
        vm.AvailableAiModels.Single(model => model.Id == "m2").IsSelected = true;
        vm.AddSelectedModels();

        var service = NewService();
        service.Load();
        var provider = service.FindProvider("a")!;
        provider.Models.Select(model => model.Id).ShouldBe(["existing", "m1", "m2"]);
        File.ReadAllText(_configPath).ShouldNotContain("sk-fetch");
    }

    [Fact]
    public async Task Fetched_model_can_be_added_individually()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "models": [] }] }
            """);
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"m1"},{"id":"m2"}]}"""),
        });
        using var http = new HttpClient(handler);
        var vm = new SettingsViewModel(_settings, NewService(), modelClient: new AiModelListClient(http));
        vm.AiApiKey = "sk-fetch";
        await vm.FetchModelsAsync();
        vm.AvailableAiModels.Select(model => model.Id).ShouldBe(["m1", "m2"]);

        vm.AddFetchedModel("m1").ShouldBeTrue(vm.AiConfigStatus + " | " + vm.AiModelListStatus);
        vm.AvailableAiModels.Single(model => model.Id == "m1").IsAdded.ShouldBeTrue();
        vm.AvailableAiModels.Single(model => model.Id == "m2").IsAdded.ShouldBeFalse();
        var service = NewService();
        service.Load();
        service.FindProvider("a")!.Models.Select(model => model.Id).ShouldBe(["m1"]);
    }

    [Fact]
    public void Thinking_form_saves_path_default_and_json_levels_to_current_model()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "models": [{ "id": "m1" }] }] }
            """);
        var vm = NewViewModel();
        vm.AiThinkingPath = "reasoning_effort";
        vm.AiThinkingLevels.Clear();
        vm.AiThinkingLevels.Add(new AiThinkingLevelDraft("off", "关闭", "null"));
        vm.AiThinkingLevels.Add(new AiThinkingLevelDraft("high", "深度", "\"high\""));
        vm.AiThinkingDefaultLevel = "high";

        vm.SaveThinkingConfig().ShouldBeTrue();

        var service = NewService();
        service.Load();
        var ladder = service.FindProvider("a")!.Models.Single().Ladder!;
        ladder.Path.ShouldBe("reasoning_effort");
        ladder.Default.ShouldBe("off");
        ladder.Levels.Single(level => level.Id == "off").Value.ShouldBeNull();
        ladder.Levels.Single(level => level.Id == "high").Value!.GetValue<string>().ShouldBe("high");
    }

    [Fact]
    public void First_added_thinking_level_is_the_default_active_level()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "models": [{ "id": "m1" }] }] }
            """);
        var vm = NewViewModel();
        vm.BeginAddModel().ShouldBeTrue();
        vm.AiNewModelId = "m2";
        vm.AiThinkingPath = "effort";
        vm.AddThinkingLevel();
        vm.AddThinkingLevel();

        vm.AiThinkingDefaultLevel.ShouldBe(vm.AiThinkingLevels[0].Id);
        vm.SaveModelDraft().ShouldBeTrue();

        var service = NewService();
        service.Load();
        var model = service.FindProvider("a")!.Models.Single(item => item.Id == "m2");
        model.Ladder!.Default.ShouldBe(model.Ladder.Levels[0].Id);
        model.ActiveLevelId.ShouldBe(model.Ladder.Levels[0].Id);
    }

    [Fact]
    public void Thinking_form_rejects_duplicate_ids_and_invalid_json()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "models": [{ "id": "m1" }] }] }
            """);
        var original = File.ReadAllText(_configPath);
        var vm = NewViewModel();
        vm.AiThinkingPath = "effort";
        vm.AiThinkingLevels.Clear();
        vm.AiThinkingLevels.Add(new AiThinkingLevelDraft("same", "甲", "true"));
        vm.AiThinkingLevels.Add(new AiThinkingLevelDraft("same", "乙", "false"));

        vm.SaveThinkingConfig().ShouldBeFalse();
        vm.AiConfigStatus.ShouldContain("重复");
        File.ReadAllText(_configPath).ShouldBe(original);

        vm.AiThinkingLevels[1].Id = "other";
        vm.AiThinkingLevels[1].Value = "not-json";
        vm.SaveThinkingConfig().ShouldBeFalse();
        vm.AiConfigStatus.ShouldContain("合法 JSON");
        File.ReadAllText(_configPath).ShouldBe(original);
    }

    [Fact]
    public async Task Late_model_results_are_not_applied_after_switching_provider()
    {
        WriteConfig("""
            { "activeVendorId": "a", "vendors": [
              { "id": "a", "baseUrl": "https://a.test/v1", "apiKey": "sk-a", "models": [{ "id": "a1" }] },
              { "id": "b", "baseUrl": "https://b.test/v1", "models": [{ "id": "b1" }] }
            ] }
            """);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new AsyncStubHandler(_ =>
        {
            started.SetResult();
            return release.Task;
        });
        using var http = new HttpClient(handler);
        var vm = new SettingsViewModel(_settings, NewService(), modelClient: new AiModelListClient(http));

        var fetch = vm.FetchModelsAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.SelectProvider("b");
        release.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"a-only"}]}"""),
        });
        var result = await fetch;

        result.Success.ShouldBeTrue();
        vm.AiProviderId.ShouldBe("b");
        vm.AvailableAiModels.ShouldBeEmpty();
        vm.AiModelListStatus.ShouldBeEmpty();
        vm.AddSelectedModels();
        var service = NewService();
        service.Load();
        service.FindProvider("b")!.Models.Select(model => model.Id).ShouldBe(["b1"]);
    }

    [Theory]
    [InlineData("baseUrl")]
    [InlineData("authType")]
    [InlineData("apiKey")]
    public async Task Changing_transport_draft_discards_previous_model_results(string field)
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "apiKey": "sk-a" }] }
            """);
        var started = new Queue<TaskCompletionSource>();
        var releases = new Queue<TaskCompletionSource<HttpResponseMessage>>();
        var handler = new AsyncStubHandler(_ =>
        {
            var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            releases.Enqueue(release);
            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            signal.SetResult();
            started.Enqueue(signal);
            return release.Task;
        });
        using var http = new HttpClient(handler);
        var vm = new SettingsViewModel(_settings, NewService(), modelClient: new AiModelListClient(http));

        var first = vm.FetchModelsAsync();
        await started.Dequeue().Task.WaitAsync(TimeSpan.FromSeconds(5));
        switch (field)
        {
            case "baseUrl": vm.AiBaseUrl = "https://changed.test/v1"; break;
            case "authType": vm.AiAuthType = "none"; break;
            case "apiKey": vm.AiApiKey = "sk-new"; break;
        }

        var second = vm.FetchModelsAsync();
        await started.Dequeue().Task.WaitAsync(TimeSpan.FromSeconds(5));
        releases.Dequeue().SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"old-only"}]}"""),
        });
        await first;

        vm.IsFetchingAiModels.ShouldBeTrue();
        vm.AvailableAiModels.ShouldBeEmpty();
        vm.AiModelListStatus.ShouldBe("正在获取模型列表…");

        releases.Dequeue().SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"current-only"}]}"""),
        });
        (await second).Success.ShouldBeTrue();
        vm.IsFetchingAiModels.ShouldBeFalse();
        vm.AvailableAiModels.Single().Id.ShouldBe("current-only");
    }

    [Fact]
    public async Task Switching_provider_allows_a_new_fetch_and_ignores_old_completion()
    {
        WriteConfig("""
            { "activeVendorId": "a", "vendors": [
              { "id": "a", "baseUrl": "https://a.test/v1", "apiKey": "sk-a" },
              { "id": "b", "baseUrl": "https://b.test/v1", "apiKey": "sk-b" }
            ] }
            """);
        var started = new Queue<TaskCompletionSource>();
        var releases = new Queue<TaskCompletionSource<HttpResponseMessage>>();
        var handler = new AsyncStubHandler(_ =>
        {
            var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            releases.Enqueue(release);
            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            signal.SetResult();
            started.Enqueue(signal);
            return release.Task;
        });
        using var http = new HttpClient(handler);
        var vm = new SettingsViewModel(_settings, NewService(), modelClient: new AiModelListClient(http));

        var first = vm.FetchModelsAsync();
        await started.Dequeue().Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.SelectProvider("b");
        vm.IsFetchingAiModels.ShouldBeFalse();

        var second = vm.FetchModelsAsync();
        await started.Dequeue().Task.WaitAsync(TimeSpan.FromSeconds(5));
        releases.Dequeue().SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"a-only"}]}"""),
        });
        await first;

        vm.IsFetchingAiModels.ShouldBeTrue();
        vm.AvailableAiModels.ShouldBeEmpty();
        vm.AiModelListStatus.ShouldBe("正在获取模型列表…");

        releases.Dequeue().SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"b-only"}]}"""),
        });
        (await second).Success.ShouldBeTrue();
        vm.IsFetchingAiModels.ShouldBeFalse();
        vm.AvailableAiModels.Single().Id.ShouldBe("b-only");
    }

    [Fact]
    public void Failed_direct_save_rolls_back_configuration_but_keeps_entered_key()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "label": "原名称", "baseUrl": "https://a.test/v1", "models": [{ "id": "m1" }] }] }
            """);
        var original = File.ReadAllText(_configPath);
        Directory.CreateDirectory(_configPath + ".tmp");
        var vm = NewViewModel();
        vm.AiLabel = "未保存名称";
        vm.AiApiKey = "sk-retry";

        vm.SaveProvider(notify: false).ShouldBeFalse();

        vm.AiConfigStatus.ShouldContain("保存失败");
        vm.AiLabel.ShouldBe("原名称");
        vm.AiApiKey.ShouldBe("sk-retry");
        File.ReadAllText(_configPath).ShouldBe(original);
    }

    [Fact]
    public void Empty_configuration_starts_without_a_provider_form_draft()
    {
        var vm = NewViewModel();

        vm.AiProviders.ShouldBeEmpty();
        vm.AiProviderId.ShouldBeNull();
        vm.AiBaseUrl.ShouldBeEmpty();
    }

    [Fact]
    public void Editing_a_provider_does_not_activate_it_until_requested()
    {
        WriteConfig("""
            { "activeVendorId": "a", "vendors": [
              { "id": "a", "label": "厂商 A", "baseUrl": "https://a.test/v1" },
              { "id": "b", "label": "厂商 B", "baseUrl": "https://b.test/v1" }
            ] }
            """);
        var vm = NewViewModel();
        vm.SelectProvider("b");
        vm.AiLabel = "厂商 B（已编辑）";

        vm.SaveProvider(notify: false).ShouldBeTrue();
        var service = NewService();
        service.Load();
        service.Config.ActiveVendorId.ShouldBe("a");
        service.FindProvider("b")!.Label.ShouldBe("厂商 B（已编辑）");

        vm.UseProvider("b").ShouldBeTrue();
        service = NewService();
        service.Load();
        service.Config.ActiveVendorId.ShouldBe("b");
    }

    [Fact]
    public void Model_draft_saves_parameters_fallback_thinking_and_active_level()
    {
        WriteConfig("""
            { "activeVendorId": "a", "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "models": [{ "id": "m1" }] }] }
            """);
        var vm = NewViewModel();
        vm.BeginAddModel().ShouldBeTrue();
        vm.AiNewModelId = "m2";
        vm.AiModelDraftLabel = "模型二";
        vm.AiModelParamDrafts.Add(new AiParamDraft { Key = "temperature", Value = "0.2" });
        vm.AiModelFallbackJson = """{"top_p":0.9}""";
        vm.AiThinkingPath = "reasoning_effort";
        vm.AiThinkingLevels.Clear();
        vm.AiThinkingLevels.Add(new AiThinkingLevelDraft("off", "关闭", "null"));
        vm.AiThinkingLevels.Add(new AiThinkingLevelDraft("high", "深度", "\"high\""));
        vm.AiThinkingDefaultLevel = "high";

        vm.SaveModelDraft("high").ShouldBeTrue();

        var service = NewService();
        service.Load();
        var provider = service.FindProvider("a")!;
        provider.DefaultModelId.ShouldBe("m1");
        var model = provider.Models.Single(item => item.Id == "m2");
        model.Label.ShouldBe("模型二");
        model.StaticParams.Single().Value!.GetValue<double>().ShouldBe(0.2);
        model.Fallback["top_p"]!.GetValue<double>().ShouldBe(0.9);
        model.Ladder!.Default.ShouldBe("off");
        model.ActiveLevelId.ShouldBe("high");

        vm.BeginEditModel("m2").ShouldBeTrue();
        vm.AiModelDraftLabel = "模型二（已修改）";
        vm.SaveModelDraft().ShouldBeTrue();
        service = NewService();
        service.Load();
        service.FindProvider("a")!.Models.Single(item => item.Id == "m2").Label.ShouldBe("模型二（已修改）");
    }

    [Fact]
    public void Provider_advanced_configuration_saves_defaults_without_changing_active_provider()
    {
        WriteConfig("""
            { "activeVendorId": "a", "vendors": [
              { "id": "a", "baseUrl": "https://a.test/v1" },
              { "id": "b", "baseUrl": "https://b.test/v1" }
            ] }
            """);
        var vm = NewViewModel();
        vm.SelectProvider("b");
        vm.AiProviderParamDrafts.Add(new AiParamDraft { Key = "temperature", Value = "0.4" });
        vm.AiProviderThinkingPath = "effort";
        vm.AiProviderThinkingLevels.Add(new AiThinkingLevelDraft("high", "深度", "\"high\""));
        vm.AiProviderThinkingDefaultLevel = "high";

        vm.SaveProviderAdvancedConfig().ShouldBeTrue();

        var service = NewService();
        service.Load();
        service.Config.ActiveVendorId.ShouldBe("a");
        var provider = service.FindProvider("b")!;
        provider.StaticParams.Single().Value!.GetValue<double>().ShouldBe(0.4);
        provider.Ladder!.Levels.Single().Id.ShouldBe("high");
    }

    [Fact]
    public void Removing_provider_updates_active_selection_and_model_removal_is_targeted()
    {
        WriteConfig("""
            { "activeVendorId": "b", "vendors": [
              { "id": "a", "baseUrl": "https://a.test/v1", "models": [{ "id": "a1" }] },
              { "id": "b", "baseUrl": "https://b.test/v1", "models": [{ "id": "b1" }, { "id": "b2" }] }
            ] }
            """);
        var vm = NewViewModel();
        vm.RemoveModel("b2");
        var service = NewService();
        service.Load();
        service.FindProvider("b")!.Models.Select(model => model.Id).ShouldBe(["b1"]);

        vm.RemoveProvider("b").ShouldBeTrue();
        service = NewService();
        service.Load();
        service.Config.Vendors.Select(provider => provider.Id).ShouldBe(["a"]);
        service.Config.ActiveVendorId.ShouldBe("a");
        vm.AiProviderId.ShouldBe("a");
    }

    [Fact]
    public async Task Fetched_model_added_state_tracks_model_rename_and_removal()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "models": [] }] }
            """);
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"m1"}]}"""),
        });
        using var http = new HttpClient(handler);
        var vm = new SettingsViewModel(_settings, NewService(), modelClient: new AiModelListClient(http));
        vm.AiApiKey = "sk-fetch";
        await vm.FetchModelsAsync();
        vm.AddFetchedModel("m1").ShouldBeTrue();

        vm.BeginEditModel("m1").ShouldBeTrue();
        vm.AiNewModelId = "renamed";
        vm.SaveModelDraft().ShouldBeTrue();
        vm.AvailableAiModels.Single(model => model.Id == "m1").IsAdded.ShouldBeFalse();

        vm.AddFetchedModel("m1").ShouldBeTrue();
        vm.RemoveModel("m1");
        vm.AvailableAiModels.Single(model => model.Id == "m1").IsAdded.ShouldBeFalse();
        vm.AddFetchedModel("m1").ShouldBeTrue(vm.AiConfigStatus + " | " + vm.AiModelListStatus);
        vm.AvailableAiModels.Single(model => model.Id == "m1").IsAdded.ShouldBeTrue();
    }

    [Fact]
    public void Unsaved_provider_draft_is_not_reported_as_active()
    {
        var vm = NewViewModel();
        vm.NewProviderCommand.Execute(null);
        var id = vm.AiProviderId;

        id.ShouldNotBeNullOrWhiteSpace();
        vm.IsProviderActive(id).ShouldBeFalse();
        vm.AiBaseUrl = "https://custom.test/v1";
        vm.SaveProvider(notify: false).ShouldBeTrue();
        vm.IsProviderActive(id).ShouldBeTrue();
    }

    [Fact]
    public void Failed_model_draft_save_rolls_back_in_memory_and_on_disk()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "label": "原厂商", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "models": [{ "id": "m1", "label": "原模型" }] }] }
            """);
        var original = File.ReadAllText(_configPath);
        var vm = NewViewModel();
        vm.BeginEditModel("m1").ShouldBeTrue();
        vm.AiNewModelId = "changed";
        vm.AiModelDraftLabel = "未保存模型";
        vm.AiBaseUrl = "invalid";

        vm.SaveModelDraft().ShouldBeFalse();

        vm.AiConfigStatus.ShouldContain("http/https");
        vm.AiBaseUrl.ShouldBe("https://a.test/v1");
        vm.AiModels.Select(model => model.Id).ShouldBe(["m1"]);
        vm.AiModels.Single().Label.ShouldBe("原模型");
        File.ReadAllText(_configPath).ShouldBe(original);
    }

    [Fact]
    public void Failed_provider_advanced_save_rolls_back_in_memory_and_on_disk()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "models": [{ "id": "m1" }] }] }
            """);
        var original = File.ReadAllText(_configPath);
        var vm = NewViewModel();
        vm.AiProviderParamDrafts.Add(new AiParamDraft { Key = "temperature", Value = "0.4" });
        vm.AiProviderThinkingPath = "effort";
        vm.AiProviderThinkingLevels.Add(new AiThinkingLevelDraft("high", "深度", "\"high\""));
        vm.AiBaseUrl = "invalid";

        vm.SaveProviderAdvancedConfig().ShouldBeFalse();

        vm.AiConfigStatus.ShouldContain("http/https");
        vm.AiBaseUrl.ShouldBe("https://a.test/v1");
        vm.AiProviderParamDrafts.ShouldBeEmpty();
        vm.AiProviderThinkingPath.ShouldBeEmpty();
        File.ReadAllText(_configPath).ShouldBe(original);
    }

    [Fact]
    public void Removing_last_provider_leaves_an_empty_configuration_without_a_draft()
    {
        WriteConfig("""
            { "activeVendorId": "a", "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1" }] }
            """);
        var vm = NewViewModel();

        vm.RemoveProvider("a").ShouldBeTrue();
        vm.ReloadAiConfiguration();

        vm.AiProviders.ShouldBeEmpty();
        vm.AiProviderId.ShouldBeNull();
        vm.AiBaseUrl.ShouldBeEmpty();
        var service = NewService();
        service.Load();
        service.Config.Vendors.ShouldBeEmpty();
    }

    [Fact]
    public async Task Fetch_models_reports_early_key_failures_in_the_visible_status()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1" }] }
            """);
        var service = new AiConfigFileService(_configPath, _ => throw new IOException("credential unavailable"));
        var vm = new SettingsViewModel(_settings, service);
        vm.AiApiKey = "sk-fetch";

        var result = await vm.FetchModelsAsync();

        result.Success.ShouldBeFalse();
        result.Message.ShouldContain("credential unavailable");
        vm.AiModelListStatus.ShouldBe(result.Message);
    }

    [Fact]
    public void Provider_thinking_activation_obeys_model_ladder_ownership()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "activeLevelId": "provider-off",
              "ladder": { "path": "effort", "default": "provider-off", "levels": [
                { "id": "provider-off", "value": null },
                { "id": "provider-high", "value": "high" },
                { "id": "provider-low", "value": "low" }
              ] },
              "models": [
                { "id": "m1", "activeLevelId": "stale-model-level" },
                { "id": "m2", "activeLevelId": "model-high", "ladder": { "path": "model_effort", "default": "model-high", "levels": [
                  { "id": "model-high", "value": "model-high" }, { "id": "model-low", "value": "model-low" }
                ] } }
              ] }] }
            """);
        var vm = NewViewModel();
        vm.SelectedLevel.ShouldBe("provider-off");

        vm.SaveProviderAdvancedConfig("provider-high").ShouldBeTrue();
        vm.SelectedLevel.ShouldBe("provider-high");
        var saved = NewService();
        saved.Load();
        var provider = saved.FindProvider("a")!;
        provider.ActiveLevelId.ShouldBe("provider-high");
        provider.Models.Single(model => model.Id == "m1").ActiveLevelId.ShouldBe("stale-model-level");

        vm.SelectModel("m2").ShouldBeTrue();
        vm.SelectedLevel.ShouldBe("model-high");
        vm.SaveProviderAdvancedConfig("provider-low").ShouldBeTrue();
        vm.SelectedLevel.ShouldBe("model-high");
        saved = NewService();
        saved.Load();
        provider = saved.FindProvider("a")!;
        provider.ActiveLevelId.ShouldBe("provider-low");
        provider.Models.Single(model => model.Id == "m2").ActiveLevelId.ShouldBe("model-high");

        vm.SelectModel("m1").ShouldBeTrue();
        vm.SelectedLevel.ShouldBe("provider-low");
        vm.SaveProviderAdvancedConfig("provider-off").ShouldBeTrue();
        vm.SelectedLevel.ShouldBe("provider-off");

        vm.SelectModel("m2").ShouldBeTrue();
        vm.ClearThinkingConfig().ShouldBeTrue();
        vm.SelectedLevel.ShouldBe("provider-off");
        saved = NewService();
        saved.Load();
        var inheritedModel = saved.FindProvider("a")!.Models.Single(model => model.Id == "m2");
        inheritedModel.Ladder.ShouldBeNull();
        inheritedModel.ActiveLevelId.ShouldBeNull();
    }

    [Fact]
    public void New_thinking_level_reuses_a_free_id_for_model_and_provider()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "defaultModelId": "m1", "models": [{ "id": "m1" }] }] }
            """);
        var vm = NewViewModel();
        vm.AiThinkingLevels.Clear();
        vm.AiProviderThinkingLevels.Clear();

        for (var i = 0; i < 3; i++)
        {
            vm.AddThinkingLevel();
            vm.AddProviderThinkingLevel();
        }
        vm.RemoveThinkingLevel(vm.AiThinkingLevels[1]);
        vm.RemoveProviderThinkingLevel(vm.AiProviderThinkingLevels[1]);
        vm.AddThinkingLevel();
        vm.AddProviderThinkingLevel();

        vm.AiThinkingLevels.Select(level => level.Id).ShouldBe(["level-1", "level-3", "level-2"]);
        vm.AiProviderThinkingLevels.Select(level => level.Id).ShouldBe(["level-1", "level-3", "level-2"]);
        vm.AiThinkingLevels.Select(level => level.Label).ShouldBe(["level-1", "level-3", "level-2"]);
        vm.AiProviderThinkingLevels.Select(level => level.Label).ShouldBe(["level-1", "level-3", "level-2"]);
    }

    [Fact]
    public void Saved_key_is_represented_as_a_mask_and_can_be_tested()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "apiKey": "sk-saved", "models": [{ "id": "m1" }] }] }
            """);
        var vm = NewViewModel();

        vm.AiApiKey.ShouldBeEmpty();
        vm.HasSavedApiKey.ShouldBeTrue();
        vm.AiApiKeyPlaceholder.ShouldBe("********");
        vm.CanTestConnection.ShouldBeTrue();
        vm.SaveProvider(notify: false).ShouldBeTrue();
        var reloaded = NewService();
        reloaded.Load();
        reloaded.TryGetApiKey(reloaded.FindProvider("a")!, out _).ShouldBe("sk-saved");
    }

    [Fact]
    public async Task Connection_test_requires_a_key_and_uses_saved_credentials()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1", "models": [{ "id": "m1" }] }] }
            """);
        string? authorization = null;
        var handler = new StubHandler(request =>
        {
            authorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        var vm = new SettingsViewModel(_settings, NewService(), modelClient: new AiModelListClient(http));

        vm.CanTestConnection.ShouldBeFalse();
        (await vm.TestConnectionAsync()).Success.ShouldBeFalse();
        authorization.ShouldBeNull();

        vm.AiApiKey = "sk-test-connection";
        vm.CanTestConnection.ShouldBeTrue();
        var result = await vm.TestConnectionAsync();

        result.Success.ShouldBeTrue();
        authorization.ShouldBe("Bearer sk-test-connection");
        vm.AiConnectionTestStatus.ShouldContain("连接成功");
        vm.IsTestingConnection.ShouldBeFalse();
        vm.HasSavedApiKey.ShouldBeTrue();
        File.ReadAllText(_configPath).ShouldNotContain("sk-test-connection");
    }

    [Fact]
    public void Invalid_base_url_is_rejected_without_saving()
    {
        WriteConfig("""
            { "vendors": [{ "id": "a", "baseUrl": "https://a.test/v1" }] }
            """);
        var original = File.ReadAllText(_configPath);
        var vm = NewViewModel();
        vm.AiBaseUrl = "not-a-url";

        vm.SaveProvider(notify: false).ShouldBeFalse();

        vm.AiConfigStatus.ShouldContain("http/https");
        File.ReadAllText(_configPath).ShouldBe(original);
    }

    private SettingsViewModel NewViewModel() => new(_settings, NewService());

    private AiConfigFileService NewService() => new(_configPath, account =>
        SHA256.HashData(Encoding.UTF8.GetBytes(account)));

    private void WriteConfig(string json) => File.WriteAllText(_configPath, json);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class AsyncStubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }
}
