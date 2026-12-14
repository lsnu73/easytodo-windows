# 分步任务与父子关系

- 最后校验：2026-12-09
- 状态：已上线

## 1. 业务需求

- 使用角色：把一件大事拆成有先后顺序的小步骤的用户。
- 使用场景：画布拖线给待办加前置；列表纸推进步骤；详情纸时间线看整条链。
- 解决的问题：父子树只能表达「属于谁」，表达不了「先做哪个」；若列表把被挡步骤也列出来，用户会跳过前置直接做后置。
- 成功标准：前置未完成的后置任务在列表与当日纸隐藏，完成前置后自动出现；分步进度用行内「i/N」芯片表达；连同前置完成时一次落盘并回显。

两套独立的关系边：**父子树**（`ParentTaskId`）与**前置要求 DAG**（`PrerequisiteIds`）。

## 2. 入口与调用链

- 写树：`TodoService.SetParentAsync` / `DeleteAsync` → `TaskRelationValidator`（自引用/缺父/环/最大深度；删除级联墓碑并清理树外任务对删除集的前置引用）。
- 写前置：`TodoService.SetPrerequisitesAsync` / `CompleteWithPrerequisitesAsync` → `PrerequisiteGraph.ValidateSetPrerequisites`（禁自引用/重复/缺失与墓碑/环；不限同父、不限 Kind、顶层任务也可有前置）。
- 列表门控：`TaskListViewModel.Refresh` → `IsFront`（直接前置未完成 → 隐藏；已完成行调用方先放行）→ 未定时纸再经 `StepCurrentSelector.CollapseToCurrentSteps`。
- 删除范围：`MainWindow.OnDeleteClick`（重复任务先走 `RecurrenceDeleteDialog`）→ `TaskListViewModel.DependentCount` > 0 时 `StepDeleteDialog.Show` 三选 → `TaskListViewModel.DeleteAsync` → `TodoService.DeleteAsync`。
- 整批撤销：`MainWindow.MarkLastDeleted`（单条存 `_lastDeletedId`、整批存 `_lastDeletedIds`）→ `UndoAsync` → `TaskListViewModel.RestoreAsync(ids)` 逐条恢复后只提示一次「已恢复」。
- 画布连线：`CanvasViewModel.ConnectAsync`（增量追加前置）/ `DisconnectAsync`（树边 `SetParentAsync(null)`、前置边移除该条）——全局画布与画布背纸同一套。
- 关键分支：`Kind == Step` 且无前置 → 列表直接可见；`Kind == Link` 的叶子有父 → 画布链语义，仍被前置挡住。
- 关键数据转换点：`StepCurrentSelector.Current`（直接子步骤中首个「前置全完成且 Active」，全被挡回退首个 Active）供桌面组件、当日纸/日历、未定时列表共用。

- 代码锚点：`src/easyTodo.Core/Models/TodoTask.cs:TodoTask.PrerequisiteIds`、`src/easyTodo.Core/Relations/TaskRelationValidator.cs:ValidateSetParent`、`src/easyTodo.Core/Relations/PrerequisiteGraph.cs:ValidateSetPrerequisites`、`src/easyTodo.Core/Relations/StepCurrentSelector.cs:Current`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.Core/Models/TodoTask.cs` | 模型 | `TodoTask.PrerequisiteIds`、`TaskKind` | 前置列表随记录序列化与同步 |
| `src/easyTodo.Core/Relations/TaskRelationValidator.cs` | 树校验 | `ValidateSetParent`、`CascadeDescendants` | 单父 / 禁环 / 最大深度 |
| `src/easyTodo.Core/Relations/PrerequisiteGraph.cs` | 前置 DAG 纯函数 | `ValidateSetPrerequisites`、`TransitiveDependents`、`ConnectedComponent`、`LayerTopologicalOrder`、`TopologicalOrderChildren`、`HasBlockingPrerequisites` | 校验 / 闭包 / 分层 / 门控判定 |
| `src/easyTodo.Core/Relations/StepCurrentSelector.cs` | 当前步骤 | `Current`、`CollapseToCurrentSteps` | 桌面组件、当日纸/日历、未定时列表共用 |
| `src/easyTodo.Core/TodoService.cs` | 写路径 | `SetPrerequisitesAsync`、`CompleteWithPrerequisitesAsync`、`DeleteAsync` | includeDependents 收传递后置 + 各自树后代，返回根居首的墓碑集合 |
| `src/easyTodo.App/ViewModels/TaskListViewModel.cs` | 列表 | `IsFront`、Refresh、`DependentCount`、`DeleteAsync`、`RestoreAsync` | 门控、当前步骤折叠、`i/N` 序号、整批撤销 |
| `src/easyTodo.App/ViewModels/TaskItemViewModel.cs` | 行芯片 | `stepIndex`、`stepCount` | 「i/N」紧随「重复」芯片 |
| `src/easyTodo.App/ViewModels/DetailViewModel.cs` | 时间线 | `BuildStepTimeline`、`BuildDagTimeline`、`ApplyRailLayout` | 树形与 DAG 平铺两路 |
| `src/easyTodo.App/Views/StepDependencyDialog.xaml` | 前置三选 | `StepDependencyDialog` | 连同前置完成 / 仍要完成 / 取消 |
| `src/easyTodo.App/Views/StepDeleteDialog.xaml` | 删除范围 | `StepDeleteDialog` | 删除当前待办和后置待办 / 只删当前 / 取消 |
| `src/easyTodo.App/MainWindow.xaml.cs` | 路由与撤销 | `OnDeleteClick`、`MarkLastDeleted`、`UndoAsync` | 删除范围弹窗、单条与整批撤销 |

## 4. 数据流 / 关键流程

1. 前置边由画布拖线写入，多前置并存；写盘前 `ValidateSetPrerequisites` 拦自引用、重复、墓碑与环。
2. 列表 Refresh 用 `IsFront` 隐藏「父未完成或直接前置未完成」的行；未定时纸把父子 Step 组折叠成当前步骤，预览计数同口径。
3. 分步序号「i/N」有两族：父子树步骤用 `TopologicalOrderChildren`（前置就绪分层、层内 `UpdatedAt`）；画布前置链（成员全为顶层任务）用 `PrerequisiteGraph.ConnectedComponent` × `LayerTopologicalOrder` 展开序，与 DAG 时间线行序同源，链首也编 1/N。
4. 「等 N 项」= 直接前置 ∪ 父祖先链中的未完成数（不沿前置边传递）；「连同前置一起完成」的完成集合仍用传递闭包。
5. 删除：`DeleteAsync` 收集 `TransitiveDependents`（未删除，含已完成）→ 每个根补 `CascadeDescendants` → 统一墓碑并清理删除集外前置引用 → 返回墓碑集合供整批撤销。

时间顺序软约束：后置时间原则上晚于前置（无时间一侧不约束、未定时不校验）；详情保存与画布连线两个入口在写入前校验。

## 5. 对外接口

- 服务：`ITodoService.SetPrerequisitesAsync` / `CompleteWithPrerequisitesAsync` / `DeleteAsync`（返回墓碑集合）。
- 事件：`TasksChangedMessage`；画布 `ConnectRequested` / `DisconnectRequested`。
- HTTP / 定时任务：无。

## 6. 配置与依赖

- 空 —— 关系数据随任务记录走（tasks.json，见 [任务模型与存储](../任务模型与存储/README.md)），无环境变量与三方服务。

## 7. 已知限制与注意事项

- 前置要求只有画布拖线一个创建入口；不支持拖拽排序。
- 时间线同级次序 = 完成感知拓扑分层、层内 `UpdatedAt`，不是用户可拖拽排序。
- 图道只有一条副车道（同段多条分支共线），未做多车道/交叉避让。
- Chain 模式（画布链叶子）不画 rail、不做前置门控。
- `StepGraphView` 仅占位；能力由画布与画布背纸承载。
- 删除父任务级联删除子任务；已删除纸逐条恢复，只有列表删除后的底部撤销纸条支持整批恢复。
- 「加一个步骤」输入框与按钮已移除，新建父子步骤没有界面入口；新分步任务用画布前置链表达，历史父子树仍完整支持。
- 「等 N 项」含父祖先链：父未完成时其下所有步骤至少等 1 项。

## 8. 业务规则

- [INV-007](../../invariants.md) —— 父子关系是树：至多一个父、禁自引用、禁环，写路径全经 `TaskRelationValidator`。
- [INV-013](../../invariants.md) —— 前置未完成的后置任务不可做；前置边只由画布连线增删。
- [当日纸按当前步骤过滤](../../decisions/当日纸按当前步骤过滤.md) —— 当日纸与日历用 `IsFront` + 当前步骤折叠，不再全量展示。
- [未定时列表按当前步骤折叠分步任务](../../decisions/未定时列表按当前步骤折叠分步任务.md) —— 未定时纸父任务行替换为当前步骤。
- [分步时间顺序原则与冲突弹窗](../../decisions/分步时间顺序原则与冲突弹窗.md) —— 后置时间原则上晚于前置，冲突时弹三选而不是静默改。

## 9. 设计理由

- [ParentTaskId 拆分 TaskKind](decisions/ParentTaskId拆分TaskKind.md) —— 共用 `ParentTaskId` 会让分步步骤被前置过滤藏起来。
- [分步前置要求 DAG 与单父树分离](decisions/分步前置要求DAG与单父树分离.md) —— 前置表达顺序、树表达归属，两者不能合并成一种边。
- [画布连线改前置 DAG](../../decisions/画布连线改前置DAG.md) —— 画布连线改写 `PrerequisiteIds`，跨树成图。
- [删除失效的时间线右键前置菜单](../../decisions/删除失效的时间线右键前置菜单.md) —— 右键菜单入口失效，仅保留画布连线。

## 10. 已知坑点

- [同步回拉悬空前置导致列表刷新崩溃](../../pitfalls/同步回拉悬空前置导致列表刷新崩溃.md) —— 并发删除留下悬空前置，列表刷新映射回任务时抛异常。
