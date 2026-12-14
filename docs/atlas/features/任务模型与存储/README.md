# 任务模型与存储

- 最后校验：2026-12-02
- 状态：已上线

## 1. 业务需求

- 使用角色：全部用户；开发者与排障人员。
- 使用场景：每次增删改都落盘到单一 JSON 文件，进程重启后数据不丢。
- 解决的问题：文件损坏会让应用起不来；旧版数据格式升级会丢字段；保存失败时用户不知道原因，也无法在退出前保住数据。
- 成功标准：坏文件/坏条目被丢弃并告警、应用照常启动；schema 1 数据加载时自动迁移；保存失败弹出原因且可导出完整内存快照后再退出。

## 2. 入口与调用链

- 入口：`App` 构建 Host 时把 `ITodoStore` 注册为 `SyncTaskRepository`（开发运行期）包 `JsonFileStore`。
- 调用链：`SyncTaskRepository.SaveAsync`（与基线比较 → 追加待发操作写 sync-outbox.json → 再写任务表）→ `JsonFileStore.SaveAsync`（写 `tasks.json.tmp` 后 `File.Move` 原子替换）。
- 加载链：`JsonFileStore.LoadAllAsync` → `LoadConvergence.IsFileUsable`（坏文件备份后空库启动）→ `LoadConvergence.ConvergeTasks`（逐条丢弃坏条目）→ `LoadConvergence.MigrateV1ToV2`。
- 关键分支：发件箱里有任务表尚未体现的操作 → 先补写任务表再对外可用；远端应用（`SyncTaskRepository` 远端写入口）在同一把写锁内合并，不产生发件箱操作。
- 关键数据转换点：`SaveAsync` 失败 → `ITodoStore.SaveFailed`（阶段/路径/异常/任务数/只读 JSON 快照）→ `App` 在 UI 线程弹 `SaveFailureDialog` → `TaskExportService` 原子导出。

- 代码锚点：`src/easyTodo.Core/Models/TodoTask.cs:TodoTask`、`src/easyTodo.Core/Abstractions/ITodoStore.cs:ITodoStore`、`src/easyTodo.Core/Storage/JsonFileStore.cs:JsonFileStore`、`src/easyTodo.Core/Storage/LoadConvergence.cs:IsFileUsable`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.Core/Models/TodoTask.cs` | 权威模型 | `TodoTask`、`ReminderRule`、`TaskKind` | 枚举存字符串；Id/Title/Note/ParentTaskId/StartAt/DueAt/Reminder/ReminderAt/Recurrence/Status/DeletedAt/UpdatedAt/DeviceId/Revision |
| `src/easyTodo.Core/Abstractions/ITodoStore.cs` | 存储接口 | `ITodoStore`、`IFullTaskStore.ReplaceAllAsync` | 权威全量写入口只给墓碑物理清理用 |
| `src/easyTodo.Core/Storage/JsonFileStore.cs` | 原子写 + 收敛加载 | `JsonFileStore` | 损坏备份、临时文件替换 |
| `src/easyTodo.Core/Storage/LoadConvergence.cs` | 收敛纯函数 | `IsFileUsable`、`ConvergeTasks`、`MigrateV1ToV2`、`SerializeFile` | 加载 / 保存 / 导出共用序列化 |
| `src/easyTodo.App/Infrastructure/Sync/SyncTaskRepository.cs` | 事务型存储 | `SyncTaskRepository`、`ReplaceAllAsync` | 发件箱、写锁、启动补写、升级登记 |
| `src/easyTodo.App/Services/TaskExportService.cs` | 导出快照 | `TaskExportService` | 先写目标目录临时文件再原子替换 |
| `src/easyTodo.App/Views/SaveFailureDialog.xaml` | 失败对话框 | `SaveFailureDialog` | 导出成功前禁用「关闭软件」 |
| `tests/easyTodo.Core.Tests/Storage/JsonFileStoreTests.cs` | 回归 | `JsonFileStoreTests` | 往返/原子写/坏文件/坏条目/迁移/失败阶段与快照隔离 |

## 4. 数据流 / 关键流程

1. 序列化格式：%APPDATA%\easyTodo\data\tasks.json，文件头 `{"schemaVersion":2,"tasks":[...]}`。
2. 加载：文件不可用 → 备份后按空库启动；条目不可用 → 丢弃并 warning；`schemaVersion < 2` → 逐条迁移。
3. 保存：写临时文件 → 原子替换；任一阶段异常 → 生成只读快照并广播 `SaveFailed`。
4. 保存失败不回滚内存修改，下一次成功保存会写入累计任务。

`StartAt` 是提醒基准，`DueAt` 是截止/落格，`ReminderAt` 是推导值（`ReminderCalculator`）。

## 5. 对外接口

- `ITodoStore`：`LoadAll()`（同步，供 UI 懒加载）、`LoadAllAsync`、`SaveAsync`；`IFullTaskStore.ReplaceAllAsync` 供墓碑物理清理。
- 同步：`ISyncOperationStore` 供客户端/主机读写待发操作与远端应用。
- 事件：`ITodoStore.SaveFailed`。

## 6. 配置与依赖

- 数据文件：%APPDATA%\easyTodo\data\tasks.json、sync-outbox.json。
- 第三方：无；序列化用 `System.Text.Json`。
- 升级 SQLite 时实现同一 `ITodoStore` 并换 DI 注册，不动上层。

## 7. 已知限制与注意事项

- UI 线程禁止对 `LoadAllAsync` 做 `GetResult`——同步等待会死锁，见 [UI 线程同步等待异步 IO 死锁](../../pitfalls/UI线程同步等待异步IO死锁.md)。
- 文件被另一实例占用的场景已由单实例互斥体消除；保存失败重试仍以用户操作为触发。
- 同步相关读写语义见 [局域网同步](../局域网同步/README.md)，本功能只管落盘与收敛。

## 8. 业务规则

- [INV-002](../../invariants.md) —— 所有配置/数据加载必须收敛：只丢弃、不抛错、逐条 warning。
- [INV-006](../../invariants.md) —— 删除一律墓碑，物理删除只有 `PruneTombstonesAsync` 一条例外路径。

## 9. 设计理由

- [保存失败显示原因并导出任务快照](../../decisions/保存失败显示原因并导出任务快照.md) —— 失败必须让用户看到阶段与异常，并能在退出前导出快照。

## 10. 已知坑点

- [UI 线程同步等待异步 IO 死锁](../../pitfalls/UI线程同步等待异步IO死锁.md) —— 有进程无窗口，因 continuation 排回被阻塞的 UI 线程。
