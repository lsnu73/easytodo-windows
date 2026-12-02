using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Sync.Contracts;

namespace easyTodo.App.Infrastructure.Sync;

/// <summary>App 存储适配（开发文档 §13.3）：把 ITodoStore 适配为 ISyncTaskStore，不向同步模块泄漏具体存储类型。</summary>
public sealed class TodoStoreSyncAdapter(ITodoStore store) : ISyncTaskStore
{
    public IReadOnlyList<TodoTask> LoadAll() => store.LoadAll();

    public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken cancellationToken = default) =>
        store.LoadAllAsync(cancellationToken);

    public Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken cancellationToken = default) =>
        store.SaveAsync(tasks, cancellationToken);
}