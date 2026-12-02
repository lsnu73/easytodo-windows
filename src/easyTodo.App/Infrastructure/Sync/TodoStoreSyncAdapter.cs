using System.Windows;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Sync.Contracts;
using Serilog;

namespace easyTodo.App.Infrastructure.Sync;

/// <summary>App 存储适配（开发文档 §13.3）：把 ITodoStore 适配为 ISyncTaskStore，不向同步模块泄漏具体存储类型。</summary>
public sealed class TodoStoreSyncAdapter(ITodoStore store, TodoService todo) : ISyncTaskStore
{
    public IReadOnlyList<TodoTask> LoadAll() => store.LoadAll();

    public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken cancellationToken = default) =>
        store.LoadAllAsync(cancellationToken);

    public async Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken cancellationToken = default)
    {
        await store.SaveAsync(tasks, cancellationToken);
        // 同步写盘绕过 TodoService 缓存：刷新内存并广播，否则本地后续写会用旧缓存覆盖同步结果
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            _ = todo.ReloadFromStoreAsync(CancellationToken.None);
            return;
        }
        dispatcher.BeginInvoke(new Action(() =>
        {
            _ = todo.ReloadFromStoreAsync(CancellationToken.None)
                .ContinueWith(task => Log.Warning(task.Exception, "同步后刷新任务缓存失败"),
                    TaskContinuationOptions.OnlyOnFaulted);
        }));
    }
}