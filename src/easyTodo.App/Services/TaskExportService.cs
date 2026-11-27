using easyTodo.Core.Abstractions;

namespace easyTodo.App.Services;

public sealed class TaskExportService
{
    public async Task ExportAsync(TaskSaveFailure failure, string filePath)
    {
        if (string.IsNullOrWhiteSpace(failure.Json))
            throw new InvalidOperationException("无法生成任务数据快照。");
        var path = Path.GetFullPath(filePath);
        var tmpPath = path + ".tmp";
        try
        {
            await File.WriteAllTextAsync(tmpPath, failure.Json);
            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmpPath); } catch { }
            throw;
        }
    }
}
