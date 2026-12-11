using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;

namespace easyTodo.App.Services;

/// <summary>
/// settings.json（%APPDATA%\easyTodo\config\，本地不同步；开发文档 11.3 / 14）。
/// 收敛加载：坏字段丢弃、不抛错。
/// </summary>
public sealed class AppSettings
{
    /// <summary>同步角色：host / client（第 12 章接入）。</summary>
    public string Role { get; set; } = "client";

    /// <summary>本安装实例稳定设备 ID（GUID）；首次启动生成，LWW 平局与设备绑定使用它。</summary>
    public string SyncDeviceId { get; set; } = "";

    /// <summary>客户端当前主机的数据空间 ID；换主机时重置游标。</summary>
    public string SyncStoreId { get; set; } = "";

    /// <summary>主机地址（client 用；空 = 未连接）。</summary>
    public string SyncHostUrl { get; set; } = "";

    /// <summary>同步主机 HTTP 端口（Kestrel 监听，修改后重启应用生效）。</summary>
    public int SyncHostPort { get; set; } = 58080;

    /// <summary>本机同步展示名；空 = 使用电脑名（只影响展示与发现，不参与身份裁决）。</summary>
    public string SyncDeviceName { get; set; } = "";

    /// <summary>配对签发的长期 Bearer Token（本机凭据，不参与同步）。</summary>
    public string SyncToken { get; set; } = "";

    /// <summary>用户手动断开后阻止自动重连，直到再次连接。</summary>
    public bool SyncManualDisconnect { get; set; }

    /// <summary>是否启用桌面组件。</summary>
    public bool WidgetEnabled { get; set; } = true;

    /// <summary>是否在其他应用前台时也显示；关闭时仅在桌面显示。</summary>
    public bool WidgetShowInOtherApps { get; set; }

    /// <summary>桌面组件是否置顶。</summary>
    public bool WidgetPinned { get; set; }

    /// <summary>桌面组件位置（多显示器物理坐标；显示器拔除回落主屏 ?）。</summary>
    public double WidgetX { get; set; } = double.NaN;
    public double WidgetY { get; set; } = double.NaN;

    /// <summary>AI 建任务首次使用隐私确认（8.6：任务内容将发送至所选厂商）。</summary>
    public bool AiPrivacyConfirmed { get; set; }

    /// <summary>通知发生时直接显示；关闭后只在标题栏累计未读数量。</summary>
    public bool NotificationsShowImmediately { get; set; } = true;

    public bool AutoCheckUpdates { get; set; } = true;

    public DateTimeOffset? LastUpdateCheckAt { get; set; }

    /// <summary>登录 Windows 后是否自动启动应用（写当前用户 Run 键）。</summary>
    public bool AutoStartEnabled { get; set; }

    /// <summary>快捷键覆盖表（动作 Id → 键位文本，如 "Ctrl+Alt+S"）；缺项用 HotkeyService 默认键位。</summary>
    public Dictionary<string, string> Hotkeys { get; set; } = [];

    /// <summary>页面数字直达（todo.* / settings.* → 顶部数字行或小键盘数字）；同层唯一，跨层可重复。</summary>
    public Dictionary<string, int> PageHotkeys { get; set; } = [];
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly string _filePath;
    public AppSettings Settings { get; private set; } = new();

    public SettingsStore(string? filePath = null)
    {
        _filePath = filePath
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "config", "settings.json");
        Load();
    }

    public void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (loaded is not null)
            {
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;
                if (!root.TryGetProperty(nameof(AppSettings.WidgetShowInOtherApps), out _))
                {
                    var pinned = root.TryGetProperty("WidgetPinned", out var pinnedValue) && pinnedValue.GetBoolean();
                    var hideWhenOtherAppActive = !root.TryGetProperty("WidgetHideWhenOtherAppActive", out var hideValue) || hideValue.GetBoolean();
                    loaded.WidgetShowInOtherApps = pinned || !hideWhenOtherAppActive;
                }
                Settings = loaded;
                Log.Information("设置加载完成，文件 {FilePath}", _filePath);
            }
        }
        catch (JsonException ex)
        {
            Log.Warning(ex, "settings.json 加载失败，按默认设置启动");
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Settings, JsonOptions));
            File.Move(tmp, _filePath, overwrite: true);
            Log.Information("设置保存完成，文件 {FilePath}", _filePath);
        }
        catch (IOException ex)
        {
            Log.Warning(ex, "settings.json 写入失败");
        }
    }

    /// <summary>同步设备 ID 首次生成：稳定 GUID 只用于设备绑定与 LWW 平局，展示仍用电脑名。</summary>
    public void EnsureSyncDeviceId()
    {
        if (Guid.TryParseExact(Settings.SyncDeviceId, "N", out _)) return;
        Settings.SyncDeviceId = Guid.NewGuid().ToString("N");
        Save();
        Log.Information("已生成本机同步设备 ID");
    }
}
