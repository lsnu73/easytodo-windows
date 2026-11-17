using easyTodo.Core.Models;

namespace easyTodo.Core.Abstractions;

/// <summary>
/// 任务存储接口（开发文档 4.2）。P0 实现 JsonFileStore；SQLite 升级时换注册不改调用方。
/// </summary>
public interface ITodoStore
{
    Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default);

    /// <summary>全量原子写。</summary>
    Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken ct = default);
}
