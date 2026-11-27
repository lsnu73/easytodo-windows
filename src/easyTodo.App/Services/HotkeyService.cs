using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace easyTodo.App.Services;

/// <summary>可自定义快捷键动作：Id = settings.json Hotkeys 的键；Global = 额外注册系统级热键（主窗收进托盘也生效）。</summary>
public sealed record HotkeyAction(string Id, string Title, string DefaultGesture, bool Global);

/// <summary>
/// 快捷键表（自定义绑定 + Win32 全局热键）。
/// - 绑定文本存 AppSettings.Hotkeys 覆盖表，缺项回落 DefaultGesture；改绑即时落盘并重注册全局键。
/// - Esc / Enter 属于通用「取消·确认」链路，保持固定不进本表（设置页另列静态行）。
/// - 数字键 0–9（顶部数字行与小键盘）保留给页面数字直达，不带修饰键的自定义动作不能占用。
/// - 全局热键挂在主窗 HWND（隐藏到托盘时句柄仍在），因此 Ctrl+Alt+A 不依赖主窗焦点。
/// - 文本框有焦点时，不带 Ctrl/Alt 的绑定不响应，避免打字被快捷键吃掉。
/// </summary>
public sealed class HotkeyService
{
    public static readonly HotkeyAction[] Actions =
    [
        new("search.focus", "打开搜索", "Ctrl+F", false),
        new("task.create", "添加代办", "空格", false),
        new("settings.toggle", "打开/收起设置", "Ctrl+Alt+S", false),
        new("app.show", "显示/隐藏软件页面", "Ctrl+Alt+A", true),
        new("canvas.remove", "画布移除卡片（任务保留）", "Delete", false),
        new("canvas.delete", "画布删除代办（进已删除纸）", "Shift+Delete", false),
    ];

    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModWin = 0x0008, ModNoRepeat = 0x4000;

    private readonly SettingsStore _store;
    private readonly Dictionary<int, string> _registered = [];
    private IntPtr _hwnd;
    private HwndSource? _source;
    private int _nextToken = 0xA100;

    /// <summary>系统级热键按下（参数 = 动作 Id）。</summary>
    public event Action<string>? GlobalRaised;

    /// <summary>最近一次全局热键注册失败说明（键位被其他程序占用等）；成功为 null。</summary>
    public string? LastGlobalError { get; private set; }

    public HotkeyService(SettingsStore store) => _store = store;

    public static HotkeyAction? Find(string id) => Array.Find(Actions, a => a.Id == id);

    /// <summary>当前生效的键位文本：覆盖表里的合法值优先，否则默认。</summary>
    public string GestureFor(string id)
    {
        var act = Find(id);
        if (act is null) return "";
        if (_store.Settings.Hotkeys.TryGetValue(id, out var text) && TryParse(text, out var m, out var k)) return Format(m, k);
        return act.DefaultGesture;
    }

    /// <summary>这次按键是否命中该动作。textInputFocused 为真时只认带 Ctrl/Alt 的组合。</summary>
    public bool Matches(string id, Key key, ModifierKeys mods, bool textInputFocused)
    {
        if (key == Key.None || Find(id) is null) return false;
        if (mods == ModifierKeys.None && PageNavigationService.TryGetDigit(key, out _)) return false;
        if (!TryParse(GestureFor(id), out var wantMods, out var wantKey)) return false;
        if (wantKey != key || wantMods != mods) return false;
        return !textInputFocused ||
               wantMods.HasFlag(ModifierKeys.Control) || wantMods.HasFlag(ModifierKeys.Alt);
    }

    /// <summary>改绑：非法/冲突（与其他动作撞键位）返回 false 并给出说明；成功落盘并重注册全局键。</summary>
    public bool Bind(string id, string gesture, out string? message)
    {
        message = null;
        var act = Find(id);
        if (act is null) { message = "未知动作"; return false; }
        if (!TryParse(gesture, out var mods, out var key)) { message = "键位无法识别，请重新按"; return false; }
        if (mods == ModifierKeys.None && PageNavigationService.TryGetDigit(key, out _))
        {
            message = "数字键 0–9 保留给页面数字直达";
            return false;
        }
        if (act.Global && !mods.HasFlag(ModifierKeys.Control) && !mods.HasFlag(ModifierKeys.Alt))
        {
            message = "系统级热键要带 Ctrl 或 Alt";
            return false;
        }
        foreach (var other in Actions)
        {
            if (other.Id == id) continue;
            if (TryParse(GestureFor(other.Id), out var om, out var ok) && om == mods && ok == key)
            {
                message = $"已与「{other.Title}」冲突";
                return false;
            }
        }
        _store.Settings.Hotkeys[id] = Format(mods, key);
        _store.Save();
        RegisterGlobals();
        message = LastGlobalError;
        return true;
    }

    /// <summary>恢复该动作默认键位。</summary>
    public void Reset(string id)
    {
        _store.Settings.Hotkeys.Remove(id);
        _store.Save();
        RegisterGlobals();
    }

    /// <summary>全部恢复默认键位。</summary>
    public void ResetAll()
    {
        _store.Settings.Hotkeys.Clear();
        _store.Save();
        RegisterGlobals();
    }

    /// <summary>主窗 SourceInitialized 后挂 HWND 并注册全局热键。</summary>
    public void Attach(Window window)
    {
        _hwnd = new WindowInteropHelper(window).Handle;
        if (_hwnd == IntPtr.Zero) return;
        _source ??= HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
        RegisterGlobals();
    }

    private void RegisterGlobals()
    {
        if (_hwnd == IntPtr.Zero) return;
        foreach (var token in _registered.Keys) UnregisterHotKey(_hwnd, token);
        _registered.Clear();
        var failed = new List<string>();
        foreach (var act in Actions.Where(a => a.Global))
        {
            if (!TryParse(GestureFor(act.Id), out var mods, out var key)) continue;
            var token = _nextToken++;
            if (RegisterHotKey(_hwnd, token, ToWinMods(mods) | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key)))
                _registered[token] = act.Id;
            else failed.Add($"{GestureFor(act.Id)} 已被系统或其他程序占用");
        }
        LastGlobalError = failed.Count > 0 ? string.Join("；", failed) : null;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _registered.TryGetValue(wParam.ToInt32(), out var id))
        {
            GlobalRaised?.Invoke(id);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static uint ToWinMods(ModifierKeys mods)
    {
        uint m = 0;
        if (mods.HasFlag(ModifierKeys.Alt)) m |= ModAlt;
        if (mods.HasFlag(ModifierKeys.Control)) m |= ModControl;
        if (mods.HasFlag(ModifierKeys.Shift)) m |= ModShift;
        if (mods.HasFlag(ModifierKeys.Windows)) m |= ModWin;
        return m;
    }

    // ===== 键位文本 ⇄ (修饰键, 键) =====

    /// <summary>显示文本，如 Ctrl+Alt+S、Shift+Delete。</summary>
    public static string Format(ModifierKeys mods, Key key)
    {
        var sb = new StringBuilder();
        if (mods.HasFlag(ModifierKeys.Control)) sb.Append("Ctrl+");
        if (mods.HasFlag(ModifierKeys.Alt)) sb.Append("Alt+");
        if (mods.HasFlag(ModifierKeys.Shift)) sb.Append("Shift+");
        if (mods.HasFlag(ModifierKeys.Windows)) sb.Append("Win+");
        sb.Append(KeyName(key));
        return sb.ToString();
    }

    /// <summary>宽松解析（大小写不敏感、支持 1/F9/Esc/空格/Delete）；只按出修饰键没有实体键算失败。</summary>
    public static bool TryParse(string gesture, out ModifierKeys mods, out Key key)
    {
        mods = ModifierKeys.None;
        key = Key.None;
        if (string.IsNullOrWhiteSpace(gesture)) return false;
        foreach (var token in gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (token.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    mods |= ModifierKeys.Control;
                    continue;
                case "alt":
                    mods |= ModifierKeys.Alt;
                    continue;
                case "shift":
                    mods |= ModifierKeys.Shift;
                    continue;
                case "win" or "windows":
                    mods |= ModifierKeys.Windows;
                    continue;
            }
            if (!TryKey(token, out key)) return false;
        }
        return key != Key.None;
    }

    /// <summary>录入用的修饰键判定：单独按 Ctrl/Alt/Shift/Win 时不算一次完整按键。</summary>
    public static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    private static bool TryKey(string token, out Key key)
    {
        if (token.Length == 1 && token[0] is >= '0' and <= '9')
        {
            key = Key.D0 + (token[0] - '0'); // D0..D9 连号
            return true;
        }
        switch (token.ToLowerInvariant())
        {
            case "esc":
            case "escape":
                key = Key.Escape;
                return true;
            case "space" or "空格":
                key = Key.Space;
                return true;
            case "enter" or "return":
                key = Key.Return;
                return true;
        }
        return Enum.TryParse<Key>(token, true, out key) && key != Key.None;
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => $"NumPad{key - Key.NumPad0}",
        Key.Escape => "Esc",
        Key.Space => "空格",
        Key.Return => "Enter",
        _ => key.ToString(),
    };

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
