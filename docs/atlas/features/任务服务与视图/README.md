# 任务服务与视图

- 最后校验：2026-12-12
- 状态：已上线

## 1. 业务需求

- 使用角色：所有使用待办纸的用户。
- 使用场景：任意增删改、完成、跳过重复、切换今天/明天/近7天/未定时/已删除五类纸。
- 解决的问题：写路径分散会导致提醒不重算、同步漏传、视图不同步；五类纸若各自算查询，归类口径会漂移。
- 成功标准：所有写操作只经 `TodoService` 并广播变更；五类纸由同一套查询 + 同一套前台过滤得出；删除可连同传递后置并整批撤销。

## 2. 入口与调用链

- 入口：UI/ViewModel 调 `ITodoService`（`src/easyTodo.Core/Abstractions/ITodoService.cs`），实现为 `TodoService`。
- 写链：`AddAsync`（写标题/细节/截止 → 有 `DueAt` 即默认准时提醒 → 置顶插入 → 落盘 → 广播）→ `TasksChangedMessage`。
- 写链：`UpdateAsync`（mutate → `TaskRelationValidator` 父校验 → `ReminderCalculator` 重算 → 落盘 → 广播）。
- 写链：`CompleteAsync`（官方节假日预热 `EnsureRecurrenceYearAsync`，仅 WorkdaysOnly/HolidaysOnly 且该年无数据时拉 API → `RecurrenceCalculator.NextOccurrence` 滚动实例 → 落盘）。
- 写链：`SkipOccurrenceAsync` / `StopRecurrenceAsync`（重复删除三选的两个写入口，见 [重复任务删除三选语义映射](../../decisions/重复任务删除三选语义映射.md)）。
- 写链：`DeleteAsync` —— 默认墓碑当前任务及树后代；includeDependents 时先并入 `PrerequisiteGraph.TransitiveDependents`（未删除，含已完成），再对每个根补级联后代，清理删除集外前置引用，返回墓碑 id 集合（根任务排首位）。
- 查询链：`TaskListViewModel.Refresh` → `TodoService.Query(filter)`（Today/Tomorrow/Next7Days/Undated/Deleted/All 内存过滤）→ `IsFront` 前置门控 → 分步折叠 → 逾期分组 → 预览计数。
- 关键分支：父未完成或直接前置未完成 → 行隐藏（`Kind==Step` 的步骤同样生效）；已完成的行动不受该过滤。
- 关键数据转换点：`TasksDueOn`（日历点与当日纸）复算同日口径，重复任务按 `RecurrenceCalculator.OccursOn` 逐日虚拟展开，纯视图层不落库。

- 代码锚点：`src/easyTodo.Core/Abstractions/ITodoService.cs:ITodoService`、`src/easyTodo.Core/TodoService.cs:TodoService`、`src/easyTodo.Core/Scheduling/ReminderCalculator.cs:ReminderCalculator`、`src/easyTodo.Core/Scheduling/RecurrenceCalculator.cs:NextOccurrence`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.Core/Abstractions/ITodoService.cs` | 服务接口 | `ITodoService`、`TaskViewFilter` | `AddAsync` 收 title/dueAt/parentId/kind/note/ct；`DeleteAsync` 收 includeDependents 返墓碑集合 |
| `src/easyTodo.Core/TodoService.cs` | 写路径唯一入口 | `TodoService`、`DeleteAsync`、`PruneTombstonesAsync` | 串行写、内存缓存、同步兜底加载；只读暴露 `Calendar` |
| `src/easyTodo.Core/Scheduling/ReminderCalculator.cs` | 提醒推导 | `ReminderCalculator` | `ReminderAt = (StartAt ?? DueAt) − Offset` |
| `src/easyTodo.Core/Scheduling/RecurrenceCalculator.cs` | 重复规则 | `NextOccurrence`、`OccursOn` | 六种规则；400 天上限；月末/闰年自动收敛 |
| `src/easyTodo.Core/Scheduling/HolidayCalendar.cs` | 节假日日历 | `HolidayCalendar`、`ManualRefreshAsync`、`GetKind` | 落盘缓存 + 有效期判断 + 内置兜底 + 周末降级 |
| `src/easyTodo.Core/Scheduling/HolidayApiClient.cs` | 节假日 API | `HolidayApiClient` | 按年拉取、10 秒超时、三级降级 |
| `src/easyTodo.Core/Relations/TaskRelationValidator.cs` | 关系校验 | `TaskRelationValidator`、`CascadeDescendants` | 单父/禁环/级联推导 |
| `src/easyTodo.App/ViewModels/TaskListViewModel.cs` | 视图查询 | Refresh、`IsFront`、`TasksDueOn`、`DeleteAsync`、`RestoreAsync`、`ClearDeletedAsync` | 重复虚拟展开、当前步骤折叠、序号芯片、逾期分组、整批撤销 |
| `src/easyTodo.App/ViewModels/OverdueGroupPolicy.cs` | 逾期判定 | `Belongs` | 未删除、活动且展示时间早于当前 |
| `src/easyTodo.App/MainWindow.xaml.cs` | 删除范围与撤销 | `OnDeleteClick`、`MarkLastDeleted`、`UndoAsync` | 有传递后置时弹选择框；撤销一次恢复整批 |
| `tests/easyTodo.Core.Tests/TodoServiceTests.cs` | 回归 | TodoServiceTests | 写路径、广播、关系校验、保存失败内存保留、墓碑边界 |

## 4. 数据流 / 关键流程

1. 写操作串行进入 `TodoService`：先改内存 → 落盘（`SyncTaskRepository` → `JsonFileStore`）→ 成功后广播 `TasksChangedMessage`。
2. Refresh 从 `Query` 取候选，再按 `IsFront` 隐藏「父或直接前置未完成」的行，未定时纸再经 `StepCurrentSelector.CollapseToCurrentSteps` 折叠为当前步骤。
3. 今天/明天/近7天按「直接行 + 重复虚拟展开行」组成：活动重复任务用 `OccursOn` 逐日判定，同一任务可多行、各归发生日组，`TaskItemViewModel` 的 dueOverride 承载实例时间。
4. 时间显示统一取 `DateTimeOffset.LocalDateTime`；重复虚拟实例用 `TimeZoneInfo.Local.GetUtcOffset` 换算发生日。
5. 逾期：`OverdueGroupPolicy.Belongs` 判定后移入 `OverdueItems`，由主窗渲染成纸顶「逾期」组；时间芯片不再染红。
6. 已删除纸「清空已删除」→ `ClearDeletedAsync` → `PruneTombstonesAsync(TimeSpan.Zero)`（`DeletedAt <= cutoff`，当前时刻的墓碑也清除）。

## 5. 对外接口

- `ITodoService`：增删改、完成、跳过/终止重复、关系写入、`Query`、`PruneTombstonesAsync`。
- 事件：`WeakReferenceMessenger.Default` + `TasksChangedMessage`（`easyTodo.Core.Sync`）。
- 定时/外部：节假日 API 由 `HolidayApiClient` 按年拉取，失败走三级降级。

## 6. 配置与依赖

- 数据文件：tasks.json（见 [任务模型与存储](../任务模型与存储/README.md)）、节假日缓存 %APPDATA%\easyTodo\config\holidays-cache.json。
- 第三方：官方节假日 API（apisbo，按年）。
- 依赖：`PrerequisiteGraph`（前置 DAG 闭包）、`StepCurrentSelector`（当前步骤）。

## 7. 已知限制与注意事项

- 删除范围弹窗的「后置待办数」取 `TransitiveDependents`（含已完成）；只想删未完成后置时须改 Core 闭包口径，不要在 UI 侧过滤。
- 逾期按每次刷新重算，无秒级计时器：挂在纸上不动不会自动归入逾期组。
- 前置过滤仍在视图层 `TaskListViewModel.IsFront`，其他页面无法直接复用；新增视图应调用同一实现，不要重写判断。
- 未定时纸的当前步骤折叠同样在视图层，其他视图要同口径必须调 `StepCurrentSelector.CollapseToCurrentSteps`。
- 完成历史不追溯（滚动实例模型，v1.2 明确不做打卡日历）。
- `WorkdaysOnly`/`HolidaysOnly` 跨 400 天无命中时任务静默停止重复，用户看不到原因。

## 8. 业务规则

- [INV-001](../../invariants.md) —— 所有任务写操作必须经 `TodoService`，禁止绕过它读写 `ITodoStore`。
- [INV-006](../../invariants.md) —— 删除一律墓碑、级联后代、30 天内可恢复；撤销必须按 `DeleteAsync` 返回的集合整批恢复。
- [INV-007](../../invariants.md) —— 父子关系是树：每任务至多一个父、禁自环；写路径全经 `TaskRelationValidator`。
- [当日纸按当前步骤过滤](../../decisions/当日纸按当前步骤过滤.md) —— 当日纸与日历只显示分步组的当前步骤。
- [未定时列表按当前步骤折叠分步任务](../../decisions/未定时列表按当前步骤折叠分步任务.md) —— 未定时纸把父子 Step 组折叠成一行。

## 9. 设计理由

- [未定时纸与已完成按截止日归属](../../decisions/未定时纸与已完成按截止日归属.md) —— 已完成按截止日落格，未来日格不含已完成。
- [列表纸重复任务虚拟展开](decisions/列表纸重复任务虚拟展开.md) —— 重复任务在列表纸按发生日多行展示，纯视图层展开不落库。
- [清空已删除复用墓碑清理边界](../../decisions/清空已删除复用墓碑清理边界.md) —— 清空按钮复用墓碑清理，传 `TimeSpan.Zero` 才清得动。
- [删除分步待办连同后置与整批撤销](../../decisions/删除分步待办连同后置与整批撤销.md) —— 连同后置删除必须整批墓碑、整批撤销。
- [重复任务删除三选语义映射](../../decisions/重复任务删除三选语义映射.md) —— 删除/跳过本次/停止重复三选的语义边界。
- [节假日数据源 API 优先三级降级](../../decisions/节假日数据源API优先三级降级.md) —— API 优先，失败依次降级缓存、内置、周末判定。

## 10. 已知坑点

- [UI 线程同步等待异步 IO 死锁](../../pitfalls/UI线程同步等待异步IO死锁.md) —— 写路径与查询都经异步存储，UI 线程禁止同步等待。
- [同步回拉悬空前置导致列表刷新崩溃](../../pitfalls/同步回拉悬空前置导致列表刷新崩溃.md) —— 并发删除留下悬空前置，`PrereqComponent` 映射回任务时报错。
