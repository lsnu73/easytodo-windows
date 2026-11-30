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

    /// <summary>主机地址（client 用；空 = 默认本机 127.0.0.1:58080）。</summary>
    public string SyncHostUrl { get; set; } = "http://127.0.0.1:58080";

    /// <summary>配对签发的长期 Bearer token（12.2-3；空 = 未配对不鉴权）。</summary>
    public string SyncToken { get; set; } = "";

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
}
