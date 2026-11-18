using System.IO;
using System.Text.Json;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;

namespace easyTodo.Core.Storage;

/// <summary>
/// JSON 文件存储（开发文档 4.2）：`%APPDATA%\easyTodo\data\tasks.json`。
/// 原子写（tmp → File.Move overwrite）；加载收敛——坏文件改名备份后从空库启动，绝不崩溃。
/// </summary>
public sealed class JsonFileStore : ITodoStore
{
    private readonly string _filePath;
    private readonly TimeProvider _timeProvider;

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
        catch (IOException)
        {
            return []; // 文件被占用等瞬时错误 → 视为空库，下次保存覆盖  ?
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

        // 逐条 warning：P0 直接 Console（无日志框架依赖）；后续接日志框架时替换
        foreach (var w in warnings) WriteWarning(w);
        return result.Tasks;
    }

    /// <summary>异步形态复用同步核心：本地小文件同步完成即可，避免双实现漂移。</summary>
    public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default) => Task.FromResult(LoadAll());

    public async Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(dir);

        var file = new { schemaVersion = 2, tasks };
        var tmpPath = _filePath + ".tmp";
        await using (var stream = File.Create(tmpPath))
        {
            await JsonSerializer.SerializeAsync(stream, file, LoadConvergence.SerializerOptions, ct);
        }

        // 原子替换：杜绝半截文件（开发文档 4.2）
        File.Move(tmpPath, _filePath, overwrite: true);
    }

    private void BackupCorrupt()
    {
        try
        {
            var stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss");
            File.Move(_filePath, Path.Combine(Path.GetDirectoryName(_filePath)!, $"tasks.json.corrupt-{stamp}"));
            WriteWarning("tasks.json 已损坏，已备份为 tasks.json.corrupt-" + stamp + "，从空库启动");
        }
        catch (IOException ex)
        {
            WriteWarning("tasks.json 损坏且备份失败：" + ex.Message);
        }
    }

    private static void WriteWarning(string message) =>
        Console.WriteLine($"[easyTodo][storage] {message}  ({DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss})");
}
