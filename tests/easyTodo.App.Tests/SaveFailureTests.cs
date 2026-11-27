using System.IO;
using System.Windows;
using System.Windows.Controls;
using easyTodo.App.Services;
using easyTodo.App.Views;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class SaveFailureTests
{
    [Fact]
    public async Task Export_writes_failure_snapshot_and_roundtrips_tasks()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-save-failure-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var task = new TodoTask
            {
                Id = Guid.NewGuid(),
                Title = "未保存任务",
                UpdatedAt = DateTimeOffset.UtcNow,
                DeviceId = "test",
                DeletedAt = DateTimeOffset.UtcNow,
            };
            task.PrerequisiteIds.Add(Guid.NewGuid());
            var failure = new TaskSaveFailure(
                Path.Combine(dir, "tasks.json"),
                TaskSaveStage.WriteTemporaryFile,
                new IOException("disk full"),
                1,
                LoadConvergence.SerializeFile([task]));
            var path = Path.Combine(dir, "backup.json");

            await new TaskExportService().ExportAsync(failure, path);

            File.Exists(path + ".tmp").ShouldBeFalse();
            var loaded = await new JsonFileStore(path).LoadAllAsync();
            loaded.Count.ShouldBe(1);
            loaded[0].Title.ShouldBe("未保存任务");
            loaded[0].DeletedAt.ShouldNotBeNull();
            loaded[0].PrerequisiteIds.Count.ShouldBe(1);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Dialog_shows_specific_reason_and_unsaved_warning()
    {
        WpfTestRunner.Run(() =>
        {
            var error = new IOException("disk full") { HResult = unchecked((int)0x80070070) };
            var dialog = new SaveFailureDialog(new TaskSaveFailure(
                "C:\\data\\tasks.json", TaskSaveStage.WriteTemporaryFile, error, 3, "{}"));
            var reason = (TextBlock)dialog.FindName("ReasonText");
            var prompt = (TextBlock)dialog.FindName("PromptText");
            var detail = (TextBox)dialog.FindName("DetailText");
            reason.Text.ShouldContain("磁盘空间不足");
            prompt.Text.ShouldContain("先导出数据备份");
            detail.Text.ShouldContain("C:\\data\\tasks.json");
            detail.Text.ShouldContain("IOException");
            dialog.Close();
        });
    }
}
