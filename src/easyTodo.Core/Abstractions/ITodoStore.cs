using easyTodo.Core.Models;

namespace easyTodo.Core.Abstractions;

public enum TaskSaveStage
{
    CreateDirectory,
    WriteTemporaryFile,
    ReplaceFile,
}

public sealed record TaskSaveFailure(
    string FilePath,
    TaskSaveStage Stage,
    Exception Error,
    int TaskCount,
    string Json);

/// <summary>
/// 任务存储接口（开发文档 4.2）。P0 实现 JsonFileStore；SQLite 升级时换注册不改调用方。
/// </summary>
public interface ITodoStore
{
    event EventHandler<TaskSaveFailure>? SaveFailed;

    /// <summary>同步读取（UI 线程懒加载兜底用；禁止对 LoadAllAsync 做 GetResult——会死锁，见 lore pitfalls）。</summary>
    IReadOnlyList<TodoTask> LoadAll();

    Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default);

    /// <summary>全量原子写。</summary>
    Task SaveAsync(IReadOnlyList<TodoTask> tasks, CancellationToken ct = default);
}

/// <summary>需要区分“本地全量权威覆盖”的存储（例如墓碑物理清理）：不并入同步发件箱。</summary>
public interface IFullTaskStore : ITodoStore
{
    Task ReplaceAllAsync(IReadOnlyList<TodoTask> tasks, CancellationToken ct = default);
}
