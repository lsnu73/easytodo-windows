using System.IO;
using System.Windows.Input;
using easyTodo.App.Services;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class PageNavigationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "easyTodo-app-tests", Guid.NewGuid().ToString("N"));
    private readonly string _file;

    public PageNavigationTests()
    {
        _file = Path.Combine(_dir, "settings.json");
    }

    [Fact]
    public void Defaults_are_unique_within_each_layer_and_reusable_across_layers()
    {
        var service = new PageNavigationService(Store());

        foreach (var settings in new[] { false, true })
        {
            var targets = PageNavigationService.Targets.Where(target => target.IsSettings == settings).ToArray();
            targets.Select(target => service.DigitFor(target.Id)).Distinct().Count().ShouldBe(targets.Length);
        }
        service.DigitFor("todo.calendar").ShouldBe(service.DigitFor("settings.sync"));
        service.FindByKey(false, Key.NumPad1)!.Id.ShouldBe("todo.calendar");
        service.FindByKey(false, Key.D1)!.Id.ShouldBe("todo.calendar");
        service.FindByKey(false, Key.NumPad4)!.Id.ShouldBe("todo.today");
        service.FindByKey(true, Key.NumPad1)!.Id.ShouldBe("settings.sync");
        service.FindByKey(true, Key.D1)!.Id.ShouldBe("settings.sync");
        PageNavigationService.Targets.Count(target => target.IsSettings).ShouldBe(5);
        PageNavigationService.Find("settings.widget")!.DefaultDigit.ShouldBe(3);
    }

    [Fact]
    public void Default_digits_match_window_shortcut_layout()
    {
        var service = new PageNavigationService(Store());
        var expected = new Dictionary<string, int>
        {
            ["todo.today"] = 4,
            ["todo.tomorrow"] = 2,
            ["todo.week"] = 3,
            ["todo.calendar"] = 1,
            ["todo.canvas"] = 5,
            ["todo.undated"] = 6,
            ["todo.trash"] = 7,
            ["settings.sync"] = 1,
            ["settings.widget"] = 3,
            ["settings.ai"] = 2,
            ["settings.hotkey"] = 5,
            ["settings.about"] = 4,
        };

        foreach (var (id, digit) in expected)
            service.DigitFor(id).ShouldBe(digit);
    }

    [Fact]
    public void Bind_rejects_same_layer_conflicts_but_allows_cross_layer_reuse()
    {
        var service = new PageNavigationService(Store());

        service.Bind("todo.today", Key.NumPad2, out var conflict).ShouldBeFalse();
        conflict.ShouldNotBeNull();
        conflict.ShouldContain("明天");
        service.DigitFor("todo.today").ShouldBe(4);

        service.Bind("settings.sync", Key.NumPad7, out var crossLayer).ShouldBeTrue(crossLayer);
        service.DigitFor("settings.sync").ShouldBe(service.DigitFor("todo.trash"));
    }

    [Fact]
    public void Bind_accepts_only_unmodified_number_row_and_numpad_digits()
    {
        var service = new PageNavigationService(Store());

        service.Bind("todo.today", Key.D9, out _).ShouldBeTrue();
        service.FindByKey(false, Key.D9)!.Id.ShouldBe("todo.today");
        service.FindByKey(false, Key.NumPad9)!.Id.ShouldBe("todo.today");
        service.Bind("todo.today", Key.Left, out _).ShouldBeFalse();
        service.Bind("todo.today", Key.NumPad0, out _).ShouldBeTrue();
        service.FindByKey(false, Key.NumPad0)!.Id.ShouldBe("todo.today");
        service.FindByKey(false, Key.D0)!.Id.ShouldBe("todo.today");
    }

    [Fact]
    public void Assignment_persists_and_reset_restores_defaults()
    {
        var service = new PageNavigationService(Store());
        service.Bind("todo.today", Key.D9, out _).ShouldBeTrue();

        var reloaded = new PageNavigationService(Store());
        reloaded.DigitFor("todo.today").ShouldBe(9);
        reloaded.FindByKey(false, Key.NumPad9)!.Id.ShouldBe("todo.today");
        reloaded.FindByKey(false, Key.D9)!.Id.ShouldBe("todo.today");

        reloaded.ResetAll();
        new PageNavigationService(Store()).DigitFor("todo.today").ShouldBe(4);
    }

    [Fact]
    public void Hotkeys_require_exact_modifier_match()
    {
        var hotkeys = new HotkeyService(Store());

        hotkeys.Matches("search.focus", Key.F, ModifierKeys.Control, false).ShouldBeTrue();
        hotkeys.Matches("search.focus", Key.F, ModifierKeys.Control | ModifierKeys.Shift, false).ShouldBeFalse();
        hotkeys.Matches("search.focus", Key.F, ModifierKeys.Alt | ModifierKeys.Control, false).ShouldBeFalse();
        hotkeys.Matches("search.focus", Key.F, ModifierKeys.None, false).ShouldBeFalse();
        hotkeys.Matches("canvas.delete", Key.Delete, ModifierKeys.Shift, false).ShouldBeTrue();
        hotkeys.Matches("canvas.delete", Key.Delete, ModifierKeys.None, false).ShouldBeFalse();
        hotkeys.Matches("canvas.delete", Key.Delete, ModifierKeys.Control | ModifierKeys.Shift, false).ShouldBeFalse();
        hotkeys.Matches("canvas.remove", Key.Delete, ModifierKeys.None, true).ShouldBeFalse();
        hotkeys.Matches("task.create", Key.Space, ModifierKeys.None, false).ShouldBeTrue();
        hotkeys.Matches("task.create", Key.Space, ModifierKeys.None, true).ShouldBeFalse();
    }

    [Fact]
    public void Task_create_action_can_be_rebound()
    {
        HotkeyService.Find("task.create")!.DefaultGesture.ShouldBe("空格");
        var hotkeys = new HotkeyService(Store());

        hotkeys.Bind("task.create", "Ctrl+空格", out var message).ShouldBeTrue(message);
        hotkeys.GestureFor("task.create").ShouldBe("Ctrl+空格");
        hotkeys.Matches("task.create", Key.Space, ModifierKeys.Control, false).ShouldBeTrue();
        hotkeys.Matches("task.create", Key.Space, ModifierKeys.None, false).ShouldBeFalse();
    }

    [Fact]
    public void App_toggle_action_and_digit_reservation_are_consistent()
    {
        HotkeyService.Find("app.show")!.Title.ShouldBe("显示/隐藏软件页面");
        HotkeyService.Find("app.show")!.DefaultGesture.ShouldBe("Ctrl+Alt+A");

        var legacyStore = Store();
        legacyStore.Settings.Hotkeys["search.focus"] = "1";
        var legacyHotkeys = new HotkeyService(legacyStore);
        legacyHotkeys.Matches("search.focus", Key.D1, ModifierKeys.None, false).ShouldBeFalse();
        legacyHotkeys.Matches("search.focus", Key.NumPad1, ModifierKeys.None, false).ShouldBeFalse();

        var hotkeys = new HotkeyService(Store());
        hotkeys.Bind("search.focus", "1", out var message).ShouldBeFalse();
        message.ShouldNotBeNull();
        message.ShouldContain("页面数字直达");
        hotkeys.Bind("search.focus", "NumPad1", out message).ShouldBeFalse();
        hotkeys.Bind("search.focus", "Ctrl+1", out message).ShouldBeTrue(message);
        hotkeys.Bind("search.focus", "Ctrl+NumPad1", out message).ShouldBeTrue(message);
    }

    private SettingsStore Store()
    {
        var store = new SettingsStore(_file);
        store.Settings.WidgetX = 0;
        store.Settings.WidgetY = 0;
        return store;
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }
}
