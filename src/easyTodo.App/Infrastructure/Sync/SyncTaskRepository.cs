using System.IO;
using System.Text.Json;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Sync.Contracts;
using easyTodo.Sync.Protocol;
using Serilog;

namespace easyTodo.App.Infrastructure.Sync;

/// <summary>
/// 任务存储的同步事务层：本地整表保存时把变化写入待发操作，远端应用走同一把锁但不产生操作。
/// 待发操作先于任务表落盘；即使任务表保存中断，下次加载也会把待发操作重新叠回内存。
/// </summary>
public sealed class SyncTaskRepository : IFullTaskStore, ISyncOperationStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ITodoStore _inner;
    private readonly string _outboxPath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<SyncOperation> _pending = [];
    private List<TodoTask>? _baseline;
    private bool _loaded;

    public SyncTaskRepository(ITodoStore inner, string? outboxPath = null)
    {
        _inner = inner;
        _outboxPath = outboxPath ?? DefaultOutboxPath();
    }

    public event EventHandler<TaskSaveFailure>? SaveFailed
    {
        add => _inner.SaveFailed += value;
        remove => _inner.SaveFailed -= value;
    }

    public static string DefaultOutboxPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "easyTodo", "data", "sync-outbox.json");
    }

    public IReadOnlyList<TodoTask> LoadAll()
    {
        _gate.Wait();
        try
        {
            EnsureLoaded();
            return Clone(_baseline!);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            return Clone(_baseline!);
        }
        finally
        {
            _gate.Release();
        }
    }

    public event Action? LocalSaveMerged;

    public async Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken ct = default)
    {
        var mergedRemote = false;
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var provided = Clone(tasks);
            var latest = _baseline!;
            var merged = MergeLocal(latest, provided);
            var operations = Diff(latest, merged);
            if (operations.Count > 0)
            {
                _pending.AddRange(operations);
                await PersistOutboxAsync(ct);
            }
            await _inner.SaveAsync(merged, ct);
            _baseline = Clone(merged);
            mergedRemote = merged.Count != provided.Count ||
                            merged.Any(task => provided.All(item => item.Id != task.Id || item.UpdatedAt != task.UpdatedAt));
        }
        finally
        {
            _gate.Release();
        }
        if (mergedRemote) LocalSaveMerged?.Invoke();
    }

    public async Task ReplaceAllAsync(IReadOnlyList<TodoTask> tasks, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var next = Clone(tasks);
            var keepIds = next.Select(task => task.Id).ToHashSet();
            var before = _pending.Count;
            _pending.RemoveAll(operation => !keepIds.Contains(operation.Task.Id));
            if (_pending.Count != before) await PersistOutboxAsync(ct);
            await _inner.SaveAsync(next, ct);
            _baseline = Clone(next);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<T> MutateTasksAsync<T>(
        Func<IReadOnlyList<TodoTask>, (IReadOnlyList<TodoTask> Tasks, T Result)> mutate,
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var (updated, result) = mutate(Clone(_baseline!));
            var next = Clone(updated);
            await _inner.SaveAsync(next, ct);
            _baseline = next;
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ReplaceTasksPreservingPendingAsync(IReadOnlyList<TodoTask> tasks,
        IReadOnlyCollection<Guid>? excludeOperationIds = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var next = Clone(tasks);
            ApplyPending(next, excludeOperationIds);
            await _inner.SaveAsync(next, ct);
            _baseline = Clone(next);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<SyncOperation>> LoadPendingOperationsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            return _pending.ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AcknowledgeOperationsAsync(IReadOnlyList<Guid> operationIds, CancellationToken ct = default)
    {
        if (operationIds.Count == 0) return;
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var remove = operationIds.ToHashSet();
            var before = _pending.Count;
            _pending.RemoveAll(operation => remove.Contains(operation.OperationId));
            if (_pending.Count != before) await PersistOutboxAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DiscardPendingOperationsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            if (_pending.Count == 0) return;
            _pending.Clear();
            await PersistOutboxAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task EnqueueAllAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureLoadedAsync(ct);
            var changed = false;
            foreach (var task in _baseline!)
            {
                if (_pending.Any(operation => operation.Task.Id == task.Id &&
                                              operation.Task.UpdatedAt == task.UpdatedAt))
                    continue;
                _pending.Add(new SyncOperation(Guid.NewGuid(), task with { }, DateTimeOffset.UtcNow));
                changed = true;
            }
            if (changed) await PersistOutboxAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded) return;
        var tasks = Clone(_inner.LoadAll());
        var before = Clone(tasks);
        var hadOutbox = LoadOutbox();
        var seeded = SeedOutboxIfMissing(tasks, hadOutbox);
        ApplyPending(tasks);
        if (seeded) PersistOutboxAsync(CancellationToken.None).GetAwaiter().GetResult();
        if (!SameState(before, tasks))
            _inner.SaveAsync(tasks, CancellationToken.None).GetAwaiter().GetResult();
        _baseline = tasks;
        _loaded = true;
    }

    private async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (_loaded) return;
        var tasks = Clone(await _inner.LoadAllAsync(ct));
        var before = Clone(tasks);
        var hadOutbox = LoadOutbox();
        var seeded = SeedOutboxIfMissing(tasks, hadOutbox);
        ApplyPending(tasks);
        if (seeded) await PersistOutboxAsync(ct);
        if (!SameState(before, tasks)) await _inner.SaveAsync(tasks, ct);
        _baseline = tasks;
        _loaded = true;
    }

    private static bool SameState(IReadOnlyList<TodoTask> left, IReadOnlyList<TodoTask> right)
    {
        if (left.Count != right.Count) return false;
        var byId = left.ToDictionary(task => task.Id);
        return right.All(task => byId.TryGetValue(task.Id, out var old) &&
                                 old.UpdatedAt == task.UpdatedAt &&
                                 old.DeletedAt == task.DeletedAt &&
                                 string.Equals(old.DeviceId, task.DeviceId, StringComparison.Ordinal));
    }

    private bool SeedOutboxIfMissing(IReadOnlyList<TodoTask> tasks, bool hadOutbox)
    {
        // 旧版本没有发件箱：把现有任务登记为待确认操作，避免升级后首轮全量同步把它们当成已确认
        if (hadOutbox || tasks.Count == 0) return false;
        foreach (var task in tasks)
            _pending.Add(new SyncOperation(Guid.NewGuid(), task with { }, DateTimeOffset.UtcNow));
        return true;
    }

    private void ApplyPending(List<TodoTask> tasks, IReadOnlyCollection<Guid>? excludeOperationIds = null)
    {
        foreach (var operation in _pending)
        {
            if (excludeOperationIds?.Contains(operation.OperationId) == true) continue;
            var index = tasks.FindIndex(task => task.Id == operation.Task.Id);
            if (index < 0)
            {
                tasks.Add(operation.Task with { });
                continue;
            }
            if (LastWriteWinsResolver.Compare(tasks[index], operation.Task) ==
                LastWriteWinsResolver.Outcome.IncomingWins)
                tasks[index] = operation.Task with { };
        }
    }

    private static List<TodoTask> MergeLocal(IReadOnlyList<TodoTask> latest, IReadOnlyList<TodoTask> provided)
    {
        var merged = latest.ToList();
        foreach (var task in provided)
        {
            var index = merged.FindIndex(item => item.Id == task.Id);
            if (index < 0)
            {
                merged.Add(task);
                continue;
            }
            if (LastWriteWinsResolver.Compare(merged[index], task) == LastWriteWinsResolver.Outcome.IncomingWins)
                merged[index] = task;
        }
        return merged;
    }

    private static List<SyncOperation> Diff(IReadOnlyList<TodoTask> previous, IReadOnlyList<TodoTask> next)
    {
        var byId = previous.ToDictionary(task => task.Id);
        var operations = new List<SyncOperation>();
        foreach (var task in next)
        {
            if (!byId.TryGetValue(task.Id, out var old) ||
                old.UpdatedAt != task.UpdatedAt ||
                old.DeletedAt != task.DeletedAt ||
                !string.Equals(old.DeviceId, task.DeviceId, StringComparison.Ordinal))
            {
                operations.Add(new SyncOperation(Guid.NewGuid(), task with { }, DateTimeOffset.UtcNow));
            }
        }
        return operations;
    }

    private bool LoadOutbox()
    {
        _pending = [];
        if (!File.Exists(_outboxPath)) return false;
        try
        {
            var state = JsonSerializer.Deserialize<OutboxState>(File.ReadAllText(_outboxPath), JsonOptions);
            _pending = state?.Pending?.Where(operation => operation.Task is not null).ToList() ?? [];
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "同步发件箱损坏，按首次升级处理：{Path}", _outboxPath);
            _pending = [];
            return false;
        }
    }

    private async Task PersistOutboxAsync(CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(_outboxPath)!;
        Directory.CreateDirectory(dir);
        var tmp = _outboxPath + ".tmp";
        var json = JsonSerializer.Serialize(new OutboxState(1, _pending.ToList()), JsonOptions);
        await File.WriteAllTextAsync(tmp, json, ct);
        File.Move(tmp, _outboxPath, overwrite: true);
    }

    private static List<TodoTask> Clone(IEnumerable<TodoTask> tasks) =>
        tasks.Select(task => task with { }).ToList();

    private sealed record OutboxState(int SchemaVersion, List<SyncOperation> Pending);
}