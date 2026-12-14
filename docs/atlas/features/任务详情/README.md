# 任务详情

- 最后校验：2026-12-09
- 状态：已上线
- 代码锚点：`src/easyTodo.App/Views/DetailSheet.xaml.cs:ApplyMode`

## 1. 业务需求

- 使用角色：需要看细节、改时间、推进分步待办的用户。
- 使用场景：点列表纸/当日纸的任务行，从桌面右侧抽出 560×660 的作文纸；画布卡片点击直开字段形态。
- 解决的问题：任务信息与操作若只散在列表行里，改时间/提醒/重复要来回切纸；分步顺序若不可见，用户无法判断下一步做什么。
- 成功标准：时间/提醒/重复三格就地弹层即改即存；完成与删除有盖章式反馈且可撤销；分步时间线按前置 DAG 展示，当前可做与后置一眼可分。

## 2. 入口与调用链

- 入口：任务行点击（列表纸/当日纸同路由，`MainWindow.OnItemClick`，开/关均 `e.Handled`）→ `TaskListViewModel.OpenDetail`（`fieldsOnly` = 画布卡片点击直开字段形态）。
- 调用链：`Detail.PropertyChanged` → MainWindow.SyncDetailSheets（Mode 路由 + 双纸 DataContext 唯一分配点）→ `MainWindow.ApplyLayout` → `MainWindow.PlaceDetail`。
- 形态路由：有树子任务 → Timeline（树形）；无树关系但参与前置边 → Timeline（DAG 平铺 `DetailViewModel.BuildDagTimeline`）；Link 叶有父 → Chain；其余 → TaskFields。
- 视图链：`DetailSheet.OnDataContextChanged` → `DetailSheet.ApplyMode` → `HeadCompose` + `ComposeBody` + `FootCompose`（TaskFields/Step）或 `HeadClassic` + `ClassicBody`（Timeline/Chain）。
- 字段链：三格弹层 `OnTimeFieldClick` / `OnRemFieldClick` / `OnRepFieldClick` → `DetailViewModel.ScheduleSave`（500ms 防抖）→ 时间顺序校验 → `TodoService.UpdateAsync`。
- 动作链：`OnToggleDone` → `ApplyDoneStamp`；`OnDelete` → `EnterDeleted` → `DetailRequested(Delete)` 或重复任务的 `DeleteRecurring` → `MainWindow.OnDetailAction`（按 sender 区分 NodePaper / Back 栈根）。
- 关键分支：`MainWindow.OnDetailAction` 的 Delete → `DetailDeleteAsync`，DeleteRecurring → `DetailDeleteRecurringAsync`（三选），CompleteNode → `DetailCompleteNodeAsync`，FocusLeft → `CloseDetail`。
- 关键数据转换点：`DetailViewModel.ReloadExternalFields` 广播回读字段并差异赋值，防抖挂起时整段跳过，`_loading` 守卫防回写循环。

- 代码锚点：`src/easyTodo.App/Views/DetailSheet.xaml:ApplyMode`、`src/easyTodo.App/Views/PaperDateTimePicker.xaml:PaperDateTimePicker.Configure`、`src/easyTodo.App/Views/TimeConflictDialog.xaml:TimeConflictDialog`、`src/easyTodo.App/Views/RecurrenceDeleteDialog.xaml:RecurrenceDeleteDialog`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Views/DetailSheet.xaml` | 作文纸版面 | `ApplyMode`、`OnTimeFieldClick`、`ApplyDoneStamp`、`EnterDeleted` | 四形态切换、盖章动画、三格弹层、`RailCanvas` 图道 |
| `src/easyTodo.App/Views/PaperDateTimePicker.xaml` | 时间弹层 | `PaperDateTimePicker.Configure` | 纸面月历 + 24 小时/60 分钟表盘，选中即应用，无输入框 |
| `src/easyTodo.App/Views/TimeConflictDialog.xaml` | 时间顺序冲突 | `TimeConflictDialog` | 列冲突 + 取消（默认）/ 强制执行 |
| `src/easyTodo.App/Views/RecurrenceDeleteDialog.xaml` | 删除重复三选 | `RecurrenceDeleteDialog` | 跳过本次 / 停止重复 / 全部删除 / 取消 |
| `src/easyTodo.App/Views/StepDependencyDialog.xaml` | 前置未完成三选 | `StepDependencyDialog` | 无标题栏与外框、纸面渐变底、回显未完成前置数 |
| `src/easyTodo.App/ViewModels/DetailViewModel.cs` | 字段与时间线 | `ScheduleSave`、`BuildStepTimeline`、`BuildDagTimeline`、`ApplyRailLayout`、`ReloadExternalFields`、CollectTimeOrderConflicts | 500ms 防抖、回显属性、树形/DAG 两路节点集、图道列宽 |
| `src/easyTodo.Core/Relations/RailLayout.cs` | 图道布局纯函数 | `RailLayout.Layout` | 逐行贪心 + 交叉计分选优，超 3 车道返回 null 触发回退 |
| `src/easyTodo.App/MainWindow.xaml.cs` | 路由与级联 | SyncDetailSheets、`ApplyLayout`、`PlaceDetail`、`OnDetailAction` | 双纸路由、级联槽位、撤销联动、Esc 弹层优先 |
| `src/easyTodo.App/Infrastructure/ArtBrushes.cs` | 纸面笔刷 | `ComposeRuling`、`DashUnderline`、`Perforation` | 30px 横格、字段虚线、撕纸孔 |
| `src/easyTodo.App/ViewModels/TaskListViewModel.cs` | 路由入口 | `OpenDetail`、`OpenNodeDetail`、`DetailBack`、`CloseDetail` | `fieldsOnly` 直开字段形态 |

## 4. 数据流 / 关键流程

1. 行点击 → `OpenDetail` → SyncDetailSheets 依 Mode 决定形态与双纸分配（Back 栈根时 DetailPaper=根时间线、NodePaper=节点详情）。
2. 字段编辑：弹层选择即写 VM → 500ms 防抖 → 时间顺序校验（仅当本次改了截止时间，双向查直接前置/后置，无时间一侧不约束）→ `TodoService.UpdateAsync`。
3. 任务集广播 → `RefreshCollections` 重建时间线/步骤集合 + `ReloadExternalFields` 回读字段；集合重建后 `DetailSheet.OnVmPropertyChanged` 必须重挂 `TimelineList` / `StepsList` 的 ItemsSource，否则行容器停在旧集合。
4. 图道：`RailLayout.Layout`（行序 + `TimelineEdges` → 任务列 / 边车道）→ `DetailViewModel.ApplyRailLayout` 产出 `RailColumn` / `RailEdgeLanes` / RailGridWidth → `DetailSheet.RebuildRail` 逐边画完整路径；超 3 车道回退车道驱动画法。
5. 完成/删除：盖章动画在 Step 形态同样播放；删除为会话级盖章态，撤销后淡出并恢复编辑。

## 5. 对外接口

- 事件：`DetailRequested`（Delete / DeleteRecurring / CompleteNode / SwitchToCanvas / FocusLeft）、`TasksChangedMessage`。
- 依赖：`TodoService` 写路径（含 `SkipOccurrenceAsync` / `StopRecurrenceAsync` / `CompleteWithPrerequisitesAsync`）。
- HTTP / 定时任务：无。

## 6. 配置与依赖

- 空 —— 版面尺寸按窗口推导（`min(560, w*.93) × min(660, h*.84)`），无环境变量与三方服务。

## 7. 已知限制与注意事项

- 图道上限 3 条车道（列宽自适应加宽）；超限/无边回退车道驱动近似画法，交叉选优只覆盖 4 种共享策略，非全局最优。
- 跨树前置边不进图道，只在画布可见，见 [分步任务与父子关系](../分步任务与父子关系/README.md)。
- DAG 节点集是前置连通闭包整族（`PrerequisiteGraph.ConnectedComponent`）：已完成的前置不隐藏，点任一成员渲染整条链。
- 「加一个步骤」输入框已移除，新建父子步骤没有界面入口；新分步任务走画布前置链，历史父子树仍完整支持。
- 时间线/链形态仍是经典蓝头，未做作文纸化。
- 弹层内容宿于独立 HWND，但输入事件会被 WPF 拼回宿主树路由：外部点击自收必须放行弹层子树来源，否则一选日期弹层就消失。
- mob（窗口 <760）走 `DetailSheet.ApplyMob`：字号/缩进 44、装订线 28、打分位 (196,16)，级联降级为最右纸独占详情槽位。

## 8. 业务规则

- [INV-001](../../invariants.md) —— 写路径全部经 `TodoService`，详情纸不得自写存储。
- [INV-006](../../invariants.md) —— 删除为墓碑，撤销按墓碑集合整批恢复。
- [INV-013](../../invariants.md) —— 前置未完成的后置任务必须先完成前置（圆圈三选即该规则的交互出口）。
- [分步时间顺序原则与冲突弹窗](../../decisions/分步时间顺序原则与冲突弹窗.md) —— 后置时间原则上晚于前置，冲突时询问而不是静默改写。
- [分步时间线图道版式](../../decisions/分步时间线图道版式.md) —— 图道用圆圈 + 行号 + 肘形连接符，纸色透明底。
- [图道车道改线路驱动迁移NextTodo](../../decisions/图道车道改线路驱动迁移NextTodo.md) —— 同级分支必须并列可辨，故改用线路驱动。
- [双详情纸与画布背纸](../../decisions/双详情纸与画布背纸.md) —— 节点详情另开一张纸，不覆盖根时间线。
- [删除失效的时间线右键前置菜单](../../decisions/删除失效的时间线右键前置菜单.md) —— 前置关系只从画布连线改，右键菜单已删。

## 9. 设计理由

- [双详情纸与画布背纸](../../decisions/双详情纸与画布背纸.md) —— 单纸换 DataContext 会丢根时间线上下文，故选双纸。

## 10. 已知坑点

- [WPF 本地值压过样式触发器](pitfalls/WPF本地值压过样式触发器.md) —— 虚线圆圈始终不显示，因本地属性覆盖 Style Trigger。
- [图道列宽在行模板内父 Grid 取列定义越界](pitfalls/图道列宽在行模板内父Grid取列定义越界.md) —— 轨道线静默消失，异常被全局 handler 保活吞掉。
- [弹层内点击被容器级外部自收误关弹层](pitfalls/弹层内点击被容器级外部自收误关弹层.md) —— 一选日期弹层就关，需按 PopupRoot 放行。
- [集合重建后未重挂 ItemsSource 行容器停留旧渲染](pitfalls/集合重建后未重挂ItemsSource行容器停留旧渲染.md) —— 时间线里完成的圆圈不更新。
