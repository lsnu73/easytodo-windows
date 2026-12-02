using easyTodo.App.Services;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

public sealed class ReminderRoutingAndTrayTests
{
    private static TodoTask TaskWith(Guid id, DateTimeOffset? reminderAt) => new()
    {
        Id = id,
        Title = "写周报",
        DeviceId = "test",
        ReminderAt = reminderAt,
    };

    [Fact]
    public void Due_notification_uses_reminder_time_and_stable_source_key()
    {
        var id = Guid.NewGuid();
        var reminderAt = new DateTimeOffset(2026, 12, 2, 9, 5, 0, TimeSpan.FromHours(8));
        var task = TaskWith(id, reminderAt);

        var due = ReminderNotifications.Build(task);

        due.Title.ShouldBe("待办到期");
        due.Message.ShouldBe("写周报");
        due.OccurredAt.ShouldBe(reminderAt);
        due.SourceKey.ShouldBe($"{id:N}@{reminderAt:O}");
        due.Action.Kind.ShouldBe(NotificationActionKind.OpenTask);
        ReminderNotifications.SourceKey(task).ShouldBe(due.SourceKey);
    }

    [Fact]
    public void Due_notification_source_key_follows_snoozed_reminder_time()
    {
        var task = TaskWith(Guid.NewGuid(), new DateTimeOffset(2026, 12, 2, 9, 5, 0, TimeSpan.FromHours(8)));
        var first = ReminderNotifications.SourceKey(task);

        var snoozed = task with { ReminderAt = task.ReminderAt!.Value.AddMinutes(15) };

        ReminderNotifications.SourceKey(snoozed).ShouldNotBe(first);
    }

    [Fact]
    public void Missing_reminder_time_falls_back_to_task_id_for_source_key()
    {
        var task = TaskWith(Guid.NewGuid(), null);

        ReminderNotifications.SourceKey(task).ShouldBe(task.Id.ToString("N"));
    }

    [Theory]
    [InlineData(true, 1, ReminderScanAction.NotificationCenter)]
    [InlineData(true, 24 * 6, ReminderScanAction.NotificationCenter)]
    [InlineData(true, 24 * 7, ReminderScanAction.NotificationCenter)]
    [InlineData(true, 24 * 8, ReminderScanAction.Skip)]
    [InlineData(false, 1, ReminderScanAction.Popup)]
    [InlineData(false, 23, ReminderScanAction.Popup)]
    [InlineData(false, 24, ReminderScanAction.Popup)]
    [InlineData(false, 25, ReminderScanAction.Skip)]
    public void Scan_policy_routes_startup_misses_to_center_and_running_due_to_popup(
        bool startup, int ageHours, ReminderScanAction expected)
    {
        ReminderScanPolicy.Classify(TimeSpan.FromHours(ageHours), startup).ShouldBe(expected);
    }

    [Fact]
    public void Tray_pairing_item_shows_code_without_parenthetical_note()
    {
        TrayMenuText.PairingCodeItem("123456").ShouldBe("配对码 123456");
        TrayMenuText.PairingCodeItem(null).ShouldBe("配对码 已停止");
        TrayMenuText.PairingCodeItem("  ").ShouldBe("配对码 已停止");

        var item = TrayMenuText.PairingCodeItem("123456");
        item.ShouldNotContain("（");
        item.ShouldNotContain("）");
        item.ShouldNotContain("局域网客户端配对用");
    }

    [Fact]
    public void Tray_pairing_dialog_contains_code_and_no_parenthetical_note()
    {
        var text = TrayMenuText.PairingCodeDialog("123456");

        text.ShouldContain("局域网配对码：123456");
        text.ShouldNotContain("（");
        text.ShouldNotContain("）");
        text.ShouldNotContain("局域网客户端配对用");
    }

    [Theory]
    [InlineData("--restart", true)]
    [InlineData("--RESTART", true)]
    [InlineData("--restart-now", false)]
    [InlineData("", false)]
    public void Restart_argument_is_detected_without_prefix_matching(string argument, bool expected)
    {
        AppRestart.IsRestartRequested([argument]).ShouldBe(expected);
        AppRestart.IsRestartRequested([]).ShouldBeFalse();
    }

    [Fact]
    public void Restart_command_uses_entry_assembly_only_for_dotnet_runtime()
    {
        AppRestart.BuildCommand(@"C:\Apps\easyTodo.App.exe", @"C:\Apps\easyTodo.App.dll")
            .ShouldBe((@"C:\Apps\easyTodo.App.exe", "--restart"));

        AppRestart.BuildCommand(@"C:\Program Files\dotnet\dotnet.exe", @"C:\src\easyTodo.App.dll")
            .ShouldBe((@"C:\Program Files\dotnet\dotnet.exe", "\"C:\\src\\easyTodo.App.dll\" --restart"));

        AppRestart.BuildCommand(@"C:\Program Files\dotnet\dotnet.exe", null)
            .ShouldBe((@"C:\Program Files\dotnet\dotnet.exe", "--restart"));
    }
}