using System.Windows.Input;

namespace easyTodo.App.Services;

public sealed record PageNavigationTarget(string Id, string Title, int DefaultDigit, bool IsSettings);

public sealed class PageNavigationService(SettingsStore store)
{
    public static readonly PageNavigationTarget[] Targets =
    [
        new("todo.today", "今天", 4, false),
        new("todo.tomorrow", "明天", 2, false),
        new("todo.week", "近7天", 3, false),
        new("todo.calendar", "日历", 1, false),
        new("todo.canvas", "画布", 5, false),
        new("todo.undated", "未定时", 6, false),
        new("todo.trash", "已删除", 7, false),
        new("settings.sync", "同步连接", 1, true),
        new("settings.widget", "桌面组件", 3, true),
        new("settings.ai", "AI 任务生成", 2, true),
        new("settings.hotkey", "快捷键", 5, true),
        new("settings.about", "关于", 4, true),
    ];

    public int DigitFor(string id)
    {
        var target = Find(id);
        if (target is null) return -1;
        if (store.Settings.PageHotkeys.TryGetValue(id, out var digit) && digit is >= 0 and <= 9) return digit;
        return target.DefaultDigit;
    }

    public static PageNavigationTarget? Find(string id) => Array.Find(Targets, target => target.Id == id);

    public string LabelFor(string id)
    {
        var target = Find(id);
        return target is null ? "" : $"数字 {DigitFor(id)}";
    }

    public PageNavigationTarget? FindByKey(bool settings, Key key)
    {
        if (!TryGetDigit(key, out var digit)) return null;
        return Targets.FirstOrDefault(target => target.IsSettings == settings && GetDigit(target) == digit);
    }

    public bool Bind(string id, Key key, out string? message)
    {
        message = null;
        var target = Find(id);
        if (target is null) { message = "未知页面"; return false; }
        if (!TryGetDigit(key, out var digit))
        {
            message = "页面直达只接受数字键 0–9";
            return false;
        }
        var conflict = Targets.FirstOrDefault(other => other.Id != id && other.IsSettings == target.IsSettings && GetDigit(other) == digit);
        if (conflict is not null)
        {
            message = $"已与「{conflict.Title}」冲突";
            return false;
        }
        store.Settings.PageHotkeys[id] = digit;
        store.Save();
        return true;
    }

    public void ResetAll()
    {
        store.Settings.PageHotkeys.Clear();
        store.Save();
    }

    private int GetDigit(PageNavigationTarget target)
        => store.Settings.PageHotkeys.TryGetValue(target.Id, out var digit) && digit is >= 0 and <= 9
            ? digit
            : target.DefaultDigit;

    public static bool TryGetDigit(Key key, out int digit)
    {
        if (key is >= Key.D0 and <= Key.D9)
        {
            digit = key - Key.D0;
            return true;
        }
        if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            digit = key - Key.NumPad0;
            return true;
        }
        digit = -1;
        return false;
    }
}
