using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using easyTodo.App.Ai;
using easyTodo.App.Services;

namespace easyTodo.App.ViewModels;

public sealed record AiProviderOption(string Id, string Label);
public sealed record AiModelOption(string Id, string Label);

public sealed partial class AiFetchedModelOption : ObservableObject
{
    public string Id { get; }
    public string DisplayLabel => IsAdded ? $"{Id}（已添加）" : Id;

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isAdded;

    public AiFetchedModelOption(string id, bool isAdded)
    {
        Id = id;
        _isAdded = isAdded;
    }

    partial void OnIsAddedChanged(bool value) => OnPropertyChanged(nameof(DisplayLabel));
}

public sealed partial class AiThinkingLevelDraft : ObservableObject
{
    [ObservableProperty] private string _id = "";
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private string _value = "null";

    public AiThinkingLevelDraft() { }

    public AiThinkingLevelDraft(string id, string label, string value)
    {
        Id = id;
        Label = label;
        Value = value;
    }
}

public sealed partial class AiParamDraft : ObservableObject
{
    [ObservableProperty] private string _key = "";
    [ObservableProperty] private string _value = "null";
    [ObservableProperty] private bool _enabled = true;

    public AiParamDraft() { }

    public AiParamDraft(AiParamDef param)
    {
        Key = param.Key;
        Value = param.Value?.ToJsonString() ?? "null";
        Enabled = param.Enabled;
    }
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _settings;
    private readonly AiConfigFileService _aiConfig;
    private readonly WidgetVisibilityService? _widgetService;
    private readonly AiModelListClient _modelClient;
    private readonly AutoStartService? _autoStartService;
    private LadderConfig? _newProviderLadder;
    private int _modelFetchGeneration;
    private string? _modelFetchProviderId;
    private string? _editingModelId;
    private bool _activateProviderOnSave;

    public event Action<string>? Notify;

    public SettingsViewModel(
        SettingsStore settings,
        AiConfigFileService aiConfig,
        WidgetVisibilityService? widgetService = null,
        AiModelListClient? modelClient = null,
        AutoStartService? autoStartService = null)
    {
        _settings = settings;
        _aiConfig = aiConfig;
        _widgetService = widgetService;
        _modelClient = modelClient ?? new AiModelListClient();
        _autoStartService = autoStartService;
        _aiConfig.Load();

        _syncRole = settings.Settings.Role;
        _syncHostUrl = settings.Settings.SyncHostUrl;
        _syncToken = settings.Settings.SyncToken;
        _widgetEnabled = settings.Settings.WidgetEnabled;
        _widgetShowInOtherApps = settings.Settings.WidgetShowInOtherApps;
        _notificationsShowImmediately = settings.Settings.NotificationsShowImmediately;
        _autoCheckUpdates = settings.Settings.AutoCheckUpdates;
        _autoStartEnabled = settings.Settings.AutoStartEnabled;

        ReloadProviderOptions();
        var provider = _aiConfig.ActiveProvider();
        if (provider is null) ClearProviderDraft();
        else LoadProvider(provider);
        ReloadModelOptions();
        ReloadLevels();
        LoadThinkingDraft();
        LoadProviderThinkingDraft();
    }

    public ObservableCollection<string> SyncRoles { get; } = ["client", "host"];

    [ObservableProperty] private string _syncRole;
    [ObservableProperty] private string _syncHostUrl;
    [ObservableProperty] private string _syncToken;

    [RelayCommand]
    private void SaveSync() => SaveSync(notify: true);

    public void SaveSync(bool notify)
    {
        _settings.Settings.Role = SyncRole is "host" ? "host" : "client";
        _settings.Settings.SyncHostUrl = SyncHostUrl.Trim();
        _settings.Settings.SyncToken = SyncToken.Trim();
        _settings.Save();
        if (notify) Notify?.Invoke("同步设置已保存（重启应用后生效）");
    }

    public ObservableCollection<string> AuthTypes { get; } = ["bearer", "x-api-key", "none"];

    [ObservableProperty] private ObservableCollection<AiProviderOption> _aiProviders = [];
    [ObservableProperty] private ObservableCollection<AiModelOption> _aiModels = [];
    [ObservableProperty] private string? _aiProviderId;
    [ObservableProperty] private string _aiLabel = "";
    [ObservableProperty] private string _aiBaseUrl = "";
    [ObservableProperty] private string _aiAuthType = "bearer";
    [ObservableProperty] private string _aiApiKey = "";
    [ObservableProperty] private bool _isTestingConnection;
    [ObservableProperty] private string _aiConnectionTestStatus = "";
    [ObservableProperty] private bool _hasSavedApiKey;
    [ObservableProperty] private string _aiDefaultModelId = "";
    [ObservableProperty] private string _aiNewModelId = "";
    [ObservableProperty] private string _aiParamsPreview = "";
    [ObservableProperty] private string _aiConfigStatus = "";
    [ObservableProperty] private ObservableCollection<LadderLevel> _ladderLevels = [];
    [ObservableProperty] private string? _selectedLevel;
    [ObservableProperty] private ObservableCollection<AiFetchedModelOption> _availableAiModels = [];
    [ObservableProperty] private bool _isFetchingAiModels;
    [ObservableProperty] private string _aiModelListStatus = "";
    [ObservableProperty] private string _aiThinkingPath = "";
    [ObservableProperty] private string? _aiThinkingDefaultLevel;
    [ObservableProperty] private ObservableCollection<AiThinkingLevelDraft> _aiThinkingLevels = [];
    [ObservableProperty] private ObservableCollection<AiParamDraft> _aiProviderParamDrafts = [];
    [ObservableProperty] private string _aiProviderThinkingPath = "";
    [ObservableProperty] private string? _aiProviderThinkingDefaultLevel;
    [ObservableProperty] private ObservableCollection<AiThinkingLevelDraft> _aiProviderThinkingLevels = [];
    [ObservableProperty] private string _aiModelDraftLabel = "";
    [ObservableProperty] private ObservableCollection<AiParamDraft> _aiModelParamDrafts = [];

    public bool IsEditingModel => _editingModelId is not null;
    public string ModelDetailTitle => IsEditingModel ? "修改模型" : "添加模型";
    public string? ModelActiveLevelId { get; private set; }

    public string AiConfigPath => _aiConfig.FilePath;

    public string AiSelectionSummary
    {
        get
        {
            var provider = CurrentProvider;
            var model = CurrentModel;
            var level = LadderLevels.FirstOrDefault(item => item.Id == SelectedLevel);
            var modelText = model is null ? "未选择模型" : model.Label;
            var levelText = level is null ? "无思考阶梯" : $"思考：{level.Label}";
            return $"{provider?.Label ?? AiLabel} · {modelText} · {levelText}";
        }
    }

    public string AiApiKeyPlaceholder => HasSavedApiKey ? "********" : "";

    public bool CanTestConnection =>
        !IsTestingConnection && (AiApiKey.Trim().Length > 0 || HasSavedApiKey && AiAuthType != "none");

    partial void OnAiProviderIdChanged(string? value)
    {
        InvalidateModelFetch();
        RefreshApiKeyState();
    }

    partial void OnAiBaseUrlChanged(string value) => InvalidateModelFetch();

    partial void OnAiApiKeyChanged(string value)
    {
        InvalidateModelFetch();
        OnPropertyChanged(nameof(CanTestConnection));
        AiConnectionTestStatus = "";
    }

    partial void OnAiAuthTypeChanged(string value)
    {
        InvalidateModelFetch();
        OnPropertyChanged(nameof(CanTestConnection));
        RefreshApiKeyState();
    }

    partial void OnIsTestingConnectionChanged(bool value) => OnPropertyChanged(nameof(CanTestConnection));

    [RelayCommand]
    private void NewProvider()
    {
        AiProviderId = "provider-" + Guid.NewGuid().ToString("N")[..6];
        AiLabel = "新厂商";
        AiBaseUrl = "";
        AiAuthType = "bearer";
        AiApiKey = "";
        AiDefaultModelId = "";
        AiNewModelId = "";
        SelectedLevel = null;
        AiParamsPreview = "";
        _newProviderLadder = null;
        _editingModelId = null;
        _activateProviderOnSave = true;
        InvalidateModelFetch();
        AiConfigStatus = "填写连接信息并添加模型后保存";
        ReloadProviderOptions();
        ReloadModelOptions();
        ReloadLevels();
        LoadThinkingDraft();
        LoadProviderThinkingDraft();
        OnPropertyChanged(nameof(AiSelectionSummary));
    }

    public void ClearProviderDraft()
    {
        AiProviderId = null;
        AiLabel = "";
        AiBaseUrl = "";
        AiAuthType = "bearer";
        AiApiKey = "";
        AiDefaultModelId = "";
        AiNewModelId = "";
        SelectedLevel = null;
        AiParamsPreview = "";
        _newProviderLadder = null;
        _editingModelId = null;
        _activateProviderOnSave = false;
        InvalidateModelFetch();
        AiConfigStatus = "";
        ReloadProviderOptions();
        ReloadModelOptions();
        ReloadLevels();
        LoadThinkingDraft();
        LoadProviderThinkingDraft();
        OnPropertyChanged(nameof(AiSelectionSummary));
        OnPropertyChanged(nameof(IsEditingModel));
        OnPropertyChanged(nameof(ModelDetailTitle));
    }

    public bool NewProviderFromTemplate(string? templateId)
    {
        var template = AiProviderTemplates.Find(templateId);
        if (template is null) return false;
        var existing = _aiConfig.Config.Vendors.FirstOrDefault(provider => provider.Id == template.Id);
        if (existing is not null)
        {
            SelectProvider(existing.Id);
            AiConfigStatus = $"内置厂商「{template.Label}」已存在，已切换";
            return true;
        }

        var draft = template.CreateProvider();
        AiProviderId = draft.Id;
        AiLabel = draft.Label;
        AiBaseUrl = draft.BaseUrl;
        AiAuthType = draft.Auth.Type;
        AiApiKey = "";
        AiDefaultModelId = "";
        AiNewModelId = "";
        SelectedLevel = draft.Ladder?.Default;
        AiParamsPreview = "";
        _newProviderLadder = draft.Ladder;
        _editingModelId = null;
        _activateProviderOnSave = true;
        InvalidateModelFetch();
        AiConfigStatus = $"已载入「{template.Label}」模板；填写 API Key 并保存后生效";
        ReloadProviderOptions();
        ReloadModelOptions();
        ReloadLevels();
        LoadThinkingDraft();
        LoadProviderThinkingDraft();
        OnPropertyChanged(nameof(AiSelectionSummary));
        OnPropertyChanged(nameof(IsEditingModel));
        OnPropertyChanged(nameof(ModelDetailTitle));
        return true;
    }

    public void SelectProvider(string? id)
    {
        var provider = _aiConfig.Config.Vendors.FirstOrDefault(item => item.Id == id);
        if (provider is null) return;
        LoadProvider(provider);
        ReloadProviderOptions();
        ReloadModelOptions();
        ReloadLevels();
        LoadThinkingDraft();
        LoadProviderThinkingDraft();
    }

    public ProviderConfig? GetAiProvider(string? id) =>
        _aiConfig.Config.Vendors.FirstOrDefault(provider => provider.Id == id);

    public bool IsProviderActive(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || GetAiProvider(id) is null) return false;
        return (_aiConfig.Config.ActiveVendorId ?? _aiConfig.Config.Vendors.FirstOrDefault()?.Id) == id;
    }

    public bool UseProvider(string? id)
    {
        var provider = GetAiProvider(id);
        if (provider is null)
            return AiProviderId == id && SaveProvider(notify: false);
        SelectProvider(id);
        _activateProviderOnSave = true;
        return SaveProvider(notify: false);
    }

    public bool RemoveProvider(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var provider = GetAiProvider(id);
        if (provider is null)
        {
            if (AiProviderId != id) return false;
            ClearProviderDraft();
            AiConfigStatus = "已移除未保存的厂商";
            return true;
        }

        _aiConfig.Config.Vendors.Remove(provider);
        if (_aiConfig.Config.ActiveVendorId == id)
            _aiConfig.Config.ActiveVendorId = _aiConfig.Config.Vendors.FirstOrDefault()?.Id;
        try
        {
            _aiConfig.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AiConfigStatus = $"AI 配置保存失败：{ex.Message}";
            RestoreAfterFailedSave();
            return false;
        }

        ReloadAiConfiguration();
        AiConfigStatus = $"已移除厂商「{provider.Label}」";
        return true;
    }

    [RelayCommand]
    private void SaveProvider() => SaveProvider(notify: true);

    public bool SaveProvider(bool notify)
    {
        var config = _aiConfig.Config;
        var id = AiProviderId?.Trim();
        if (string.IsNullOrWhiteSpace(id))
        {
            AiConfigStatus = "厂商 ID 不能为空";
            return false;
        }
        if (!Uri.TryCreate(AiBaseUrl.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            AiConfigStatus = "Base URL 必须是完整的 http/https 地址";
            if (notify) Notify?.Invoke(AiConfigStatus);
            return false;
        }

        var provider = config.Vendors.FirstOrDefault(item => item.Id == id);
        var isNewProvider = provider is null;
        if (provider is null)
        {
            provider = new ProviderConfig { Id = id, Ladder = CloneLadder(_newProviderLadder) };
            config.Vendors.Add(provider);
        }

        provider.Label = string.IsNullOrWhiteSpace(AiLabel) ? id : AiLabel.Trim();
        provider.BaseUrl = uri.ToString().TrimEnd('/');
        provider.AuthType = AiAuthType;
        provider.DefaultModelId = string.IsNullOrWhiteSpace(AiDefaultModelId) ? null : AiDefaultModelId.Trim();
        if (provider.DefaultModelId is not null && provider.Models.All(model => model.Id != provider.DefaultModelId))
            provider.Models.Add(new AiModelConfig { Id = provider.DefaultModelId, Label = provider.DefaultModelId });

        var model = _aiConfig.DefaultModel(provider);
        if (model?.Ladder is not null) model.ActiveLevelId = SelectedLevel;
        else provider.ActiveLevelId = SelectedLevel;

        if (AiApiKey.Trim().Length > 0 || provider.Auth.Type == "none")
        {
            if (!_aiConfig.TrySetApiKey(provider, AiApiKey, out var keyError))
            {
                AiConfigStatus = keyError ?? "密钥加密失败";
                RestoreAfterFailedSave();
                if (notify) Notify?.Invoke(AiConfigStatus);
                return false;
            }
        }

        if (isNewProvider || _activateProviderOnSave || string.IsNullOrWhiteSpace(config.ActiveVendorId))
            config.ActiveVendorId = provider.Id;
        try
        {
            _aiConfig.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AiConfigStatus = $"AI 配置保存失败：{ex.Message}";
            RestoreAfterFailedSave();
            if (notify) Notify?.Invoke(AiConfigStatus);
            return false;
        }

        AiApiKey = "";
        RefreshApiKeyState();
        _newProviderLadder = null;
        _activateProviderOnSave = false;
        ReloadProviderOptions();
        ReloadModelOptions();
        SyncFetchedModelAddedState();
        ReloadLevels();
        AiConfigStatus = "已保存；API Key 仅以密文写入配置文件";
        if (notify) Notify?.Invoke($"AI 厂商「{provider.Label}」已保存");
        return true;
    }

    public bool SelectModel(string? modelId)
    {
        AiDefaultModelId = modelId ?? "";
        SelectedLevel = EffectiveLevelId(CurrentModel, CurrentProvider);
        ReloadLevels();
        LoadThinkingDraft();
        var saved = SaveProvider(notify: false);
        if (!saved) RestoreAfterFailedSave();
        return saved;
    }

    public void AddModel(string modelId)
    {
        modelId = modelId.Trim();
        var provider = CurrentProvider;
        if (provider is null || string.IsNullOrWhiteSpace(modelId))
        {
            AiConfigStatus = "请先保存厂商，再填写模型 ID";
            return;
        }
        if (modelId.Any(char.IsControl))
        {
            AiConfigStatus = "模型 ID 不能包含控制字符";
            return;
        }
        if (provider.Models.Any(model => model.Id == modelId))
        {
            AiConfigStatus = $"模型「{modelId}」已存在";
            return;
        }

        provider.Models.Add(new AiModelConfig { Id = modelId, Label = modelId });
        AiDefaultModelId = modelId;
        AiNewModelId = "";
        SelectedLevel = provider.ActiveLevelId;
        if (!SaveProvider(notify: false))
        {
            RestoreAfterFailedSave();
            return;
        }
        LoadThinkingDraft();
        AiConfigStatus = $"已添加模型「{modelId}」";
    }

    public void RemoveModel(string? modelId = null)
    {
        var provider = CurrentProvider;
        var model = provider?.Models.FirstOrDefault(item => item.Id == (modelId ?? AiDefaultModelId));
        if (provider is null || model is null) return;
        provider.Models.Remove(model);
        if (provider.DefaultModelId == model.Id)
            provider.DefaultModelId = provider.Models.FirstOrDefault()?.Id;
        AiDefaultModelId = provider.DefaultModelId ?? "";
        SelectedLevel = EffectiveLevelId(CurrentModel, provider);
        if (!SaveProvider(notify: false))
        {
            RestoreAfterFailedSave();
            return;
        }
        if (_editingModelId == model.Id) _editingModelId = null;
        LoadThinkingDraft();
        AiConfigStatus = $"已移除模型「{model.Id}」";
        OnPropertyChanged(nameof(IsEditingModel));
        OnPropertyChanged(nameof(ModelDetailTitle));
    }

    public bool IsModelActive(string providerId, string modelId)
    {
        var provider = GetAiProvider(providerId);
        if (provider is null) return false;
        var effectiveId = provider.DefaultModelId ?? provider.Models.FirstOrDefault()?.Id;
        return effectiveId == modelId;
    }

    public bool BeginAddModel(string? modelId = null)
    {
        var provider = CurrentProvider;
        if (provider is null)
        {
            AiConfigStatus = "请先添加模型厂商";
            return false;
        }

        _editingModelId = null;
        AiNewModelId = modelId?.Trim() ?? "";
        AiModelDraftLabel = AiNewModelId;
        AiModelParamDrafts = [];
        LoadThinkingDraftFromLadder(provider.Ladder);
        SelectedLevel = provider.ActiveLevelId ?? provider.Ladder?.Levels.FirstOrDefault()?.Id;
        ModelActiveLevelId = SelectedLevel;
        AiConfigStatus = "";
        OnPropertyChanged(nameof(IsEditingModel));
        OnPropertyChanged(nameof(ModelDetailTitle));
        OnPropertyChanged(nameof(ModelActiveLevelId));
        return true;
    }

    public bool BeginEditModel(string? modelId)
    {
        var provider = CurrentProvider;
        var model = provider?.Models.FirstOrDefault(item => item.Id == modelId);
        if (provider is null || model is null)
        {
            AiConfigStatus = "模型不存在，请刷新后重试";
            return false;
        }

        _editingModelId = model.Id;
        AiNewModelId = model.Id;
        AiModelDraftLabel = model.Label;
        AiModelParamDrafts = new ObservableCollection<AiParamDraft>(model.StaticParams.Select(param => new AiParamDraft(param)));
        LoadThinkingDraftFromLadder(model.Ladder);
        SelectedLevel = model.ActiveLevelId;
        ModelActiveLevelId = model.ActiveLevelId ?? model.Ladder?.Levels.FirstOrDefault()?.Id;
        AiConfigStatus = "";
        OnPropertyChanged(nameof(IsEditingModel));
        OnPropertyChanged(nameof(ModelDetailTitle));
        OnPropertyChanged(nameof(ModelActiveLevelId));
        return true;
    }

    public void AddModelParam() => AiModelParamDrafts.Add(new AiParamDraft());
    public void RemoveModelParam(AiParamDraft param) => AiModelParamDrafts.Remove(param);
    public void AddProviderParam() => AiProviderParamDrafts.Add(new AiParamDraft());
    public void RemoveProviderParam(AiParamDraft param) => AiProviderParamDrafts.Remove(param);
    public void AddProviderThinkingLevel() => AddThinkingLevel(AiProviderThinkingLevels, value => AiProviderThinkingDefaultLevel = value);
    public void RemoveProviderThinkingLevel(AiThinkingLevelDraft level)
    {
        RemoveThinkingLevel(AiProviderThinkingLevels, level, value => AiProviderThinkingDefaultLevel = value);
        if (SelectedLevel == level.Id)
        {
            SelectedLevel = AiProviderThinkingLevels.FirstOrDefault()?.Id;
            OnPropertyChanged(nameof(SelectedLevel));
        }
    }

    public bool SaveModelDraft(string? activateLevelId = null, bool keepEditing = false)
    {
        var provider = CurrentProvider;
        if (provider is null)
        {
            AiConfigStatus = "请先添加模型厂商";
            return false;
        }

        var id = AiNewModelId.Trim();
        if (string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl))
        {
            AiConfigStatus = "模型 ID 不能为空或包含控制字符";
            return false;
        }
        if (provider.Models.Any(model => model.Id == id && model.Id != _editingModelId))
        {
            AiConfigStatus = $"模型「{id}」已存在";
            return false;
        }
        if (!TryParseParams(AiModelParamDrafts, out var staticParams, out var error))
        {
            AiConfigStatus = error;
            return false;
        }
        if (!TryBuildLadder(AiThinkingPath, AiThinkingLevels, out var ladder, out error))
        {
            AiConfigStatus = error;
            return false;
        }
        if (activateLevelId is not null && ladder?.Levels.Any(level => level.Id == activateLevelId) != true)
        {
            AiConfigStatus = "要生效的思考档位不存在";
            return false;
        }

        var oldId = _editingModelId;
        var model = provider.Models.FirstOrDefault(item => item.Id == oldId);
        if (model is null)
        {
            model = new AiModelConfig { Id = id, Label = AiModelDraftLabel.Trim() };
            provider.Models.Add(model);
        }
        else if (oldId != id)
        {
            model.Id = id;
            if (provider.DefaultModelId == oldId) provider.DefaultModelId = id;
        }
        model.Label = string.IsNullOrWhiteSpace(AiModelDraftLabel) ? id : AiModelDraftLabel.Trim();
        model.StaticParams = staticParams;
        model.Ladder = ladder;
        if (ladder is null) model.ActiveLevelId = null;
        else model.ActiveLevelId = activateLevelId ?? model.ActiveLevelId ?? ladder.Default;
        if (string.IsNullOrWhiteSpace(provider.DefaultModelId)) provider.DefaultModelId = id;
        AiDefaultModelId = provider.DefaultModelId;
        var defaultModel = _aiConfig.DefaultModel(provider);
        SelectedLevel = EffectiveLevelId(defaultModel, provider);

        if (!SaveProvider(notify: false))
        {
            RestoreAfterFailedSave();
            return false;
        }
        if (!keepEditing) _editingModelId = null;
        ModelActiveLevelId = model.ActiveLevelId ?? model.Ladder?.Levels.FirstOrDefault()?.Id;
        LoadThinkingDraftFromLadder(model.Ladder);
        ReloadLevels();
        AiConfigStatus = oldId is null ? $"已添加模型「{id}」" : $"已保存模型「{id}」";
        OnPropertyChanged(nameof(IsEditingModel));
        OnPropertyChanged(nameof(ModelDetailTitle));
        OnPropertyChanged(nameof(ModelActiveLevelId));
        return true;
    }

    public bool AddFetchedModel(string modelId)
    {
        var provider = CurrentProvider;
        var option = AvailableAiModels.FirstOrDefault(model => model.Id == modelId);
        if (provider is null || option is null || option.IsAdded) return false;
        if (_modelFetchProviderId != provider.Id)
        {
            AiModelListStatus = "模型列表不属于当前厂商，请重新获取";
            return false;
        }
        if (provider.Models.Any(model => model.Id == modelId))
        {
            option.IsAdded = true;
            return false;
        }

        provider.Models.Add(new AiModelConfig { Id = modelId, Label = modelId });
        if (string.IsNullOrWhiteSpace(provider.DefaultModelId))
        {
            provider.DefaultModelId = modelId;
            AiDefaultModelId = modelId;
        }
        var defaultModel = _aiConfig.DefaultModel(provider);
        SelectedLevel = EffectiveLevelId(defaultModel, provider);
        if (!SaveProvider(notify: false))
        {
            RestoreAfterFailedSave();
            return false;
        }
        option.IsAdded = true;
        AiModelListStatus = $"已添加模型「{modelId}」";
        return true;
    }

    public bool SaveProviderAdvancedConfig(string? activateLevelId = null)
    {
        var provider = CurrentProvider;
        if (provider is null)
        {
            AiConfigStatus = "请先添加模型厂商";
            return false;
        }
        if (!TryParseParams(AiProviderParamDrafts, out var staticParams, out var error))
        {
            AiConfigStatus = error;
            return false;
        }
        if (!TryBuildLadder(AiProviderThinkingPath, AiProviderThinkingLevels, out var ladder, out error))
        {
            AiConfigStatus = error;
            return false;
        }
        if (activateLevelId is not null && ladder?.Levels.Any(level => level.Id == activateLevelId) != true)
        {
            AiConfigStatus = "要生效的思考档位不存在";
            return false;
        }

        provider.StaticParams = staticParams;
        provider.Ladder = ladder;
        if (activateLevelId is not null) provider.ActiveLevelId = activateLevelId;
        var defaultModel = _aiConfig.DefaultModel(provider);
        SelectedLevel = EffectiveLevelId(defaultModel, provider);
        if (!SaveProvider(notify: false))
        {
            RestoreAfterFailedSave();
            return false;
        }
        LoadProviderThinkingDraft();
        ReloadLevels();
        AiConfigStatus = "厂商高级配置已保存";
        return true;
    }

    private void InvalidateModelFetch()
    {
        _modelFetchGeneration++;
        _modelFetchProviderId = null;
        IsFetchingAiModels = false;
        IsTestingConnection = false;
        AvailableAiModels.Clear();
        AiModelListStatus = "";
        AiConnectionTestStatus = "";
    }

    public async Task<AiModelListResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (!CanTestConnection)
            return new AiModelListResult(false, [], "请先输入 API Key");

        if (!SaveProvider(notify: false))
            return new AiModelListResult(false, [], AiConfigStatus);

        var provider = CurrentProvider;
        if (provider is null)
            return new AiModelListResult(false, [], "请先保存厂商");

        var apiKey = _aiConfig.TryGetApiKey(provider, out var keyError);
        if (apiKey is null)
            return new AiModelListResult(false, [], keyError ?? "API Key 不可用");

        var generation = _modelFetchGeneration;
        var providerId = provider.Id;
        IsTestingConnection = true;
        AiConnectionTestStatus = "正在测试连接…";
        try
        {
            var result = await _modelClient.TestConnectionAsync(provider, apiKey, cancellationToken);
            if (generation == _modelFetchGeneration && providerId == AiProviderId)
                AiConnectionTestStatus = result.Message;
            return result;
        }
        catch (Exception ex)
        {
            if (generation == _modelFetchGeneration && providerId == AiProviderId)
                AiConnectionTestStatus = $"连接失败：{ex.Message}";
            return new AiModelListResult(false, [], AiConnectionTestStatus);
        }
        finally
        {
            if (generation == _modelFetchGeneration && providerId == AiProviderId)
                IsTestingConnection = false;
        }
    }

    public async Task<AiModelListResult> FetchModelsAsync(CancellationToken cancellationToken = default)
    {
        AiModelListResult Fail(string message)
        {
            AiModelListStatus = message;
            return new AiModelListResult(false, [], message);
        }

        if (IsFetchingAiModels)
            return Fail("正在获取模型列表");

        if (!SaveProvider(notify: false))
            return Fail(AiConfigStatus);

        var provider = CurrentProvider;
        if (provider is null)
            return Fail("请先保存厂商");

        var apiKey = _aiConfig.TryGetApiKey(provider, out var keyError);
        if (apiKey is null)
            return Fail(keyError ?? "请先填写 API Key");

        var generation = _modelFetchGeneration;
        var providerId = provider.Id;
        _modelFetchProviderId = providerId;
        AvailableAiModels.Clear();
        IsFetchingAiModels = true;
        AiModelListStatus = "正在获取模型列表…";
        try
        {
            var result = await _modelClient.FetchAsync(provider, apiKey, cancellationToken);
            if (generation != _modelFetchGeneration || AiProviderId != providerId)
                return result;

            AiModelListStatus = result.Message;
            if (result.Success)
            {
                foreach (var id in result.Models)
                    AvailableAiModels.Add(new AiFetchedModelOption(id, provider.Models.Any(model => model.Id == id)));
            }
            else
            {
                _modelFetchProviderId = null;
            }
            return result;
        }
        catch (Exception ex)
        {
            if (generation != _modelFetchGeneration || AiProviderId != providerId)
                return new AiModelListResult(false, [], $"模型列表获取失败：{ex.Message}");
            return Fail($"模型列表获取失败：{ex.Message}");
        }
        finally
        {
            if (generation == _modelFetchGeneration && providerId == AiProviderId)
                IsFetchingAiModels = false;
        }
    }

    public void AddSelectedModels()
    {
        var provider = CurrentProvider;
        if (provider is null)
        {
            AiModelListStatus = "请先保存厂商";
            return;
        }
        if (_modelFetchProviderId != provider.Id)
        {
            AiModelListStatus = "模型列表不属于当前厂商，请重新获取";
            return;
        }

        var selected = AvailableAiModels.Where(model => model.IsSelected && !model.IsAdded).Select(model => model.Id).ToArray();
        if (selected.Length == 0)
        {
            AiModelListStatus = "请勾选尚未添加的模型";
            return;
        }

        foreach (var id in selected)
            provider.Models.Add(new AiModelConfig { Id = id, Label = id });
        if (string.IsNullOrWhiteSpace(AiDefaultModelId)) AiDefaultModelId = selected[0];
        if (!SaveProvider(notify: false))
        {
            RestoreAfterFailedSave();
            AiModelListStatus = AiConfigStatus;
            return;
        }

        foreach (var model in AvailableAiModels)
            if (selected.Contains(model.Id, StringComparer.Ordinal)) model.IsAdded = true;
        AiModelListStatus = $"已添加 {selected.Length} 个模型";
    }

    public void AddThinkingLevel() => AddThinkingLevel(AiThinkingLevels, value => AiThinkingDefaultLevel = value);

    private static void AddThinkingLevel(
        ObservableCollection<AiThinkingLevelDraft> levels,
        Action<string?> setDefault)
    {
        var index = 1;
        while (levels.Any(level => level.Id.Trim() == $"level-{index}"))
            index++;
        var id = $"level-{index}";
        levels.Add(new AiThinkingLevelDraft(id, id, "null"));
        setDefault(levels[0].Id);
    }

    public void RemoveThinkingLevel(AiThinkingLevelDraft level)
    {
        RemoveThinkingLevel(AiThinkingLevels, level, value => AiThinkingDefaultLevel = value);
        if (ModelActiveLevelId == level.Id)
        {
            ModelActiveLevelId = AiThinkingLevels.FirstOrDefault()?.Id;
            OnPropertyChanged(nameof(ModelActiveLevelId));
        }
    }

    private static void RemoveThinkingLevel(
        ObservableCollection<AiThinkingLevelDraft> levels,
        AiThinkingLevelDraft level,
        Action<string?> setDefault)
    {
        levels.Remove(level);
        setDefault(levels.FirstOrDefault()?.Id);
    }

    public bool SaveThinkingConfig()
    {
        var provider = CurrentProvider;
        var model = CurrentModel;
        if (provider is null || model is null)
        {
            AiConfigStatus = "请先保存厂商并添加模型";
            return false;
        }

        var path = AiThinkingPath.Trim();
        var segments = path.Split('.');
        if (string.IsNullOrWhiteSpace(path) || segments.Any(string.IsNullOrWhiteSpace))
        {
            AiConfigStatus = "思考参数路径不能为空，且不能包含空点号段";
            return false;
        }
        if (RequestBodyComposer.ProtectedKeys.Contains(segments[0]))
        {
            AiConfigStatus = "思考参数路径不能覆盖传输层字段";
            return false;
        }
        if (AiThinkingLevels.Count == 0)
        {
            AiConfigStatus = "请至少添加一个思考档位";
            return false;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var levels = new List<LadderLevel>();
        foreach (var draft in AiThinkingLevels)
        {
            var id = draft.Id.Trim();
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
            {
                AiConfigStatus = "思考档位 ID 不能为空或重复";
                return false;
            }
            JsonNode? value;
            try
            {
                value = JsonNode.Parse(draft.Value.Trim());
            }
            catch (JsonException)
            {
                AiConfigStatus = $"档位「{id}」的值不是合法 JSON";
                return false;
            }
            levels.Add(new LadderLevel(id, id, value));
        }

        var defaultId = levels[0].Id;
        model.Ladder = new LadderConfig { Path = path, Default = defaultId, Levels = levels };
        model.ActiveLevelId = defaultId;
        SelectedLevel = defaultId;
        if (!SaveProvider(notify: false))
        {
            RestoreAfterFailedSave();
            return false;
        }

        LoadThinkingDraft();
        AiConfigStatus = "思考阶梯已保存到当前模型";
        return true;
    }

    public bool ClearThinkingConfig()
    {
        var model = CurrentModel;
        if (model is null)
        {
            AiConfigStatus = "请先添加模型";
            return false;
        }

        model.Ladder = null;
        model.ActiveLevelId = null;
        SelectedLevel = CurrentProvider?.ActiveLevelId;
        if (!SaveProvider(notify: false))
        {
            RestoreAfterFailedSave();
            return false;
        }

        LoadThinkingDraft();
        ReloadLevels();
        AiConfigStatus = "已清除当前模型的思考阶梯";
        return true;
    }

    private void RestoreAfterFailedSave()
    {
        var error = AiConfigStatus;
        var apiKey = AiApiKey;
        ReloadAiConfiguration();
        AiApiKey = apiKey;
        AiConfigStatus = error;
    }

    public void ReloadAiConfiguration()
    {
        var previousId = AiProviderId;
        _aiConfig.Load();
        AiProviderId = null;
        ReloadProviderOptions();
        var provider = _aiConfig.Config.Vendors.FirstOrDefault(item => item.Id == previousId) ?? _aiConfig.ActiveProvider();
        if (provider is null) ClearProviderDraft();
        else LoadProvider(provider);
        ReloadModelOptions();
        ReloadLevels();
        LoadThinkingDraft();
        LoadProviderThinkingDraft();
        AiConfigStatus = _aiConfig.Warnings.Count > 0
            ? string.Join(Environment.NewLine, _aiConfig.Warnings)
            : "已重新加载 providers.json";
    }

    [RelayCommand]
    private void PreviewParams()
    {
        var provider = CurrentProvider;
        var model = CurrentModel;
        if (provider is null || model is null)
        {
            AiParamsPreview = "（请先选择厂商与模型）";
            return;
        }

        var draft = new ProviderConfig
        {
            Id = provider.Id,
            Label = AiLabel,
            BaseUrl = AiBaseUrl,
            Auth = new ProviderAuthConfig { Type = AiAuthType },
            StaticParams = provider.StaticParams,
            Ladder = provider.Ladder,
            ActiveLevelId = provider.ActiveLevelId,
            Models = provider.Models,
        };
        var transport = AiTaskGenerator.BuildTransportBody(model, "系统提示词", "当前时间：预览\n用户输入：请求参数预览");
        var (body, warnings) = RequestBodyComposer.ComposeRequest(draft, model, transport, SelectedLevel);
        AiParamsPreview = body.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        if (warnings.Count > 0)
            AiParamsPreview += Environment.NewLine + Environment.NewLine + "警告：" + Environment.NewLine + string.Join(Environment.NewLine, warnings);
    }

    [RelayCommand]
    private void RotateMasterKey()
    {
        var confirm = System.Windows.MessageBox.Show(
            "轮换解密密钥后，已保存的所有厂商 API Key 密文将无法解密（需逐厂商重新录入）。确定继续？",
            "解密密钥轮换", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        try
        {
            _aiConfig.RotateMasterKeys();
            _aiConfig.Save();
            AiConfigStatus = "解密密钥已轮换：请重新录入各厂商 API Key";
            Notify?.Invoke(AiConfigStatus);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            AiConfigStatus = $"解密密钥轮换失败：{ex.Message}";
            Notify?.Invoke(AiConfigStatus);
        }
    }

    private ProviderConfig? CurrentProvider =>
        _aiConfig.Config.Vendors.FirstOrDefault(provider => provider.Id == AiProviderId);

    private AiModelConfig? CurrentModel =>
        CurrentProvider?.Models.FirstOrDefault(model => model.Id == AiDefaultModelId)
        ?? CurrentProvider?.Models.FirstOrDefault();

    private void RefreshApiKeyState()
    {
        var provider = CurrentProvider;
        var saved = provider is not null && provider.Auth.Type != "none" && !string.IsNullOrWhiteSpace(provider.ApiKeyCipher);
        if (HasSavedApiKey == saved) return;
        HasSavedApiKey = saved;
        OnPropertyChanged(nameof(AiApiKeyPlaceholder));
        OnPropertyChanged(nameof(CanTestConnection));
    }

    private void LoadProvider(ProviderConfig provider)
    {
        _newProviderLadder = null;
        _activateProviderOnSave = false;
        InvalidateModelFetch();
        AiProviderId = provider.Id;
        AiLabel = provider.Label;
        AiBaseUrl = provider.BaseUrl;
        var authType = provider.Auth.Type;
        AiAuthType = authType == "x-api-key" ? "x-api-key" : authType;
        AiApiKey = "";
        AiDefaultModelId = provider.DefaultModelId ?? "";
        AiNewModelId = "";
        SelectedLevel = EffectiveLevelId(_aiConfig.DefaultModel(provider), provider);
    }

    private static string? EffectiveLevelId(AiModelConfig? model, ProviderConfig? provider) =>
        model?.Ladder is null ? provider?.ActiveLevelId : model.ActiveLevelId;

    private void LoadThinkingDraft()
    {
        var ladder = CurrentModel?.Ladder ?? CurrentProvider?.Ladder ?? _newProviderLadder;
        LoadThinkingDraftFromLadder(ladder);
    }

    private void LoadThinkingDraftFromLadder(LadderConfig? ladder)
    {
        AiThinkingPath = ladder?.Path ?? "";
        AiThinkingDefaultLevel = ladder?.Levels.FirstOrDefault()?.Id;
        AiThinkingLevels = new ObservableCollection<AiThinkingLevelDraft>(
            ladder?.Levels.Select(level => new AiThinkingLevelDraft(
                level.Id,
                level.Label,
                level.Value?.ToJsonString() ?? "null")) ?? []);
    }

    private void LoadProviderThinkingDraft()
    {
        var provider = CurrentProvider;
        var ladder = provider?.Ladder ?? _newProviderLadder;
        AiProviderThinkingPath = ladder?.Path ?? "";
        AiProviderThinkingDefaultLevel = ladder?.Levels.FirstOrDefault()?.Id;
        AiProviderThinkingLevels = new ObservableCollection<AiThinkingLevelDraft>(
            ladder?.Levels.Select(level => new AiThinkingLevelDraft(
                level.Id,
                level.Label,
                level.Value?.ToJsonString() ?? "null")) ?? []);
        AiProviderParamDrafts = new ObservableCollection<AiParamDraft>(
            provider?.StaticParams.Select(param => new AiParamDraft(param)) ?? []);
    }

    private static bool TryParseParams(
        IEnumerable<AiParamDraft> drafts,
        out List<AiParamDef> result,
        out string error)
    {
        result = [];
        error = "";
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var draft in drafts)
        {
            var key = draft.Key.Trim();
            if (string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl))
            {
                error = "自定义参数名不能为空或包含控制字符";
                return false;
            }
            if (!keys.Add(key))
            {
                error = $"自定义参数「{key}」重复";
                return false;
            }
            if (RequestBodyComposer.ProtectedKeys.Contains(key.Split('.')[0]))
            {
                error = $"自定义参数「{key}」不能覆盖传输层字段";
                return false;
            }
            JsonNode? value;
            try
            {
                value = JsonNode.Parse(draft.Value.Trim());
            }
            catch (JsonException)
            {
                error = $"参数「{key}」的值不是合法 JSON";
                return false;
            }
            result.Add(new AiParamDef { Key = key, Value = value, Enabled = draft.Enabled });
        }
        return true;
    }

    private static bool TryBuildLadder(
        string pathText,
        IEnumerable<AiThinkingLevelDraft> drafts,
        out LadderConfig? ladder,
        out string error)
    {
        ladder = null;
        error = "";
        var path = pathText.Trim();
        var levels = drafts.ToArray();
        if (string.IsNullOrWhiteSpace(path))
        {
            if (levels.Length > 0)
            {
                error = "填写思考参数路径，或清空档位后再保存";
                return false;
            }
            return true;
        }
        var segments = path.Split('.');
        if (segments.Any(string.IsNullOrWhiteSpace))
        {
            error = "思考参数路径不能包含空点号段";
            return false;
        }
        if (RequestBodyComposer.ProtectedKeys.Contains(segments[0]))
        {
            error = "思考参数路径不能覆盖传输层字段";
            return false;
        }
        if (levels.Length == 0)
        {
            error = "请至少添加一个思考档位";
            return false;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<LadderLevel>();
        foreach (var draft in levels)
        {
            var id = draft.Id.Trim();
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
            {
                error = "思考档位 ID 不能为空或重复";
                return false;
            }
            JsonNode? value;
            try
            {
                value = JsonNode.Parse(draft.Value.Trim());
            }
            catch (JsonException)
            {
                error = $"档位「{id}」的值不是合法 JSON";
                return false;
            }
            result.Add(new LadderLevel(id, id, value));
        }
        ladder = new LadderConfig
        {
            Path = path,
            Default = result[0].Id,
            Levels = result,
        };
        return true;
    }

    private static LadderConfig? CloneLadder(LadderConfig? ladder) => ladder is null
        ? null
        : new LadderConfig
        {
            Path = ladder.Path,
            Default = ladder.Default,
            Levels = ladder.Levels.Select(level =>
                new LadderLevel(level.Id, level.Label, level.Value?.DeepClone())).ToList(),
        };

    private void ReloadProviderOptions()
    {
        AiProviders = new ObservableCollection<AiProviderOption>(
            _aiConfig.Config.Vendors.Select(provider => new AiProviderOption(provider.Id, provider.Label)));
        if (AiProviderId is not null && AiProviders.All(provider => provider.Id != AiProviderId))
            AiProviders.Add(new AiProviderOption(AiProviderId, AiLabel));
    }

    private void ReloadModelOptions()
    {
        AiModels = new ObservableCollection<AiModelOption>(
            CurrentProvider?.Models.Select(model => new AiModelOption(model.Id, model.Label)) ?? []);
    }

    private void SyncFetchedModelAddedState()
    {
        var provider = CurrentProvider;
        if (provider is null) return;
        foreach (var option in AvailableAiModels)
            option.IsAdded = provider.Models.Any(model => model.Id == option.Id);
    }

    private void ReloadLevels()
    {
        var provider = CurrentProvider;
        var model = CurrentModel;
        var ladder = model?.Ladder ?? provider?.Ladder ?? _newProviderLadder;
        LadderLevels = new ObservableCollection<LadderLevel>(ladder?.Levels ?? []);
        if (LadderLevels.All(level => level.Id != SelectedLevel))
            SelectedLevel = ladder?.Default ?? LadderLevels.FirstOrDefault()?.Id;
        OnPropertyChanged(nameof(AiSelectionSummary));
    }

    [ObservableProperty] private bool _widgetEnabled;
    [ObservableProperty] private bool _widgetShowInOtherApps;

    [ObservableProperty] private bool _notificationsShowImmediately;
    [ObservableProperty] private bool _autoCheckUpdates;
    [ObservableProperty] private bool _autoStartEnabled;

    [RelayCommand]
    private void SaveNotifications() => SaveNotifications(notify: true);

    public void SaveNotifications(bool notify)
    {
        _settings.Settings.NotificationsShowImmediately = NotificationsShowImmediately;
        _settings.Save();
        if (notify) Notify?.Invoke("通知设置已保存");
    }

    [RelayCommand]
    private void SaveUpdates() => SaveUpdates(notify: true);

    public void SaveUpdates(bool notify)
    {
        _settings.Settings.AutoCheckUpdates = AutoCheckUpdates;
        _settings.Save();
        if (notify) Notify?.Invoke("更新设置已保存");
    }

    [RelayCommand]
    private void SaveAutoStart() => SaveAutoStart(notify: true);

    public void SaveAutoStart(bool notify)
    {
        _settings.Settings.AutoStartEnabled = AutoStartEnabled;
        _settings.Save();
        _autoStartService?.Apply(AutoStartEnabled);
        if (notify) Notify?.Invoke(AutoStartEnabled ? "已开启开机自启动" : "已关闭开机自启动");
    }

    [RelayCommand]
    private void SaveWidget() => SaveWidget(notify: true);

    public void SaveWidget(bool notify)
    {
        _settings.Settings.WidgetEnabled = WidgetEnabled;
        _settings.Settings.WidgetShowInOtherApps = WidgetShowInOtherApps;
        _settings.Save();
        _widgetService?.Refresh();
        if (notify) Notify?.Invoke("桌面组件设置已保存");
    }
}
