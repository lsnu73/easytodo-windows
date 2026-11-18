# 全局俯瞰：隐性依赖与模块拓扑

> 只记「改 A 要同步改 B，否则静默出错」的认知型依赖。技术栈/目录职责/分层见 [atlas/architecture.md](../atlas/architecture.md)。

### 任务变更广播链 `TasksChangedMessage`
- 职责：任务写盘后的唯一变更通知，五处消费方靠它保持一致
- 关键依赖：`TodoService`（发送方）→ `TaskListViewModel` / `SyncClientHostedService(IRecipient)` / `SyncTrigger` / `DesktopWidgetWindow`（消费方）
- 易错点：新增任务视图/消费方时必须注册 Messenger，否则静默不刷新；`DetailViewModel` 故意**不**整体重建（保输入焦点），只调 `RefreshCollections`——别"顺手"改成全量重建
- 代码索引：见 [atlas/features/任务服务与视图.md](../atlas/features/任务服务与视图.md)

### SyncOptions 注册归属
- 职责：同步运行时配置的唯一注册点在 `App.xaml.cs`；`AddTodoSyncServer/Client` 只消费工厂
- 关键依赖：`SettingsStore.Role` → `SyncOptions.Role` → `SyncServerHostedService` 是否启动 Kestrel
- 易错点：见 [pitfalls/2026-11-18-DI自引用注册导致启动卡死.md](pitfalls/2026-11-18-DI自引用注册导致启动卡死.md)
- 决策依据：见 [decisions/2026-11-18-托盘与WinForms混用.md](decisions/2026-11-18-托盘与WinForms混用.md)（同属 App 层混用决策）

### UseWindowsForms 混用（App 项目）
- 职责：托盘 NotifyIcon 用 WinForms 实现（csproj `<UseWindowsForms>`）
- 关键依赖：csproj `<Using Remove="System.Windows.Forms/System.Drawing" />` + `<Using Include="System.IO / System.Net.Http" />`（SDK 会移除它们，见 pitfalls）
- 易错点：App 层新增文件若缺 `System.IO`/`System.Net.Http` 是因为这条 csproj 补丁；去掉 UseWindowsForms 前必须先替换 TrayIconService 实现
- 代码索引：见 [atlas/features/提醒调度与托盘常驻.md](../atlas/features/提醒调度与托盘常驻.md)

### 分步任务的两种表达
- 职责：「步骤」= 带 `ParentTaskId` 的普通任务（树），而非内嵌列表
- 关键依赖：详情纸时间线（`DetailViewModel.RefreshCollections` 按父查子）↔ 画布连线（`CanvasViewModel.ConnectAsync` 写 `SetParentAsync`）——两者是同一数据的两种视图，改关系校验必须两边同时验证
- 易错点：AI 管线产出的 steps 也走 `AddAsync(parentId)`，保持一层；禁止引入嵌套 steps 模型
- 代码索引：见 [atlas/features/分步任务与父子关系.md](../atlas/features/分步任务与父子关系.md)、[atlas/features/画布视图.md](../atlas/features/画布视图.md)

### 提醒时间的三处联动
- 职责：`Reminder`（策略）→ `ReminderAt`（推导值）→ `reminder-state.json`（触发去重）
- 关键依赖：改策略/基准时间 → TodoService 重算 ReminderAt；Toast「延期」直接改 ReminderAt（一次性覆盖，不回写策略）
- 易错点：直接改 `StartAt/DueAt` 而不走 TodoService 会留下旧 ReminderAt；调度器只认 ReminderAt，不感知策略
- 代码索引：见 [atlas/features/提醒调度与托盘常驻.md](../atlas/features/提醒调度与托盘常驻.md)
