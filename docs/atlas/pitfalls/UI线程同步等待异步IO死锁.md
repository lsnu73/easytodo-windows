# UI 线程同步等待异步 IO 导致启动死锁（时好时坏的「有进程无窗口」）

- 影响范围：应用启动 / 任何在 UI 线程触发的懒加载（Query/All）
- 复现条件：%APPDATA%\easyTodo\data\tasks.json **存在**时启动（文件不存在时不会触发——这造成「冒烟正常、实机卡死」的假象）

## 表象

与 DI 递归坑症状相同：进程存活、`Responding=True`、`MainWindowHandle=0`、零日志。`dotnet-stack` 主线程堆栈停在：

```
TodoService.EnsureLoadedSync() → _store.LoadAllAsync().GetAwaiter().GetResult()
TaskListViewModel.Refresh() → … → App.OnStartup
```

## 根因

UI 线程同步阻塞等待 `LoadAllAsync`（内部 `await File.ReadAllTextAsync`）。该 await 捕获了 WPF SynchronizationContext——IO 完成后 continuation 要排回 UI 线程执行，而 UI 线程正被 `GetResult()` 阻塞，任务永远不完成 → 经典 sync-over-async 死锁。

「时好时坏」的解释：文件不存在时 `LoadAllAsync` 同步返回空列表（无真正的异步切换），不死锁；应用一旦写过 tasks.json（首次成功启动/保存后），下次启动必死锁。

## 已采用的修复

- `ITodoStore` 新增**同步**方法 `LoadAll()`，`JsonFileStore` 用同步 IO 实现核心，`LoadAllAsync` 复用同一实现（`Task.FromResult(LoadAll())`，避免双实现漂移）。
- `TodoService.EnsureLoadedSync` 改调 `LoadAll()`；`SyncServerHostedService.Revision` 同步点同理。
- 约束固化：UI 线程禁止对异步 IO 任务 `.GetResult()`/`.Result`（INV-003）。

## 复发防护

- **INV-003**（docs/atlas/invariants.md）+ 本坑文档；代码内 `ITodoStore.LoadAll` 与 `TodoService.EnsureLoadedSync` 均有注释指向本文件。
- 启动验证检查 `MainWindowHandle != 0`。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/任务模型与存储.md](../features/任务模型与存储/任务模型与存储.md)、[atlas/features/任务服务与视图.md](../features/任务服务与视图/任务服务与视图.md)
- 触发位置：`src/easyTodo.Core/TodoService.cs`（EnsureLoadedSync）、`src/easyTodo.Core/Storage/JsonFileStore.cs`
