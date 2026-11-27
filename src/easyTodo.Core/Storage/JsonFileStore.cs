using System.IO;
using System.Text.Json;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using Serilog;

namespace easyTodo.Core.Storage;

/// <summary>
/// JSON 文件存储（开发文档 4.2）：`%APPDATA%\easyTodo\data\tasks.json`。
/// 原子写（tmp → File.Move overwrite）；加载收敛——坏文件改名备份后从空库启动，绝不崩溃。
/// </summary>
public sealed class JsonFileStore : ITodoStore
{
    private readonly string _filePath;
    private readonly TimeProvider _timeProvider;

    public event EventHandler<TaskSaveFailure>? SaveFailed;

    public JsonFileStore(string? filePath = null, TimeProvider? timeProvider = null)
    {
        _filePath = filePath ?? DefaultPath();
        _timeProvider = timeProvider ?? TimeProvider.System;
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
    }

    public static string DefaultPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "easyTodo", "data", "tasks.json");
    }

    public IReadOnlyList<TodoTask> LoadAll()
    {
        if (!File.Exists(_filePath)) return [];

        string json;
        try
        {
            json = File.ReadAllText(_filePath);
        }
        catch (IOException ex)
        {
            Log.Warning(ex, "任务文件读取失败，按空库启动：{FilePath}", _filePath);
            return [];
        }

        if (!LoadConvergence.IsFileUsable(json, out var warnings))
        {
            BackupCorrupt();
            return [];
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var schemaVersion = root.TryGetProperty("schemaVersion", out var sv) && sv.TryGetInt32(out var v) ? v : 1;
        if (schemaVersion < 2) warnings.Add($"schemaVersion {schemaVersion} → 2 自动迁移完成");

        var result = root.TryGetProperty("tasks", out var arr)
            ? LoadConvergence.ConvergeTasks(arr, schemaVersion)
            : new LoadConvergence.ConvergedResult([], ["tasks 字段缺失，已按空库启动"]);

        foreach (var warning in warnings)
            Log.Warning("任务数据加载警告：{Warning}", warning);
        Log.Information("任务数据加载完成，文件 {FilePath}，任务数 {TaskCount}", _filePath, result.Tasks.Count);
        return result.Tasks;
    }

    /// <summary>异步形态复用同步核心：本地小文件同步完成即可，避免双实现漂移。</summary>
    public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default) => Task.FromResult(LoadAll());

    public async Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken ct = default)
    {
        var stage = TaskSaveStage.CreateDirectory;
        try
        {
            var dir = Path.GetDirectoryName(_filePath)!;
            Directory.CreateDirectory(dir);

            var json = LoadConvergence.SerializeFile(tasks);
            var tmpPath = _filePath + ".tmp";
            stage = TaskSaveStage.WriteTemporaryFile;
            await File.WriteAllTextAsync(tmpPath, json, ct);

            stage = TaskSaveStage.ReplaceFile;
            File.Move(tmpPath, _filePath, overwrite: true);
            Log.Information("任务数据保存完成，文件 {FilePath}，任务数 {TaskCount}", _filePath, tasks.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error(ex, "任务数据保存失败，阶段 {Stage}，文件 {FilePath}，任务数 {TaskCount}",
                stage, _filePath, tasks.Count);
            string json;
            try { json = LoadConvergence.SerializeFile(tasks); }
            catch { json = ""; }
            var failure = new TaskSaveFailure(_filePath, stage, ex, tasks.Count, json);
            try { SaveFailed?.Invoke(this, failure); }
            catch { }
            throw;
        }
    }

    private void BackupCorrupt()
    {
        try
        {
            var stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss");
            File.Move(_filePath, Path.Combine(Path.GetDirectoryName(_filePath)!, $"tasks.json.corrupt-{stamp}"));
            Log.Warning("tasks.json 已损坏，已备份为 tasks.json.corrupt-{Stamp}，从空库启动", stamp);
        }
        catch (IOException ex)
        {
            Log.Warning(ex, "tasks.json 损坏且备份失败，从空库启动");
        }
    }
}
