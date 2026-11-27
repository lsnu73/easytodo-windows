using System.IO;
using System.Reflection;
using easyTodo.App.Services;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class ReminderPopupTests
{
    [Fact]
    public void Sound_plays_once_for_new_reminders_and_not_for_empty_or_duplicate_batches()
    {
        WpfTestRunner.Run(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "easyTodo-reminder-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            ReminderPopupWindow? popup = null;
            try
            {
                var service = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")));
                var scheduler = new ReminderScheduler(service, Path.Combine(dir, "reminder-state.json"));
                var sounds = 0;
                popup = new ReminderPopupWindow(service, scheduler, () => sounds++);
                popup.ShowActivated = false;
                popup.Left = -10000;
                popup.Top = -10000;
                var first = new TodoTask { Id = Guid.NewGuid(), Title = "第一条", DeviceId = "test", ReminderAt = DateTimeOffset.Now };

                popup.AddRange([]);
                sounds.ShouldBe(0);
                popup.IsVisible.ShouldBeFalse();

                popup.AddRange([first]);
                sounds.ShouldBe(1);
                popup.IsVisible.ShouldBeTrue();

                popup.AddRange([first]);
                sounds.ShouldBe(1);

                popup.AddRange([first with { Id = Guid.NewGuid(), Title = "第二条" }]);
                sounds.ShouldBe(1);
                typeof(ReminderPopupWindow).GetField("_current", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(popup, null);
                typeof(ReminderPopupWindow).GetMethod("ShowNext", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(popup, null);
                sounds.ShouldBe(2);
            }
            finally
            {
                popup?.Close();
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
    }
}
