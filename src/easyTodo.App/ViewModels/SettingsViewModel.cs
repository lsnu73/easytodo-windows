using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using easyTodo.App.Ai;
using easyTodo.App.Services;

namespace easyTodo.App.ViewModels;

/// <summary>
/// 设置页 ViewModel：同步（角色/主机地址/配对令牌）、AI（厂商配置/参数预览/阶梯档位/主密钥轮换）、桌面组件开关。
/// AI 密钥经 AiConfigFileService 加密写回 providers.json（8.3/8.5），明文不落盘。
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _settings;
    private readonly AiConfigFileService _aiConfig;
    private readonly WidgetVisibilityService? _widgetService;

    public event Action<string>? Notify; // UI 轻提示

    public SettingsViewModel(SettingsStore settings, AiConfigFileService aiConfig, WidgetVisibilityService? widgetService = null)
    {
        _settings = settings;
        _aiConfig = aiConfig;
        _widgetService = widgetService;
        _aiConfig.Load();

        // 同步
        _syncRole = settings.Settings.Role;
        _syncHostUrl = settings.Settings.SyncHostUrl;
        _syncToken = settings.Settings.SyncToken;

        // 组件
        _widgetPinned = settings.Settings.WidgetPinned;
        _widgetHideWhenOtherAppActive = settings.Settings.WidgetHideWhenOtherAppActive;

        LoadProvider(_aiConfig.ActiveProvider());
        ReloadLevels();
    }

    // ===== 同步（第 12 章） =====
    public ObservableCollection<string> SyncRoles { get; } = ["client", "host"];

    [ObservableProperty] private string _syncRole;
    [ObservableProperty] private string _syncHostUrl;
    [ObservableProperty] private string _syncToken;

    [RelayCommand]
    private void SaveSync() => SaveSync(notify: true);

    /// <summary>notify=false：资料卷内联防抖存档用，静默落盘不弹轻提示。</summary>
    public void SaveSync(bool notify)
    {
        _settings.Settings.Role = SyncRole is "host" ? "host" : "client";
        _settings.Settings.SyncHostUrl = SyncHostUrl.Trim();
        _settings.Settings.SyncToken = SyncToken.Trim();
        _settings.Save();
        if (notify) Notify?.Invoke("同步设置已保存（重启应用后生效）");
    }

    // ===== AI（第 8 章） =====
    public ObservableCollection<string> AuthTypes { get; } = ["bearer", "x-api-key", "none"];

    [ObservableProperty] private string? _aiProviderId;
    [ObservableProperty] private string _aiLabel = "";
    [ObservableProperty] private string _aiBaseUrl = "";
    [ObservableProperty] private string _aiAuthType = "bearer";
    [ObservableProperty] private string _aiApiKey = ""; // 输入框明文，保存时立即加密，不回显
    [ObservableProperty] private string _aiDefaultModelId = "";
    [ObservableProperty] private string _aiParamsPreview = "";
    [ObservableProperty] private ObservableCollection<string> _ladderLevels = [];
    [ObservableProperty] private string? _selectedLevel;

    [RelayCommand]
    private void NewProvider()
    {
        AiProviderId = "provider-" + Guid.NewGuid().ToString("N")[..6];
        AiLabel = "新厂商";
        AiBaseUrl = "https://api.example.com/v1";
        AiAuthType = "bearer";
        AiApiKey = "";
        AiDefaultModelId = "";
        SelectedLevel = null;
        AiParamsPreview = "";
    }

    [RelayCommand]
    private void SaveProvider() => SaveProvider(notify: true);

    /// <summary>notify=false：资料卷内联防抖存档用，静默落盘（密钥仍即时加密）。</summary>
    public void SaveProvider(bool notify)
    {
        var config = _aiConfig.Config;
        var provider = config.Providers.FirstOrDefault(p => p.Id == AiProviderId);
        if (provider is null)
        {
            provider = new ProviderConfig { Id = AiProviderId ?? "provider-" + Guid.NewGuid().ToString("N")[..6] };
            config.Providers.Add(provider);
        }

        provider.Label = AiLabel;
        provider.BaseUrl = AiBaseUrl.Trim();
        provider.AuthType = AiAuthType;
        provider.DefaultModelId = string.IsNullOrWhiteSpace(AiDefaultModelId) ? null : AiDefaultModelId.Trim();
        if (provider.Models.Count == 0 && !string.IsNullOrWhiteSpace(AiDefaultModelId))
            provider.Models.Add(new AiModelConfig { Id = provider.DefaultModelId, Label = provider.DefaultModelId });

        // API Key：有输入才写（立即加密，输入框清空，不回显明文，8.3）
        if (AiApiKey.Trim().Length > 0 && provider.AuthType != "none")
        {
            try
            {
                provider.ApiKeyCipher = ApiKeyCipher.Encrypt(AiApiKey.Trim(), CredentialStore.GetOrCreateMasterKey());
                provider.KeyUnavailable = false;
            }
            catch (Exception ex)
            {
                Notify?.Invoke("密钥加密失败：" + ex.Message);
                return;
            }
        }
        AiApiKey = "";

        config.ActiveProviderId = provider.Id;
        if (SelectedLevel is { } level) provider.ActiveLevelId = level;
        _aiConfig.Save();
        if (notify) Notify?.Invoke($"AI 厂商「{provider.Label}」已保存（密文落盘 providers.json）");
    }

    [RelayCommand]
    private void PreviewParams()
    {
        var provider = _aiConfig.Config.Providers.FirstOrDefault(p => p.Id == AiProviderId);
        if (provider is null)
        {
            AiParamsPreview = "（尚未保存厂商配置）";
            return;
        }
        var model = provider.Models.FirstOrDefault(m => m.Id == provider.DefaultModelId) ?? provider.Models.FirstOrDefault();
        var (_, warnings) = RequestBodyComposer.ComposeUserLayer(provider, model);
        var mergedParams = provider.Params.Select(p => $"{p.Key} = {(p.Enabled ? p.Value?.ToJsonString() ?? "(null)" : "(禁用)")}")
            .Concat(model?.Params.Select(p => $"[模型] {p.Key} = {(p.Enabled ? p.Value?.ToJsonString() ?? "(null)" : "(禁用)")}") ?? []);
        AiParamsPreview = "用户参数层（后写不可覆盖受保护键）：\n" + string.Join("\n", mergedParams)
            + (warnings.Count > 0 ? "\n\n警告：\n" + string.Join("\n", warnings) : "");
    }

    [RelayCommand]
    private void RotateMasterKey()
    {
        var confirm = System.Windows.MessageBox.Show(
            "轮换主密钥后，已保存的所有厂商 API Key 密文将无法解密（需逐厂商重新录入）。确定继续？",
            "主密钥轮换", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        CredentialStore.RegenerateMasterKey();
        foreach (var p in _aiConfig.Config.Providers)
            p.KeyUnavailable = true;
        _aiConfig.Save();
        Notify?.Invoke("主密钥已轮换：请重新录入各厂商 API Key");
    }

    private void LoadProvider(ProviderConfig? provider)
    {
        if (provider is null)
        {
            NewProvider();
            return;
        }
        AiProviderId = provider.Id;
        AiLabel = provider.Label;
        AiBaseUrl = provider.BaseUrl;
        AiAuthType = provider.AuthType;
        AiApiKey = "";
        AiDefaultModelId = provider.DefaultModelId ?? "";
        SelectedLevel = provider.ActiveLevelId;
    }

    private void ReloadLevels()
    {
        var provider = _aiConfig.ActiveProvider();
        LadderLevels = [.. (provider?.Ladder?.Levels ?? []).Select(l => l.Id)];
        SelectedLevel ??= provider?.Ladder?.DefaultLevelId ?? LadderLevels.FirstOrDefault();
        OnPropertyChanged(nameof(LadderLevels));
    }

    // ===== 桌面组件（11.2） =====
    [ObservableProperty] private bool _widgetPinned;
    [ObservableProperty] private bool _widgetHideWhenOtherAppActive;

    [RelayCommand]
    private void SaveWidget() => SaveWidget(notify: true);

    /// <summary>notify=false：资料卷内联开关存档用，静默落盘（组件刷新照常生效）。</summary>
    public void SaveWidget(bool notify)
    {
        _settings.Settings.WidgetPinned = WidgetPinned;
        _settings.Settings.WidgetHideWhenOtherAppActive = WidgetHideWhenOtherAppActive;
        _settings.Save();
        _widgetService?.Refresh();
        if (notify) Notify?.Invoke("桌面组件设置已保存");
    }
}
