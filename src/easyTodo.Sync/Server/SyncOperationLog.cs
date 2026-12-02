using System.Text.Json;
using System.Text.Json.Serialization;
using easyTodo.Core.Models;
using Serilog;

namespace easyTodo.Sync.Server;

/// <summary>主机操作日志：只保留上次成功启动以来尚未压实到任务表的操作，启动时重放后清空。</summary>
internal sealed class SyncOperationLog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly object _gate = new();
    private List<Entry> _entries = [];

    public SyncOperationLog(string path)
    {
        _path = path;
        Load();
    }

    public IReadOnlyList<Entry> Entries => _entries;

    public void Append(IEnumerable<TodoTask> tasks)
    {
        lock (_gate)
        {
            var changed = false;
            foreach (var task in tasks)
            {
                if (task.Revision <= 0) continue;
                if (_entries.Any(entry => entry.Task.Id == task.Id && entry.Task.Revision == task.Revision))
                    continue;
                _entries.Add(new Entry(task.Revision, task with { }, DateTimeOffset.UtcNow));
                changed = true;
            }
            if (changed) Persist();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries = [];
            Persist();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var state = JsonSerializer.Deserialize<State>(File.ReadAllText(_path), JsonOptions);
            _entries = state?.Entries?.Where(entry => entry.Task is not null).ToList() ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "同步操作日志损坏，按空日志启动：{Path}", _path);
            _entries = [];
        }
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new State(1, _entries.ToList()), JsonOptions));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "同步操作日志写入失败：{Path}", _path);
        }
    }

    internal sealed record Entry(long Seq, TodoTask Task, DateTimeOffset RecordedAt);

    private sealed record State(int SchemaVersion, List<Entry> Entries);
}