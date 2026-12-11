using System.Windows;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Sync.Contracts;
using Serilog;

namespace easyTodo.App.Infrastructure.Sync;

/// <summary>App 存储适配（开发文档 §13.3）：把事务型任务存储接到同步模块，并在远端写入后刷新界面缓存。</summary>
public sealed class TodoStoreSyncAdapter : ISyncTaskStore, ISyncOperationStore
{
    private readonly ITodoStore _store;
    private readonly TodoService _todo;
    private readonly SyncTaskRepository _operations;

    public TodoStoreSyncAdapter(ITodoStore store, TodoService todo, SyncTaskRepository operations)
    {
        _store = store;
        _todo = todo;
        _operations = operations;
        _operations.LocalSaveMerged += ReloadTodoCache;
    }

    public IReadOnlyList<TodoTask> LoadAll() => _store.LoadAll();

    public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken cancellationToken = default) =>
        _store.LoadAllAsync(cancellationToken);

    public Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken cancellationToken = default) =>
        _store.SaveAsync(tasks, cancellationToken);

    public Task<IReadOnlyList<SyncOperation>> LoadPendingOperationsAsync(CancellationToken cancellationToken = default) =>
        _operations.LoadPendingOperationsAsync(cancellationToken);

    public Task AcknowledgeOperationsAsync(IReadOnlyList<Guid> operationIds, CancellationToken cancellationToken = default) =>
        _operations.AcknowledgeOperationsAsync(operationIds, cancellationToken);

    public Task DiscardPendingOperationsAsync(CancellationToken cancellationToken = default) =>
        _operations.DiscardPendingOperationsAsync(cancellationToken);

    public Task EnqueueAllAsync(CancellationToken cancellationToken = default) =>
        _operations.EnqueueAllAsync(cancellationToken);

    public async Task<T> MutateTasksAsync<T>(
        Func<IReadOnlyList<TodoTask>, (IReadOnlyList<TodoTask> Tasks, T Result)> mutate,
        CancellationToken cancellationToken = default)
    {
        var result = await _operations.MutateTasksAsync(mutate, cancellationToken);
        ReloadTodoCache();
        return result;
    }

    public async Task ReplaceTasksPreservingPendingAsync(IReadOnlyList<TodoTask> tasks,
        IReadOnlyCollection<Guid>? excludeOperationIds = null, CancellationToken cancellationToken = default)
    {
        await _operations.ReplaceTasksPreservingPendingAsync(tasks, excludeOperationIds, cancellationToken);
        ReloadTodoCache();
    }

    private void ReloadTodoCache()
    {
        // 同步写盘绕过 TodoService 缓存：刷新内存并广播，否则本地后续写会用旧缓存覆盖同步结果
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            _ = _todo.ReloadFromStoreAsync(CancellationToken.None, fromSync: true)
                .ContinueWith(task => Log.Warning(task.Exception, "同步后刷新任务缓存失败"),
                    TaskContinuationOptions.OnlyOnFaulted);
            return;
        }
        dispatcher.BeginInvoke(new Action(() =>
        {
            _ = _todo.ReloadFromStoreAsync(CancellationToken.None, fromSync: true)
                .ContinueWith(task => Log.Warning(task.Exception, "同步后刷新任务缓存失败"),
                    TaskContinuationOptions.OnlyOnFaulted);
        }));
    }
}