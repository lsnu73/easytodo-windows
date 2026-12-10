# 全局俯瞰：隐性依赖与模块拓扑

> 只记「改 A 要同步改 B，否则静默出错」的认知型依赖。技术栈/目录职责/分层见 [atlas/architecture.md](../atlas/architecture.md)。

### 任务变更广播链 `TasksChangedMessage`
- 职责：任务写盘后的唯一变更通知，五处消费方靠它保持一致
- 关键依赖：`TodoService`（发送方）→ `TaskListViewModel` / `SyncClientHostedService(IRecipient)` / `SyncTrigger` / `DesktopWidgetWindow`（消费方）
- 易错点：新增任务视图/消费方时必须注册 Messenger，否则静默不刷新；`DetailViewModel` 故意**不**整体重建（保输入焦点），只调 `RefreshCollections` + `ReloadExternalFields`（2026-11-22 跨纸实时渲染：回读字段差异赋值，防抖挂起时整段跳过防冲字、_loading 守卫防回写循环——别"顺手"改成全量重建，也别去掉守卫，否则用户敲字会被广播冲掉/回读触发二次保存）；**集合重建后视图必须重挂 ItemsSource**（2026-11-22 新增）：`RefreshCollections` 每次广播都换新集合实例，`DetailSheet` 的 TimelineList/StepsList 是命令式挂载（非 XAML Binding），`OnVmPropertyChanged` 里漏重挂 = 行容器停留旧集合（时间线完成待办圆圈不更新而 rail 连线颜色是对的——连线读 VM 新数据、行渲染旧集合，见 [pitfalls/2026-11-22-集合重建后未重挂ItemsSource行容器停留旧渲染.md](pitfalls/2026-11-22-集合重建后未重挂ItemsSource行容器停留旧渲染.md)）
- 易错点（2026-11-21 新增）：广播是**同步**的——发送方调用栈内主窗就完成页身重建，刚换上的新元素要等一轮 dispatcher 才 Loaded；广播后立刻对页身新元素做 `TransformToVisual` 等坐标计算必抛“不共享共同的上级”（记下飞纸条崩溃实锤）。坐标类动画一律延迟 `DispatcherPriority.Loaded` 并判 `IsLoaded`，见 [pitfalls/2026-11-21-同步重建未Loaded元素TransformToVisual崩溃.md](pitfalls/2026-11-21-同步重建未Loaded元素TransformToVisual崩溃.md)。2026-11-28 中央添加输入区不再随列表重建，但添加后会关闭，飞纸条仍保留 Loaded 延迟与 IsLoaded 检查。
- 代码索引：见 [atlas/features/任务服务与视图.md](../atlas/features/任务服务与视图.md)

### 添加待办输入区与快捷键链
- 职责：列表纸不再常驻底部输入栏；空态提示与键盘分发共用 `HotkeyService.Actions` 的 `task.create`，中央输入区把标题/细节/时间/提醒/重复交给同一添加链路
- 关键依赖：`HotkeyService.Actions` → `MainWindow.OnPreviewKeyDown` → `TaskComposerOverlay` → `NewTaskDraft` → `TaskListViewModel.AddFromDraftAsync` → `TodoService.AddAsync(note)`；AI 拆解从同一 `NewTaskDraft` 取标题与细节
- 易错点：新增添加快捷键必须同步 Actions、主窗分发、HotkeyGroups 和空态提示，否则出现“能改绑但按了没反应”或提示键位与真实绑定不一致；空态键帽还必须在独立 42px 横线行内支持点击打开输入区；RootGrid 必须保持可聚焦，关闭输入区后焦点回到 RootGrid，否则非纸张区域按空格无效；时间选择器必须用 Popup 绑定 PlacementTarget，不能改用 ContextMenu（见 [pitfalls/2026-11-28-日期选择器使用ContextMenu导致位置错误.md](pitfalls/2026-11-28-日期选择器使用ContextMenu导致位置错误.md)）；标题超过 20 字时**不得在 `TextChanged` 或输入法组合处理栈内同步改写 `TextBox.Text` 或切换焦点**——第三方语音输入法一次提交整段文本会触发 WPF `TextStore` 的 `Invariant.FailFast` 直接退出进程（见 [pitfalls/2026-12-06-输入法批量提交触发WPF-FailFast闪退.md](pitfalls/2026-12-06-输入法批量提交触发WPF-FailFast闪退.md)、INV-025）
- 决策依据：见 [decisions/2026-11-28-添加待办使用中央输入区.md](decisions/2026-11-28-添加待办使用中央输入区.md)
- 代码索引：见 [atlas/features/添加待办.md](../atlas/features/添加待办.md)、[atlas/features/快捷键.md](../atlas/features/快捷键.md)

### 同步模块与界面适配链（easyTodo.Sync）
- 职责：全部同步协议、配对、发现、SSE、对账、防抖、LWW、游标与会话逻辑只存在于 `easyTodo.Sync`；App 只做设置映射、存储适配、变更/网络转发与界面展示（INV-024）
- 关键依赖：`SettingsStore`（Role / SyncDeviceId / SyncDeviceName / SyncStoreId / SyncHostUrl / SyncToken / SyncManualDisconnect）→ App.xaml.cs 的 `SyncOptions` 工厂 → `SyncServerHostedService` / `SyncClientHostedService` / `SyncDiscoveryService`；`SyncTaskRepository`（本地发件箱 + 任务表 + 写锁）→ `TodoStoreSyncAdapter`（`ISyncTaskStore` / `ISyncOperationStore`）；`TasksChangedMessage`（忽略 `FromSync`）→ `SyncClientBridge`（客户端 30 秒防抖上传发件箱；主机 30 秒防抖后消费发件箱）；`SyncStatus` → `TaskListViewModel.UpdateSyncStatus` → `SyncStatusText.Format` → `MainWindow.ApplySyncState`；设置页与托盘 → `SyncUiService`（含手动同步、设备改名、首次合并登记全部任务）→ 主机/客户端控制接口；主机 `_sse` 通道表 → `ConnectedDevices` → `SyncUiService.ConnectedDevices` → 设置页设备列表，`PairedDevicesChanged` 在配对/撤销/SSE 建立与断开时触发列表区域重建
- 易错点：协议字段命名固定——HTTP camelCase、UDP snake_case，手机端严格解析，改字段必须两端同步并补 `Protocol_json_uses_camel_case_field_names`；数据端点必须 fail-closed，Token 只存哈希并绑定设备，PIN/Token/证明不得进日志；记录级 LWW 可产生悬空前置，视图/画布/时间线消费闭包必须跳过缺失节点（见 [pitfalls/2026-12-02-同步回拉悬空前置导致列表刷新崩溃.md](pitfalls/2026-12-02-同步回拉悬空前置导致列表刷新崩溃.md)）；本地变更统一 30 秒防抖（`SyncProtocol.LocalChangeDebounceSeconds`），客户端上传发件箱、主机消费发件箱共用该窗口；手动同步、网络恢复、收到新 revision、首次连接不等防抖；禁止再用任务表与上次快照的差异推断待上传内容，已确认状态只能来自发件箱确认或主机操作日志（见 [pitfalls/2026-12-02-同步快照被当成已确认状态导致变更丢失.md](pitfalls/2026-12-02-同步快照被当成已确认状态导致变更丢失.md)）；本地保存、远端应用、主机 `/sync` 与发件箱消费必须共用任务写锁，整表无锁写回会覆盖同步期间编辑（见 [pitfalls/2026-12-02-同步整表写回与本地编辑并发覆盖.md](pitfalls/2026-12-02-同步整表写回与本地编辑并发覆盖.md)）；同步应用后的界面刷新必须带 `FromSync` 标记，否则出现回声；30 秒防抖与客户端主动 SSE 不得恢复反向 notify 或 58081 监听；同步写盘绕过了 TodoService 缓存，必须经适配器刷新缓存，否则本地后续写会覆盖同步结果；同步状态只按真实会话阶段显示（INV-021），不得用本地保存伪造成功；芯片文案只由 `SyncStatus` 回调经 `SyncStatusText.Format` 生成，任务变化广播不得把“上次同步”重置为“等待同步”（见 [pitfalls/2026-12-03-任务变化广播重置同步芯片文案.md](pitfalls/2026-12-03-任务变化广播重置同步芯片文案.md)）；设置页「已连接设备」以主机 `_sse` 活跃通道为准，不是 `sync-devices.json` 的全量配对记录——断开后设备从列表消失但 Token 保留，重连恢复；新增/移除连接路径必须触发 `PairedDevicesChanged`，否则设置页停留在旧列表；离线设备无法在设置页撤销；角色切换与端口配置修改后需重启应用才生效
- 决策依据：见 [decisions/2026-12-02-同步改为发件箱与操作日志.md](decisions/2026-12-02-同步改为发件箱与操作日志.md)、[decisions/2026-12-02-局域网同步v2桌面端落地.md](decisions/2026-12-02-局域网同步v2桌面端落地.md)、[decisions/2026-11-30-同步能力集中于单一模块.md](decisions/2026-11-30-同步能力集中于单一模块.md)、[decisions/2026-11-28-同步状态只报告真实会话.md](decisions/2026-11-28-同步状态只报告真实会话.md)
- 代码索引：见 [atlas/features/局域网同步.md](../atlas/features/局域网同步.md)、[atlas/features/设置资料卷.md](../atlas/features/设置资料卷.md)

### UseWindowsForms 混用（App 项目）
- 职责：托盘 NotifyIcon 用 WinForms 实现（csproj `<UseWindowsForms>`）
- 关键依赖：csproj `<Using Remove="System.Windows.Forms/System.Drawing" />` + `<Using Include="System.IO / System.Net.Http" />`（SDK 会移除它们，见 pitfalls）
- 易错点：App 层新增文件若缺 `System.IO`/`System.Net.Http` 是因为这条 csproj 补丁；去掉 UseWindowsForms 前必须先替换 TrayIconService 实现
- 代码索引：见 [atlas/features/提醒调度与托盘常驻.md](../atlas/features/提醒调度与托盘常驻.md)

### 分步任务的三种表达
- 职责：「步骤」= 带 `ParentTaskId` 的普通任务（树），而非内嵌列表；2026-11-21 起新建关系走前置边（连线写 PrerequisiteIds，树边只读展示历史链）——**新分步任务的主形态=画布前置链**，新建父子步骤已无 UI 入口（「加一个步骤」2026-11-22 移除，AddStep 写路径保留）
- 关键依赖：详情纸时间线（`DetailViewModel.RefreshCollections` 按父查子，递归整棵子树）↔ 画布连线（`CanvasViewModel.ConnectAsync` 写 `SetPrerequisitesAsync` 前置边，树边只读——勿再改回 SetParentAsync）↔ 画布背纸（`ChainCanvasSheet` 子树投影 + 手动放置 _extraIds，连线经 MainWindow 路由回同一 CanvasViewModel）——三者是同一数据的三种视图，改关系校验必须三边同时验证；画布放置带出家族也跨两图（`CanvasViewModel.StepFamilyIds` = 父子树 ∪ 前置链双向 BFS，2026-11-22 决策）
- 易错点：AI 管线产出的 steps 也走 `AddAsync(parentId)`，保持一层；禁止引入嵌套 steps 模型；未定时列表的当前步骤折叠同样只认 Core `StepCurrentSelector`——`CollapseToCurrentSteps` 负责父任务行替换与后续步骤隐藏，预览计数必须同口径，不要在视图层另写一套当前步骤判断（决策见 [decisions/2026-12-06-未定时列表按当前步骤折叠分步任务.md](decisions/2026-12-06-未定时列表按当前步骤折叠分步任务.md)）
- 决策依据：见 [decisions/2026-12-06-未定时列表按当前步骤折叠分步任务.md](decisions/2026-12-06-未定时列表按当前步骤折叠分步任务.md)、[decisions/2026-11-27-当日纸按当前步骤过滤.md](decisions/2026-11-27-当日纸按当前步骤过滤.md)
- 代码索引：见 [atlas/features/分步任务与父子关系.md](../atlas/features/分步任务与父子关系.md)、[atlas/features/画布视图.md](../atlas/features/画布视图.md)

### 详情纸 DataContext 统一路由
- 职责：主窗有两张 DetailSheet（DetailPaper/NodePaper），谁显示哪个 DetailViewModel 只由 `MainWindow.SyncDetailSheets` 决定
- 关键依赖：`TaskListViewModel.Detail` PropertyChanged → `SyncDetailSheets`（Back 栈根 ShowTimeline 且当前≠根 → 双纸）→ `ApplyLayout`；`ChainCanvasPaper.SetData` 必须在 `SyncDetailSheets` 与 `RefreshAllSheets` 两处都刷新
- 易错点：在别处手工给 `DetailPaper.DataContext` 赋值会静默破坏双纸路由（本次已清除全部散落赋值）；Esc/撤销要同时处理两张纸的弹层与删除盖章态；`DetailViewModel` 订阅 TasksChangedMessage（?22 起已解决：RefreshCollections + ReloadExternalFields，2026-11-22 起行容器随 OnVmPropertyChanged 重挂 ItemsSource），连线改父子/他纸完成后时间线即时刷新，勿再按「需重开详情」的旧认知排查
- 决策依据：见 [decisions/2026-11-18-双详情纸与画布背纸.md](decisions/2026-11-18-双详情纸与画布背纸.md)
- 代码索引：见 [atlas/features/任务详情.md](../atlas/features/任务详情.md)

### 全局动画时长真源 `PaperMotion`
- 职责：`StandardDuration` 保持 300ms 完全档基准，`CurrentDuration` 按关闭/极速/完全返回 0/150ms/300ms，`Scale` 供其他全局动画使用
- 关键依赖：`MainWindow.AnimationMode` → `PaperMotion.Speed` → `CurrentDuration/Scale` → 纸张、设置、详情、提醒、组件等所有动画入口；`FoldDurMs` 与 `FoldSettleMs` 必须从 `CurrentDuration` 派生
- 易错点：在单个入口重新写 `TimeSpan.FromMilliseconds(...)` 会造成速度漂移；关闭档必须直接设置最终状态，不能只把时长设为 0；设置卷开合不得加 stagger；修改任一动画入口时同步检查 `DetailSheet`、`ReminderPopupWindow`、`DesktopWidgetWindow`，它们曾遗漏三档适配
- 决策依据：见 [decisions/2026-11-28-全局动画三档时长.md](decisions/2026-11-28-全局动画三档时长.md)
- 代码索引：见 [atlas/features/纸堆主界面.md](../atlas/features/纸堆主界面.md)、[atlas/features/设置资料卷.md](../atlas/features/设置资料卷.md)、[atlas/features/画布视图.md](../atlas/features/画布视图.md)

### 画布展开态复位点
- 职责：`_canvasExpanded/_chainExpanded`（+ 对应 `_folding` 守卫）决定画布页/背纸是否占满窗口；标志为 true 时 ApplyLayout 走展开分支
- 关键依赖：复位点共四处——切页（`ViewSwitched` 处理器）、关详情/切页静默隐藏（`HideDetailSilently`）、换根任务（`SyncDetailSheets` 根变化分支）、折叠动画完成（`Finish*FoldAsync`）；新增任何「离开当前画布语境」的路径都必须同步复位；前三处同时清掉在飞的折叠快照幽灵（`ReleaseFoldGhost`）
- 易错点：漏复位会留下盖住全窗的幽灵纸（z60 高于详情纸），漏清快照则留下"纸已收、快照还在收拢"的悬空画面（快照在 FlyLayer z68，压住一切纸）；折叠期（`_folding`）ApplyLayout 跳过该纸，别在守卫期内手工改它的位姿/尺寸——但快照方案下真纸在折叠首帧就已落回基础尺寸，守卫期内它不动是预期而非 bug；背纸展开时画板内点击经 `IsBoardSource` 排除，改背纸版面结构时要同步该判别；折叠收尾的尺寸恢复与缩放归一必须同帧，见 [pitfalls/2026-11-18-折叠收尾视觉凹陷.md](pitfalls/2026-11-18-折叠收尾视觉凹陷.md)；折叠时长 `FoldDurMs` 与收尾余量 `FoldSettleMs` 必须成对改（余量 < 时长 → 动画未播完就落位），见 [pitfalls/2026-11-22-折叠裁切致内容静止后瞬移.md](pitfalls/2026-11-22-折叠裁切致内容静止后瞬移.md)
- 决策依据：见 [decisions/2026-11-18-画布展开用改尺寸而非缩放.md](decisions/2026-11-18-画布展开用改尺寸而非缩放.md)
- 代码索引：见 [atlas/features/画布视图.md](../atlas/features/画布视图.md)

### 任务保存失败通知链 `ITodoStore.SaveFailed`
- 职责：任务数据写盘失败时，把故障时的完整内存快照交给应用处理，避免同步直接写盘漏掉提示
- 关键依赖：`JsonFileStore.SaveAsync`（事件源）→ `App.OnStartup` 订阅 → `ShowSaveFailure` → `SaveFailureDialog` → `TaskExportService`
- 易错点：事件必须携带失败阶段、路径、原始异常和序列化后的只读快照；不能在点击导出时重新读取实时任务，否则后续修改会污染故障现场。保存失败不回滚内存、不发 `TasksChangedMessage`；下一次成功保存会写入累计任务。导出成功前禁用关闭按钮，取消导出或导出失败不得退出
- 代码索引：见 [atlas/features/任务模型与存储.md](../atlas/features/任务模型与存储.md)

### 当日纸与级联布局的复位点
- 职责：`TaskListViewModel.DayDate` 是当日纸唯一开关；右侧纸总数 `paperCount`（当日+详情+节点）驱动级联槽位与中央纸左移档位
- 关键依赖：`SwitchView` 清 DayDate（切页唯一清空点）→ `SyncDaySheet` 填/清行 → `ApplyLayout`；`HideDetailSilently` 必须把 DayPaper 一并放关闭位；`RefreshAllSheets` 必须 FillDayPaper（任务变更广播后当日行否则静默过期）；当日行复用 `BuildItemRow`——改行构建器会同时影响列表纸与当日纸
- 易错点：新增右侧纸种类要同步五处：paperCount、cascade 槽位表、mob 降级优先级、Esc 收回顺序、HideDetailSilently；漏一处会留下幽灵纸或收不回的纸；**还要注册级联关闭隧道兜底并补 ClickRoutesItself 识别**（INV-010，见 [pitfalls/2026-11-19-纸身ScrollViewer吞冒泡事件级联只在头部生效.md](pitfalls/2026-11-19-纸身ScrollViewer吞冒泡事件级联只在头部生效.md)）；当日纸/日历任务点共用 `TasksDueOn`，活动任务必须复用 `IsFront`，父子 Step 组必须折叠为当前步骤，改过滤规则时两处会同时变化（决策见 [decisions/2026-11-27-当日纸按当前步骤过滤.md](decisions/2026-11-27-当日纸按当前步骤过滤.md)）
- 级联左侧导航：`UpdateLeftTargets` 统一计算当日纸、根详情纸、画布背纸、节点详情纸的左侧目标；节点纸走返回栈，其余纸用 `CloseDetail`/`CloseDay`。mob 只显示一张右侧纸，`chainMode` 下必须读取 `_chainCanvasFront` 选择详情或画布；resize 不能复位该标志，否则全屏切画布后收窄会跳回时间线
- 决策依据：见 [decisions/2026-11-18-多纸级联槽位与当日纸.md](decisions/2026-11-18-多纸级联槽位与当日纸.md)、[decisions/2026-11-27-级联左侧导航与窄窗画布保留.md](decisions/2026-11-27-级联左侧导航与窄窗画布保留.md)
- 代码索引：见 [atlas/features/日历视图.md](../atlas/features/日历视图.md)、[atlas/features/纸堆主界面.md](../atlas/features/纸堆主界面.md)

### 纸面轮廓与烘焙阴影的同形依赖
- 职责：纸的视觉轮廓 = 纸面 Geometry 与烘焙阴影白底的并集——两者必须同一冻结 Geometry，否则阴影白底把内凹波浪填平（INV-008）
- 关键依赖：`RebuildPaperShape`（SheetView/DaySheet 各一份）→ `PaperBorder.Data` + 内容/噪点/暗角 Clip + `_paperGeo` → `PaperShadowUpdater.Update` → `UpdateShadow` → `ArtBrushes.PaperShadow(w,h,variant,shape)`；主窗 resize 先合并布局并强制无动画，纸张尺寸变化再进入 120ms 阴影防抖
- 易错点：新增纸面或改轮廓生成时漏传 shape 会静默复现直边症状（见 [pitfalls/2026-11-18-烘焙阴影白底填平波浪纸缘.md](pitfalls/2026-11-18-烘焙阴影白底填平波浪纸缘.md)）；台历/白板态刻意传 null 走圆角矩形；三态切换（SetCalendarMode/SetWhiteboardMode）必须触发 RebuildPaperShape 重选几何；不要在纸张 `SizeChanged` 中同步重烘阴影，也不要在主窗 resize 布局中挂动画缓存，否则连续缩放会卡顿，见 [pitfalls/2026-11-28-窗口缩放同步重烘阴影并重启动画缓存.md](pitfalls/2026-11-28-窗口缩放同步重烘阴影并重启动画缓存.md)
- 决策依据：见 [decisions/2026-11-18-纸壳三态手裁台历白板.md](decisions/2026-11-18-纸壳三态手裁台历白板.md)
- 代码索引：见 [atlas/features/纸堆主界面.md](../atlas/features/纸堆主界面.md)

### 提醒时间的三处联动
- 职责：`Reminder`（策略）→ `ReminderAt`（推导值）→ `reminder-state.json`（触发去重）
- 关键依赖：改策略/基准时间 → TodoService 重算 ReminderAt；延期 → `TodoService.SnoozeReminderAsync` 直接增加当前 ReminderAt（不回写策略）；ReminderDue（运行中到期）→ ReminderPopupWindow；ReminderMissed（启动补偿）与 ReminderDismissed（弹窗未处理关闭）→ NotificationService 写“待办到期”；TaskOverdue/ScanFailed → NotificationService 写本地历史；通知中心信纸的延期按钮也走同一 SnoozeAsync
- 易错点：直接改 `StartAt/DueAt` 而不走 TodoService 会留下旧 ReminderAt；调度器只认 ReminderAt，不感知策略；延期不得改用 `UpdateAsync`，否则重算会覆盖延期值（INV-022）；**启动补偿只写通知中心、运行中扫描才弹窗**（2026-12-02 新增：启动补偿回溯 7 天，运行期仍按 24h 防骚扰；两条路径不能共用同一个事件，否则应用重开后旧提醒会重新弹窗）；未处理关闭必须由弹窗触发 `ReminderDismissed`，完成/延期不得触发；**弹窗入场动画必须在 Show() 之后 Begin 且不得依赖透明度淡入**（2026-11-22 新增：Show 前 Begin 时钟停走卡半途——右花边被窗口缘裁掉；淡入起步叠加旧失焦即收 = 弹窗整条不可见，见 [pitfalls/2026-11-22-弹窗动画时钟停走致不可见或裁切.md](pitfalls/2026-11-22-弹窗动画时钟停走致不可见或裁切.md)）；新提醒触发点必须走 `ReminderPopupWindow.AddRange` 入队（含 Id 去重），绕过它会重复弹同一提醒；版式与交互定稿见 [decisions/2026-11-22-提醒通知改航空信封版式与交互定稿.md](decisions/2026-11-22-提醒通知改航空信封版式与交互定稿.md)（2026-11-28 修订为无斜纹、正式类型、放大字号与三档动画；2026-12-02 移除托盘测试入口）；**音效只在 ShowNext 实际弹出队首时播放一次**，AddRange 只入队，排队提醒不提前响，重复 Id 不发声
- 决策依据：见 [decisions/2026-11-29-提醒延期使用专用写入口.md](decisions/2026-11-29-提醒延期使用专用写入口.md)
- 代码索引：见 [atlas/features/提醒调度与托盘常驻.md](../atlas/features/提醒调度与托盘常驻.md)、[atlas/features/通知中心.md](../atlas/features/通知中心.md)

### 通知来源、存储与弹出策略
- 职责：把逾期、系统错误、AI 配置错误、扫描异常和里程碑写入本地通知中心；待办到期由桌面弹窗优先，未处理关闭或应用未运行才补写通知中心
- 关键依赖：`ReminderScheduler` / `AiTaskGenerator` / `App` 全局异常 → `NotificationService.Publish` → `MainWindow.OnNotificationPublished` → 标题栏角标、按钮下队列或桌面提醒；`ReminderDue` → `ReminderPopupWindow`，`ReminderMissed` / `ReminderDismissed` → `App.PublishDueNotification`；`SettingsStore.NotificationsShowImmediately` 只决定普通通知直接显示还是静默；通知中心信纸动作 → `MainWindow.ExecuteNotificationAction/ExecuteNotificationAdditionalAction` → 任务、设置、提醒扫描、延期或日志；`Publish` 发布待办逾期 → 删除同任务待办到期；完成任务 → `NotificationService.DeleteTaskReminders` → 删除该任务到期与逾期，通知中心 `UpdateReadStates` 在记录消失时重建
- 易错点：通知不得进入同步协议；启动补偿扫描必须在 Host 启动前订阅，否则先写去重状态再订阅会丢通知；到期提醒的运行中扫描与启动补偿必须走不同事件，启动补偿只写通知中心且最多回溯 7 天；补写记录由来源键去重，完成/延期不得触发补写；扫描失败按日期去重，避免每 45 秒重复入库；**通知记录按任务收敛（2026-12-08）**：发布逾期时必须删除同任务待办到期（否则用户关闭准时提醒后同时看到两封），完成任务时必须经 `DeleteTaskReminders` 删除两类记录，通知中心发现当前卡片的记录不在列表时要重建；完成动作必须按 `NotificationActionOrigin` 区分——Toast 来源不得打开通知中心，Center/Letter 来源不得关闭通知中心，漏判任何一侧都会让用户多点一次窗口或丢失处理现场；堆叠步进为 55px，展开卡片占 224px 且下一封紧接其下（2026-12-02 起移除 55px 间距），末卡必须额外保留完整高度，短列表必须顶对齐；悬停按真实指针移动 + 目标布局基准值解析，不能依赖信封级 `MouseEnter`：WPF 布局变化会自动重新命中并补发进入/离开，动画中间位置（152px 卡片重叠、55px 步进）会把指针算到更靠下的信封；点击信封只请求独立信纸窗口，通知 `Popup` 保持打开，主窗负责先左移弹窗再按弹窗右缘定位信纸；应用失活时通知弹窗与信纸窗口必须同时关闭，窗口焦点交接的 500ms 内不得误关；打开信纸标记已读，未读筛选下会重建列表；直接显示时标记已读，静默时保持未读；信纸动画完成后必须释放布局时钟（INV-023）。系统错误通知必须携带异常全文（`Publish(..., detail:)`），信封摘要取 `BuildErrorSummary` 首行、副标题放说明文字，复制报错走附加动作 `CopyErrorInfo`；弹窗卡片与通知中心卡片同源，但弹窗必须同时订阅主动作、附加动作与关闭，只订主动作会让弹窗上的次按钮点了没反应（2026-12-02 修复）；点击弹窗卡片本体打开通知中心，不直接执行动作
- 决策依据：见 [decisions/2026-11-28-通知中心本地保留与堆叠交互.md](decisions/2026-11-28-通知中心本地保留与堆叠交互.md)、[decisions/2026-11-29-通知中心与信纸使用独立窗口.md](decisions/2026-11-29-通知中心与信纸使用独立窗口.md)、[decisions/2026-12-02-待办到期提醒先弹窗后补写通知中心.md](decisions/2026-12-02-待办到期提醒先弹窗后补写通知中心.md)、[decisions/2026-12-08-通知记录按任务收敛.md](decisions/2026-12-08-通知记录按任务收敛.md)
- 代码索引：见 [atlas/features/通知中心.md](../atlas/features/通知中心.md)、[atlas/features/提醒调度与托盘常驻.md](../atlas/features/提醒调度与托盘常驻.md)

### 托盘菜单与重启
- 职责：托盘菜单只保留显示主窗 / 配对码（仅主机）/ 关闭软件 / 重启软件；配对码菜单动态显示“配对码 123456”，点击弹窗不带括号说明
- 关键依赖：`TrayIconService.Initialize` ← `App.ShowMainWindow` / `SyncUiService.PairingCode` / `App.RestartApp` / `App.RequestExit`；`RestartApp` → `Process.Start(当前进程, --restart)` → `App.OnStartup` 在已有实例时 `WaitOne(10s)` → 旧实例 `OnExit` 释放单实例锁；关闭必须走 `RequestExit`，不能直接 `Application.Shutdown`（`MainWindow.OnClosing` 会取消并隐藏）；`RequestExit` 必须携带 `ExitReason`，供退出日志使用
- 易错点：重启不能先释放互斥量再启动新实例，必须让新实例等待旧实例释放；`Environment.ProcessPath` 指向 dotnet 时要带入口程序集路径；配对码文本在菜单 `Opening` 时刷新，重新加回括号说明会与用户口径不一致；测试提醒、测试通知、重新生成配对码和撤销全部设备只保留在设置资料卷同步页，不要重新加回托盘
- 决策依据：见 [decisions/2026-12-02-托盘菜单精简与重启实现.md](decisions/2026-12-02-托盘菜单精简与重启实现.md)
- 代码索引：见 [atlas/features/提醒调度与托盘常驻.md](../atlas/features/提醒调度与托盘常驻.md)、[atlas/features/局域网同步.md](../atlas/features/局域网同步.md)

### 运行日志与异常退出恢复
- 职责：托管异常由 `DispatcherUnhandledException` / `AppDomain.UnhandledException` / `TaskScheduler.UnobservedTaskException` / `FirstChanceException` 记录；`Environment.FailFast` 与原生崩溃无法捕获，由会话标记在下次启动时发现并导入 Windows 事件日志
- 关键依赖：`CrashLogRecovery.BeginSession` 在单实例检查通过后写 `%APPDATA%\easyTodo\logs\session.open` 并检查上次标记；`EndSession` 由 `OnExit`、`OnSessionEnding` 与更新重启调用；`ExitReason` 由 `RequestExit` 写入并出现在 `OnExit` 日志；`EventLogReader` 读取 `.NET Runtime` / `Application Error` 中时间范围内的 easyTodo 事件
- 易错点：不能假设 `OnExit` 一定执行——FailFast/强杀/断电时不会；不能只依赖托管异常事件来证明「应用没有崩溃」；更新器直接结束进程前必须清理会话标记，否则下次启动误报；关机/注销也属于正常结束；导入系统事件日志只取标记时间之后的事件，并按来源去重；日志仍不得记录任务标题、PIN、Token
- 决策依据：见 [decisions/2026-12-06-异常退出检测与系统崩溃记录导入.md](decisions/2026-12-06-异常退出检测与系统崩溃记录导入.md)、[decisions/2026-11-27-统一使用Serilog按天保留30天日志.md](decisions/2026-11-27-统一使用Serilog按天保留30天日志.md)
- 代码索引：见 [atlas/features/运行日志.md](../atlas/features/运行日志.md)

### 节假日日历单例共享 `HolidayCalendar`
- 职责：法定节假日/调休数据（官方 API 按年拉取 + 内置兜底）是三处消费的同一份事实：重复推进（CompleteAsync/Skip 的 WorkdaysOnly/HolidaysOnly）、重复任务未来虚拟展开（日历/当日纸 `TasksDueOn` + 今天/明天/近7天列表纸 `TaskListViewModel.Refresh`，2026-11-22 起双消费 → OccursOn）、台历假/班角标（BuildCalendarBody → GetKind）
- 关键依赖：DI 单例（App.xaml.cs 工厂：用户 holidays.json 优先，否则 Builtin）→ `TodoService.Calendar`（只读暴露）与 `MainWindow._holidays` 必须是**同一个实例**——API 拉取结果写入实例内部字典，单例才能一侧拉取双侧生效
- 易错点：新消费方自己 `new HolidayCalendar()` 会拿到一份永远缺 API 数据的静态副本（内置年份看起来"正常"更难发现）；写路径预热（EnsureRecurrenceYearAsync）只在该年完全无兜底数据时拉 API——别"顺手"改成每次都拉，离线时每次完成都白等 10 秒超时；**列表展开与日历展开必须同源 OccursOn**（2026-11-22 新增：Refresh 的直接行/展开行互斥靠「OccursOn 只认发生日 > 记录日」保证，复制一份本地判定迟早漂移；新增日视图消费 OccursOn 时预览计数要同口径计入展开实例——决策见 [decisions/2026-11-22-列表纸重复任务虚拟展开.md](decisions/2026-11-22-列表纸重复任务虚拟展开.md)）；数据源决策见 [decisions/2026-11-20-节假日数据源API优先三级降级.md](decisions/2026-11-20-节假日数据源API优先三级降级.md)
- 代码索引：见 [atlas/features/任务服务与视图.md](../atlas/features/任务服务与视图.md)、[atlas/features/日历视图.md](../atlas/features/日历视图.md)

### 桌面组件可见性与任务范围链 `WidgetVisibilityService → ForegroundWatcher → DesktopZOrderService → DesktopWidgetWindow`
- 职责：`WidgetEnabled` 决定组件是否运行；`WidgetShowInOtherApps` 决定所有应用前台都显示还是只在桌面显示；`WidgetPinned` 只控制置顶；组件列表只显示今天到期的活动任务；按 Win+D 显示桌面期间组件保持可见（2026-12-10 起）
- 关键依赖：`SettingsViewModel.SaveWidget` → `SettingsStore` → `WidgetVisibilityService.Refresh`；关闭时停止窗口、对账轮询与 `ForegroundWatcher`，并注销窗口注册、退订系统事件，重新启用时重建；仅桌面模式继续使用前台类名判定与 2 秒隐藏去抖；显示桌面状态来自 `DesktopZOrderService`（初始化 → 注册窗口句柄 → 挂桌面状态回调）；可见性、延迟隐藏与抬升三个判定收敛在 `WidgetVisibilityPolicy` 纯函数；显示设置变更、系统设置变更与电源事件触发当拍抬升并置下一拍对账补抬；任务范围由 `WidgetTaskFilter.TodayCandidates` 唯一决定（未删除 + Active + 到期日=今天），`DesktopWidgetWindow.RefreshTasks` 的行列表与胶囊计数共用该结果
- 易错点：旧 `WidgetHideWhenOtherAppActive` 与 `WidgetPinned` 的组合迁移到 `WidgetShowInOtherApps`，新字段存在时不得再读旧字段；不要把图钉重新改成“覆盖可见性常显”。组件任务范围不要恢复“未定时也显示”；需要改变时先修订决策与 `WidgetTaskFilter`，再同步桌面组件文档与测试。判定坐标必须 WinForms 物理像素 ↔ WPF DIP 显式换算，见 [pitfalls/2026-11-21-桌面组件胶囊飞出屏幕与拖拽半速晃动.md](pitfalls/2026-11-21-桌面组件胶囊飞出屏幕与拖拽半速晃动.md)
- 易错点（2026-12-10 显示桌面）：**传给原生侧的桌面状态回调委托必须由服务实例长期持有**——原生侧只存函数地址，托管对象被回收后回调会跳到已释放内存并直接终止进程；**必须在有消息循环的线程调用**（库在调用线程创建隐藏窗口并靠该线程的消息循环轮询桌面状态）；**库在非显示桌面状态下会把注册窗口压到层级最底部并剥离置顶**，状态变化、设置刷新、系统事件与下一拍对账都要按 `WidgetPinned` 抬回；**显示桌面期间不要抬升**（层级交给库），进入显示桌面时先还原最小化（库只能调层级，最小化窗口放不上去）；**库缺失、初始化失败或入口异常必须整体降级**为接入前的前台判定，不得让应用启动失败或运行时崩溃；`ZD_Initialize` 重复调用返回失败，初始化必须只做一次
- 决策依据：见 [decisions/2026-11-28-桌面组件启用与显示范围设置.md](decisions/2026-11-28-桌面组件启用与显示范围设置.md)、[decisions/2026-12-03-桌面组件只显示今日到期任务.md](decisions/2026-12-03-桌面组件只显示今日到期任务.md)、[decisions/2026-12-10-显示桌面时组件保持可见.md](decisions/2026-12-10-显示桌面时组件保持可见.md)（[decisions/2026-11-21-WinD返回桌面组件可见性不再支持.md](decisions/2026-11-21-WinD返回桌面组件可见性不再支持.md) 已废弃）
- 代码索引：见 [atlas/features/桌面组件.md](../atlas/features/桌面组件.md)

### 纸面控件树缓存与数据版本 `MainWindow.BuildBodies`
- 职责：切纸零重建——body 控件树按 (SheetViewId, TaskListViewModel.DataVersion) 缓存复用
- 关键依赖：DataVersion 只在真正数据变化（TasksChangedMessage → Refresh(dataChanged:true)）时递增；SwitchView 走 Refresh(dataChanged:false) 不动版本
- 易错点：**依赖 RefreshAllSheets 重建 body 的内部状态变化必须显式失效缓存**（如日历翻月 `_sheetBodyCache.Remove(Calendar)`），否则缓存命中翻月不动；新增「改 body 内部状态 + RefreshAllSheets」式交互时检查这一点
- 代码索引：见 [atlas/features/纸堆主界面.md](../atlas/features/纸堆主界面.md)

### 画布双层坐标（视口变换 × 卡片世界坐标）
- 职责：canvas-layout.json 同时持久化两层坐标——卡片世界坐标 + 视口 Zoom/PanX/PanY；屏幕位置 = 世界 × 缩放 + 平移
- 关键依赖：`CanvasViewModel.ResetLayout`（SetView 复位视口）↔ 主窗 resetBtn（同步 `_canvasScale/_canvasView` + 停防抖计时器）↔ `PlacePoint`（放置落点视口反变换）↔ `PersistCanvasView`（300ms 防抖落盘，Tick 只注册一次）↔ `CanvasLayoutStore.Save`（内存 `_cards` 与磁盘同一步更新，Refresh 投影读内存）
- 易错点：只重排卡片不复位视口 = 「重置无效」；拿屏幕坐标当世界坐标放置 = 新卡飞出屏幕；重置后不停防抖计时器，待触发 Tick 把旧视口写回；新增画布内浮层挂视口层 `_canvasBoardHost`，除非刻意跟随世界坐标；**Save 只写盘不改内存 = ✕/重置后卡片残留**；见 [pitfalls/2026-11-19-画布重置只排卡片不复位视口.md](pitfalls/2026-11-19-画布重置只排卡片不复位视口.md)、[pitfalls/2026-11-19-布局存储只写盘不改内存.md](pitfalls/2026-11-19-布局存储只写盘不改内存.md)
- 手势坐标空间：卡片摆位/存储用世界坐标（`GetPosition(_canvasBoard)`）；**视口平移增量、拖拽阈值用宿主屏幕坐标（`GetPosition(_canvasBoardHost)`）**——混用即反馈环漂移或按下瞬移；拖拽 grab 偏移取实时 `_cardPositions`；组移统一 dx/dy 只 clamp leader；所有按住手势 CaptureMouse + LostMouseCapture 统一清理；**收尾先清自身状态再 ReleaseMouseCapture**（释放同步触发兜底清状态，先释放致连线起点被清、松手不成立），见 [pitfalls/2026-11-19-画布手势坐标与捕获四根因.md](pitfalls/2026-11-19-画布手势坐标与捕获四根因.md)、[pitfalls/2026-11-19-释放捕获同步触发LostCapture清空连线起点.md](pitfalls/2026-11-19-释放捕获同步触发LostCapture清空连线起点.md)
- 页眉计数：画布-only 变更（移除/放置/重置/连线）不触发 TasksChangedMessage，`RebuildCanvas` 内必须调 `UpdateHeaders` 同步「N 张」，否则计数残留
- 连线语义（2026-11-21 起）：连线手势写**前置边**（`CanvasViewModel.ConnectAsync` 增量追加 → SetPrerequisitesAsync 整体校验），树边只读展示历史画布链；两类边分色渲染、断开按 `CanvasEdgeKind` 路由——**改连线行为勿再动 SetParentAsync**（那会回到单父树、多条前置必被替换）；卡片状态行「↳ 等 N 项」与详情 rail 同口径消费 IncompletePrerequisiteCount
- 代码索引：见 [atlas/features/画布视图.md](../atlas/features/画布视图.md)
- 决策依据：见 [decisions/2026-11-21-画布连线改前置DAG.md](decisions/2026-11-21-画布连线改前置DAG.md)

### 分步前置 DAG 消费链（同一口径多处消费）
- 职责：前置要求 DAG 的解锁判定/计数口径只有一份（PrerequisiteGraph），UI 与组件各自消费
- 关键依赖：PrerequisiteGraph.IncompletePrerequisiteCount / TopologicalOrderChildren / UnlockableChildCount → DetailViewModel.BuildStepTimeline（时间线行序与「等 N 项」）→ RailLayout.Layout（2026-11-21 晚图道线路驱动车道分配：行序 + TimelineEdges → 任务列/边车道，扇出/扇入共享、4 策略取交叉最少，ApplyRailLayout 统一喂两路 builder）→ DetailSheet rail/圆圈点击；→ StepCurrentSelector.Current（桌面组件折叠行与当日纸/日历父子分步组当前步骤）；→ TaskListViewModel.IsFront（**列表与当日纸/日历前置门控**：HasBlockingPrerequisites 为真 → 今天/明天/近7天/未定时纸与当日纸隐藏，完成前置自动出现）；→ CanvasViewModel.CardState（画布卡片「↳ 等 N 项」）；→ DetailViewModel.BuildDagTimeline（2026-11-21 平铺 DAG 时间线：无树关系但参与前置边的任务，LayerTopologicalOrder 就绪分层）→ ChainCanvasSheet.SetData/ComputeAutoLayout（背纸 DAG 平铺投影，同一口径——改分层规则两处同变）；→ TaskRelationValidator 无耦合（两套边独立）；→ TaskListViewModel.DependentCount（`TransitiveDependents` 计数，含已完成后置）→ `TodoService.DeleteAsync(includeDependents)`：传递后置 ∪ 各自树后代统一墓碑并返回 id 集合 → `MainWindow._lastDeletedIds` → `UndoAsync` → `TaskListViewModel.RestoreAsync(ids)` 整批恢复
- 易错点（2026-12-09）：**删除范围与撤销集合必须同源**——「连同后置删除」的撤销只按 `TodoService.DeleteAsync` 返回的实际墓碑集合恢复，禁止 UI 侧重新计算 `TransitiveDependents`（删除后拓扑已变，重算会多恢复或漏恢复）；`TransitiveDependents` 默认包含已完成后置，选择连同后置删除时已完成链路也会一起墓碑；单条删除路径必须走 `MarkLastDeleted(Guid)` 清空 `_lastDeletedIds`，否则底部撤销会恢复上一批而不是刚删的任务（决策见 [decisions/2026-12-09-删除分步待办连同后置与整批撤销.md](decisions/2026-12-09-删除分步待办连同后置与整批撤销.md)）
- 易错点：**改计数口径/排序规则必须同步改 PrerequisiteGraphTests 的截图用例**（4 等 4 项等已被测试钉死；2026-11-21 起口径=直接前置 ∪ 父祖先链，深链用例 Deep_chain_counts_direct_prerequisites_not_closure 钉死「不沿边传递」），并检查桌面组件折叠行与当日纸/日历当前步骤显示是否随之漂移；**IsFront 门控对 Kind=Step 同样生效**——改 TD-4 可见性语义时先确认被挡步骤的隐藏去向（chainhide 尾提示计数）；当日纸/日历（TasksDueOn）已复用 IsFront 并用 StepCurrentSelector 折叠父子分步组，勿恢复全量展示（见 [decisions/2026-11-27-当日纸按当前步骤过滤.md](decisions/2026-11-27-当日纸按当前步骤过滤.md)）；新增强制点见 invariants INV-013；两套边（树/前置）校验分开，勿把前置校验塞回 TaskRelationValidator
- 易错点（2026-11-21 晚图道线路驱动）：`DetailSheet.RebuildRail` **重新消费 `TimelineEdges`**（翻案同日早间的车道驱动）——`RailLayout.Layout` 按行序 + 边算车道列与边车道，视图逐边画完整路径（扇出并线直落/扇入并线汇入）；改 `BuildStepTimeline`/`BuildDagTimeline` 的行序或边集会直接改变图道形状，行序必须保持拓扑序（RailLayout 跳过反序边，反序边多了布局会退化）；超 `RailLayout.DefaultMaxLanes`(3) 回退车道驱动近似画法（RailColumn 仅 0/1）——回退态没有「每边一条路径」，别按新形态调它的视觉；图道列宽加宽走 VM `RailGridWidth` 绑定（列定义在行模板内每行一份，外层叠放 Grid 无列定义，代码直调父级列集合会越界——见 [pitfalls/2026-11-22-图道列宽在行模板内父Grid取列定义越界.md](pitfalls/2026-11-22-图道列宽在行模板内父Grid取列定义越界.md)）；图道底色必须透明（透出纸张），勿再加白卡
- 易错点（2026-11-22）：**时间顺序校验双入口**——后置时间原则上必须晚于前置（软约束+弹窗豁免）：详情字段保存（ScheduleSave 仅实际改时间时双向查直接相邻，存量冲突不拦）与画布连线（ConnectAsync 写边前）都要拦，改其一勿漏另一（决策见 [decisions/2026-11-22-分步时间顺序原则与冲突弹窗.md](decisions/2026-11-22-分步时间顺序原则与冲突弹窗.md)）；**家族闭包已下沉 Core**——`PrerequisiteGraph.ConnectedComponent` 是画布放置家族/列表序号芯片/DAG 时间线节点集/背纸投影四处共用的唯一实现（含已完成前置，不隐藏），改连通规则一处生效四处，勿再复制本地实现
- 易错点（2026-11-22）：**「i/N」分步序号芯片与时间线行序同源（双家族）**——父子树步骤消费 `TopologicalOrderChildren`、前置链成员消费 `PrereqComponent`（双向连通闭包）×`LayerTopologicalOrder` 展开序；改分层/层内排序会同时改变时间线行序、列表序号芯片、桌面组件折叠行三处，勿只改一处；**chainhide 尾提示已移除**（HiddenChainedCount 删除，IsFront 前置门控保留）——被挡任务仍隐藏但列表无计数提示，别再找「另有 N 项」的 UI 挂点；**画布放置家族是双图闭包**（StepFamilyIds = 父子树 ∪ 传递前置/后置双向 BFS）——改连线语义或家族口径先看 [decisions/2026-11-22-画布放置带出分步家族与点击直开详情.md](decisions/2026-11-22-画布放置带出分步家族与点击直开详情.md)；画布卡片点击恒开 TaskFields（fieldsOnly），别「顺手」恢复 Mode 路由
- 代码索引：见 [atlas/features/分步任务与父子关系.md](../atlas/features/分步任务与父子关系.md)、[atlas/features/任务服务与视图.md](../atlas/features/任务服务与视图.md)
- 决策依据：见 [decisions/2026-11-21-分步前置要求DAG与单父树分离.md](decisions/2026-11-21-分步前置要求DAG与单父树分离.md)、[decisions/2026-11-21-画布连线改前置DAG.md](decisions/2026-11-21-画布连线改前置DAG.md)、[decisions/2026-11-27-当日纸按当前步骤过滤.md](decisions/2026-11-27-当日纸按当前步骤过滤.md)、[decisions/2026-11-21-分步时间线图道版式.md](decisions/2026-11-21-分步时间线图道版式.md)（已被修订）、[decisions/2026-11-21-图道车道改线路驱动迁移NextTodo.md](decisions/2026-11-21-图道车道改线路驱动迁移NextTodo.md)、[decisions/2026-12-09-删除分步待办连同后置与整批撤销.md](decisions/2026-12-09-删除分步待办连同后置与整批撤销.md)


### 自动更新与发布链
- 职责：安装版通过固定 GitHub Release 源检查、下载并重启更新；GitHub Actions 只构建最高语义版本 Tag
- 关键依赖：`Program.Main` 的 Velopack 启动钩子 → `UpdateService` → `GithubSource`；构建时 `RepositoryUrl` 必须由发布工作流注入，否则开发运行版会报告未配置更新源
- 易错点：更新源不接受用户设置，不要重新加入更新源输入框；修改 `packId`、渠道或仓库地址时必须同时检查工作流、客户端元数据和旧 Release 资产。多个 Tag 同时存在时，低版本 Tag 的运行必须跳过，否则会重复发布旧安装包。**检查与下载共用 `UpdateService._gate`**：`WaitAsync(0)` 获取后必须在 `finally` 释放；漏释放会让首次检查之后的下载静默返回、按钮无反应且无日志（见 [pitfalls/2026-12-09-更新互斥锁未释放导致下载按钮无反应.md](pitfalls/2026-12-09-更新互斥锁未释放导致下载按钮无反应.md)）
- 决策依据：见 [decisions/2026-12-01-自动更新使用Velopack与固定GitHub源.md](decisions/2026-12-01-自动更新使用Velopack与固定GitHub源.md)
- 代码索引：见 [atlas/features/自动更新.md](../atlas/features/自动更新.md)

### 应用图标同源（exe / 窗口 / 托盘 / 安装包）
- 职责：一份 `Assets/app.ico`（16–256 共 9 档）同时服务 exe 文件图标、WPF 窗口默认图标、托盘图标与 Velopack 安装包图标
- 关键依赖：csproj `ApplicationIcon` → apphost 图标资源；csproj `<Resource>` → `TrayIconService.LoadAppIcon`（按 `SM_CXSMICON` 取帧）；发布工作流 `vpk pack --icon` → 安装包
- 易错点：换图标只改一处会漂移（漏掉打包器则安装器仍旧图、漏掉 Resource 则托盘回退系统默认）；托盘加载不得写死 16px；小尺寸帧不得直接复用大图缩放结果，浅色主体必须加内侧描边。见 [pitfalls/2026-12-02-托盘图标模糊且视觉偏小.md](pitfalls/2026-12-02-托盘图标模糊且视觉偏小.md)
- 代码索引：见 [atlas/features/提醒调度与托盘常驻.md](../atlas/features/提醒调度与托盘常驻.md)、[atlas/features/自动更新.md](../atlas/features/自动更新.md)

### 标题栏窗口状态与安全内边距
- 职责：标题栏视觉高度、内容边距和 WindowChrome 拖拽带必须随普通/最大化/画布展开状态一起变化
- 关键依赖：`StateChanged` 与画布展开/收起 → `UpdateExpandedChrome` → `TitleBar.Height` / `TitleBarGrid.Margin` / `WindowChrome.CaptionHeight` → `UpdateTitleBarLayout`
- 易错点：只改 XAML 高度会让拖拽带与视觉标题栏不一致；最大化时缺少顶部安全内边距会裁掉搜索框上边框。画布展开时必须把 `CaptionHeight` 归零，恢复时按当前窗口状态还原
- 坑点：见 [pitfalls/2026-12-01-最大化标题栏搜索框上边框被裁切.md](pitfalls/2026-12-01-最大化标题栏搜索框上边框被裁切.md)
- 代码索引：见 [atlas/features/纸堆主界面.md](../atlas/features/纸堆主界面.md)

### AI 配置、设置草稿与生成请求的共同真源
- 职责：设置中的厂商/模型草稿保存后，生成链必须从同一份持久化配置读取生效厂商、默认模型和有效思考档位，不能各自维护一套连接参数
- 关键依赖：`SettingsViewModel.SaveProvider` → `AiConfigFileService` 原子落盘与明文迁移 → `ActiveProvider/DefaultModel` → `RequestBodyComposer` → `AiTaskGenerator` →（`PromptBuilder` 提示词 + `AiDueAtPolicy` / `AiRecurrencePolicy` 归一）→ `TodoService`；`PromptBuilder` 输出 `prerequisiteIndexes`，`AiTaskGenerator` 在任务创建后把下标映射为真实 Id 并调用 `SetPrerequisitesAsync`；模型资料卷关闭/切厂商前的 `FlushSave` 必须完成，否则在途草稿与请求真源不一致
- 易错点：模型阶梯与厂商阶梯的档位归属不能复制/串写（INV-015）；每个阶梯的第一个档位是默认值和删除生效档位后的回退值，不要再引入第二套默认档位状态；Key 密文和主密钥的生命周期不能拆开处理（INV-014）；模型列表异步回调必须绑定连接代次，否则旧厂商结果覆盖新状态。旧 SettingsWindow/SettingsView 已删除，新增配置项只接资料卷；漏接 Categories 或 BuildXxxBody 会导致搜索不到或中央页为空。AI 正文刷新统一走保留滚动位置的入口。AI 传输保持 `HttpClient` 直连，不引入 `Microsoft.Extensions.AI`；引入新抽象时必须重新验证参数合并、备用模型和降级链。**AI 生成字段不能只靠提示词**：结构化 Schema 增字段必须同步生成器与本地回退，截止时间与重复规则分别经 `AiDueAtPolicy` / `AiRecurrencePolicy` 归一；缺失重复字段会导致“每周/每月”输入只生成单次任务（见 [pitfalls/2026-12-04-AI生成任务丢失重复规则.md](pitfalls/2026-12-04-AI生成任务丢失重复规则.md)）；有日期无时刻默认 09:00，新增字段或默认值需补纯函数与集成测试。**先后独立任务必须用 `prerequisiteIndexes` 表达，禁止汇总父任务**：生成器只接受“小于当前下标且标题有效”的前置项，任务创建完成后再写前置关系；模型不遵守提示词时生成器不做语义父任务识别（见 [decisions/2026-12-06-AI生成任务使用前置下标链禁止汇总父任务.md](decisions/2026-12-06-AI生成任务使用前置下标链禁止汇总父任务.md)）
- 代码索引：见 [atlas/features/AI模型配置.md](../atlas/features/AI模型配置.md)、[atlas/features/AI任务生成.md](../atlas/features/AI任务生成.md)
- 决策依据：见 [decisions/2026-11-26-API-Key密文与凭据主密钥分离.md](decisions/2026-11-26-API-Key密文与凭据主密钥分离.md)、[decisions/2026-11-26-多厂商参数分层与思考档位继承.md](decisions/2026-11-26-多厂商参数分层与思考档位继承.md)、[decisions/2026-11-26-模型列表请求按连接配置失效.md](decisions/2026-11-26-模型列表请求按连接配置失效.md)、[decisions/2026-12-04-AI生成任务的截止时间与重复规则归一.md](decisions/2026-12-04-AI生成任务的截止时间与重复规则归一.md)、[decisions/2026-12-06-AI生成任务使用前置下标链禁止汇总父任务.md](decisions/2026-12-06-AI生成任务使用前置下标链禁止汇总父任务.md)

### 设置入口链（标题栏钮 → 资料卷 → 五卷存档）
- 职责：设置只有一个入口——标题栏设置图标 / Ctrl+Alt+S，二者必须同路径
- 关键依赖：`MainWindow.ToggleSettings :3753` → `SettingsDocumentsOverlay.Toggle :282`；存档 → `SettingsViewModel.SaveSync/SaveProvider/SaveWidget/SaveNotifications(notify:false)` → `SettingsStore` → 桌面组件即时生效（`WidgetVisibilityService.Refresh`）；设置页设备列表 ← `SyncUiService.ConnectedDevices`，刷新事件 ← 主机 `PairedDevicesChanged`
- 易错点：新增设置项要改三处——`SettingsDocumentsOverlay.Categories :108`（五卷与条目清单，供搜索）、`BuildFrontBody :1105` 对应 `BuildXxxBody`（真实表单）、`SettingsStore` 字段；只加表单不加 Categories 条目会搜不到，只加条目不加表单中央页为空。`notify:false` 是内联编辑静默保存，反馈走页眉 `ShowSaved`。AI 正文刷新必须走 `RefreshFrontContent` / `RefreshAiDetailContent`，否则重建 `Content` 会把滚动位置清零，见 [pitfalls/2026-11-28-设置正文重建后滚动位置回到顶部.md](pitfalls/2026-11-28-设置正文重建后滚动位置回到顶部.md)。旧 SettingsWindow/SettingsView 已删除，不要另建第二套表单。设置摊开时以 `DeskScene` 为截取范围生成静态快照（`ShowSettingsBackdropBlur` / `HideSettingsBackdropBlur`），真实桌面在开卷期间隐藏；新增桌面层（木纹、装饰、纸堆）必须放进 `DeskScene`，否则快照缺层；不得给兄弟元素逐个挂效果，也不得在会动画的元素上挂实时 `BlurEffect`。设备列表不要绑定全量 `PairedDevices`，否则断开的设备仍会显示；连接/断开路径需触发 `PairedDevicesChanged`
- 代码索引：见 [atlas/features/设置资料卷.md](../atlas/features/设置资料卷.md)
- 决策依据：见 [decisions/2026-11-24-设置资料卷取代档案袋与内联编辑.md](decisions/2026-11-24-设置资料卷取代档案袋与内联编辑.md)、[decisions/2026-11-28-设置资料卷档案纸视觉.md](decisions/2026-11-28-设置资料卷档案纸视觉.md)、[decisions/2026-12-02-设置背景模糊.md](decisions/2026-12-02-设置背景模糊.md)

### 快捷键与页面数字的多处同步
- 职责：可改绑动作以 `HotkeyService.Actions :22` 为真源；页面数字以 `PageNavigationService.Targets :9` 为真源，两套配置分开持久化、分开校验
- 关键依赖：动作表 → `Matches :61` 被 `MainWindow.HotkeyHit :3566` 消费 → `Bind :72` 落 `SettingsStore.Hotkeys :42` 并 `RegisterGlobals :130` → `SettingsDocumentsOverlay.BuildHotkeyBody :2194` 渲染动作行；系统级 `GlobalRaised` → `App.ToggleMainWindow :236`。页面目标表 → `FindByKey :40` 被 `MainWindow :4250` 按 `_settingsDocs.IsOpen` 消费 → `Bind :46` 落 `SettingsStore.PageHotkeys :45` → 快捷键页 `HotkeyRow :2369` 录入数字
- 易错点：新增动作要同步 `Actions`、`MainWindow.OnPreviewKeyDown` 命中分支、`HotkeyGroups` 功能块与默认文案；表里有但分发没接 = 能改绑但按了没反应。`task.create` 还同步驱动列表空态提示，改默认键位或文案时必须一起核对。新增页面要同步 `Targets` 与主窗 Id→视图/资料类别的转换，同层默认数字必须唯一；跨层允许复用，不能误用动作表的全表冲突校验。**裸数字只属于页面直达**：动作 Bind 要拒绝，Matches 对旧配置也要守卫；顶部数字行与小键盘必须同时映射，文本框聚焦时数字输入优先。固定键位不抄进 Actions，改用途要同步 HotkeyGroups 与页尾说明。分页功能块不拆页，但页尾必须固定在底部并先量高扣除（见 [pitfalls/2026-11-26-快捷键页尾整块跳页造成空白.md](pitfalls/2026-11-26-快捷键页尾整块跳页造成空白.md)）；改分页规则须保留 resize 前 EndCapture、当前页夹取和搜索/文本框/录入优先级。**判定与录入两侧都要还原 Alt 实体键**（`Key.System → SystemKey`，见 [pitfalls/2026-11-24-Alt组合键实体键报成KeySystem.md](pitfalls/2026-11-24-Alt组合键实体键报成KeySystem.md)），只改一处会出现「录得上、触发不了」。录键位期间 `MainWindow.OnPreviewKeyDown :4071` 必须整段让路；`Matches` 保持实体键与修饰键完全相等，额外 Shift 或其他修饰键不得命中
- 代码索引：见 [atlas/features/快捷键.md](../atlas/features/快捷键.md)
- 决策依据：见 [decisions/2026-11-24-快捷键固定链与可改绑动作分层.md](decisions/2026-11-24-快捷键固定链与可改绑动作分层.md)、[decisions/2026-11-24-快捷键页紧凑索引与自适应分页.md](decisions/2026-11-24-快捷键页紧凑索引与自适应分页.md)、[decisions/2026-11-26-页面数字直达取代左右键循环.md](decisions/2026-11-26-页面数字直达取代左右键循环.md)

### 浮层键盘与命中遮罩（独立 HWND 的两条连带约束）
- 职责：凡 `Popup`/顶层浮层参与交互，输入路由与点击穿透都要显式安排
- 关键依赖：`TitleSearchBox.HandleNavKey :193` 双入口（主窗隧道 `MainWindow :4188` + 弹层根隧道 `TitleSearchBox :185`）；`SettingsDocumentsOverlay._dim` 透明 Rectangle（`Background=Transparent` 才命中，`null` 不命中）吞点击盖住背景纸堆；页面数字由主窗按当前顶层路由（设置层切资料，否则切待办纸，`:4250`），不能只靠遮罩；`WindowChrome.IsHitTestVisibleInChrome` 决定标题带内元素可否点击
- 易错点：只挂宿主隧道 → 焦点落进弹层后键盘失效（见 [pitfalls/2026-11-24-搜索弹层方向键被输入框与独立HWND吃掉.md](pitfalls/2026-11-24-搜索弹层方向键被输入框与独立HWND吃掉.md)）；遮罩 `Fill/Background` 设成 `null` 会「看着有实际不吞」，背景纸照样可点；字段日期选择器必须用 `Popup + PlacementTarget + Placement=Bottom`，`ContextMenu` 在嵌套布局中会落到屏幕左上角（见 [pitfalls/2026-11-28-日期选择器使用ContextMenu导致位置错误.md](pitfalls/2026-11-28-日期选择器使用ContextMenu导致位置错误.md)）；资料卷开着时 Esc 分支必须 Handled 吞掉（`MainWindow :4141`，并先 `CloseTopLayer` 收模型级联），否则会穿透去收背后看不见的详情纸/当日纸；当前层数字命中后必须立即 return，不能继续执行背景切纸。历史左右键无条件切背景纸的坑见 [pitfalls/2026-11-24-设置层左右键穿透切背景待办纸.md](pitfalls/2026-11-24-设置层左右键穿透切背景待办纸.md)，其隔离原则仍适用于数字直达
- 代码索引：见 [atlas/features/设置资料卷.md](../atlas/features/设置资料卷.md)、[atlas/features/纸堆主界面.md](../atlas/features/纸堆主界面.md)

### 搜索与放置面板的候选口径（`TaskSearchOrder`）
- 职责：标题栏搜索与两处画布放置面板的「匹配 + 排序」只保留一份实现，避免三处各写一套规则后漂移
- 关键依赖：`TaskSearchOrder.MatchesTitle` / `Sort` → `MainWindow.OnSearchQueryChanged :4040`（取前 8，底部提示行由 `TitleSearchBox.SearchFooter :16` 渲染）/ `MainWindow.FillPickerList :3420`（全局画布与子树背纸共用）；最近放置会话列表 `_recentPlacedIds`（上限 5）只在放置面板内使用，不参与搜索排序
- 易错点：改排序或匹配只改 `TaskSearchOrder`，不要在搜索或面板里另写 `Contains` / `OrderBy`；搜索结果新增条目（如展开已完成）必须同步底部提示行计数与 `_searchTaskIds`（Enter 激活按索引回查 id，提示行不能混进索引）；放置面板输入过滤必须保留输入法组合守卫（组合期间不过滤，INV-025 同类约束），否则中文输入时候选随拼音反复重排；「已完成默认收起」是用户口径，不要为「搜不到」改成默认包含
- 代码索引：见 [atlas/features/纸堆主界面.md](../atlas/features/纸堆主界面.md)、[atlas/features/画布视图.md](../atlas/features/画布视图.md)
- 决策依据：见 [decisions/2026-12-09-搜索与放置面板的候选收敛.md](decisions/2026-12-09-搜索与放置面板的候选收敛.md)
