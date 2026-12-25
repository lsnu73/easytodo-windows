# 硬约束清单（invariants）

违反任何一条都会造成静默错误或用户可见故障；新增约束按 INV-00x 递增编号。

- **INV-001** 所有任务写操作（增/删/改/完成/连线/恢复）必须经 `TodoService`，禁止绕过它直接读写 `ITodoStore`。
  - 违反代价：提醒推导（ReminderAt）、LWW 字段刷新、TasksChangedMessage 广播被跳过 → 视图不同步、同步漏传。
  - 强制点：`src/easyTodo.Core/TodoService.cs`（写路径唯一入口，SemaphoreSlim 串行）。
  - 代码索引：见 [atlas/features/任务服务与视图.md](features/任务服务与视图/任务服务与视图.md)

- **INV-002** 所有配置/数据文件加载一律「收敛式」：只丢弃、不抛错、逐条 warning，坏文件永不崩溃。
  - 违反代价：用户手编的坏 JSON 使应用无法启动（开发文档 4.2/8.5 的核心承诺）。
  - 强制点：`JsonFileStore` / `ProviderCatalog` / `HolidayCalendar` / `SettingsStore` / `CanvasLayoutStore`（catch + warning 模式）。
  - 代码索引：见 [atlas/features/任务模型与存储.md](features/任务模型与存储/任务模型与存储.md)

- **INV-003** UI 线程禁止用 `.GetAwaiter().GetResult()` / `.Result` 同步等待异步 IO 任务。
  - 违反代价：WPF SynchronizationContext 死锁——await 的 continuation 排回 UI 线程，而 UI 线程正被阻塞，应用"有进程无窗口"。已实际发生（见 [pitfalls/2026-11-18-UI线程同步等待异步IO死锁.md](pitfalls/UI线程同步等待异步IO死锁.md)）。
  - 强制点：`ITodoStore.LoadAll()` 同步方法供懒加载使用；异步 IO 一律 await 或 `Task.Run`。
  - 代码索引：见 [atlas/features/任务服务与视图.md](features/任务服务与视图/任务服务与视图.md)

- **INV-004** DI 扩展方法（`AddTodoSyncServer/Client`）不得注册调用方传入工厂所指向的类型（如 SyncOptions），只注册 HostedService 并在工厂内消费实例。
  - 违反代价：自引用注册 → DI 无限递归，应用启动卡死且无任何日志（已实际发生，见 [pitfalls/2026-11-18-DI自引用注册导致启动卡死.md](features/局域网同步/pitfalls/DI自引用注册导致启动卡死.md)）。
  - 强制点：`src/easyTodo.Sync/Composition/ServiceCollectionExtensions.cs`、`src/easyTodo.Sync/Composition/ServiceCollectionExtensions.cs`；SyncOptions 唯一注册点在 `src/easyTodo.App/App.xaml.cs`。
  - 代码索引：见 [atlas/features/局域网同步.md](features/局域网同步/局域网同步.md)

- **INV-005** 同步范围白名单：任务数据（含父子关系）进同步；布局坐标、窗口/组件位置、AI 配置、凭据、去重状态一律本地不同步。
  - 违反代价：设备视角数据污染其他设备；providers.json 密文跨机无法解密产生"密钥不可用"误报。
  - 强制点：同步协议只传 `TodoTask`；各文件"进同步?"标记见 [atlas/features/局域网同步.md](features/局域网同步/局域网同步.md) 与开发文档 §14。
  - ⚠️ 此条暂无代码强制（协议层只序列化任务 DTO，属结构保证），属结构性约定。

- **INV-006** 删除一律墓碑（`DeletedAt`），父任务删除递归级联所有后代，30 天内可恢复；禁止物理删除（唯一例外是墓碑清理 `PruneTombstonesAsync`，清空已删除传 `TimeSpan.Zero`）。列表删除可选连同传递后置（未删除，含已完成）及各自树后代一起墓碑；撤销必须按 `TodoService.DeleteAsync` 返回的实际墓碑集合整批恢复，禁止在 UI 侧重算闭包。
  - 违反代价：LWW 语义破坏——其他设备的"删除"会把本地已恢复的任务再次删掉；级联遗漏留下孤儿步骤；撤销集合与墓碑集合不一致会部分恢复或误恢复。
  - 强制点：`TodoService.DeleteAsync` + `TaskRelationValidator.CascadeDescendants` + `PrerequisiteGraph.TransitiveDependents`（本地与同步裁决共用）；整批恢复 `MainWindow.UndoAsync` → `TaskListViewModel.RestoreAsync(ids)`。
  - 代码索引：见 [atlas/features/任务服务与视图.md](features/任务服务与视图/任务服务与视图.md)、[atlas/features/分步任务与父子关系.md](features/分步任务与父子关系/分步任务与父子关系.md)

- **INV-007** 父子关系是一棵树：每任务至多一个父、禁止自引用、禁止环；连线/改父/写路径全部经 `TaskRelationValidator.ValidateSetParent` 校验。
  - 违反代价：级联墓碑推导死循环或遗漏；画布连线语义崩坏。
  - 强制点：`TodoService.UpdateAsync/SetParentAsync/AddAsync` 调用 `EnsureParentValid`；`TaskRelationValidator.MaxDepth=64` 兜底。
  - 代码索引：见 [atlas/features/画布视图/画布视图.md](features/画布视图/画布视图.md)

- **INV-008** 烘焙阴影的白底必须与纸面轮廓同形：凡纸面用非矩形 Geometry（手裁波浪/折角），调用 `ArtBrushes.PaperShadow` 必须传入同一冻结轮廓（shape 参数）。
  - 违反代价：内凹波浪被直边白底填平、折角切口露白三角，纸感全失且症状与轮廓代码无关、极难定位（已实际发生，见 [pitfalls/烘焙阴影白底填平波浪纸缘.md](features/纸堆主界面/pitfalls/烘焙阴影白底填平波浪纸缘.md)）。
  - 强制点：`SheetView.UpdateShadow` 传 `_paperGeo`；`DaySheet.RebuildPaperShape` 传 geo。
  - ⚠️ shape 参数可选（默认 null 走圆角矩形，供台历/白板态使用），无编译期强制——新增手裁纸面须自觉传轮廓。
  - 代码索引：见 [atlas/features/纸堆主界面/纸堆主界面.md](features/纸堆主界面/纸堆主界面.md)

- **INV-009** WPF 元素在容器间搬移，**必须先断开旧逻辑父子**（`panel.Children.Remove(el)` 或旧 Decorator `Child = null`），再挂到新容器。
  - 违反代价：运行时抛 `InvalidOperationException: 指定的元素已经是另一个元素的逻辑子元素`——崩溃点在事件路由深处、栈上只显示 `Decorator.set_Child`，极难定位（已实际发生，见 [pitfalls/2026-11-19-组件折叠展开逻辑子元素崩溃.md](features/桌面组件/pitfalls/组件折叠展开逻辑子元素崩溃.md)）。
  - 强制点：桌面组件折叠/展开路径已删除（2026-11-21 改胶囊最小化，`Visibility` 切换不动逻辑树，该场景不再触发）；任何新增「同一元素在两个容器间来回挂载」的 UI 代码照此办理。
  - 代码索引：见 [atlas/features/桌面组件.md](features/桌面组件/桌面组件.md)


- **INV-012** 容器级「弹层外点击自收」处理器必须放行**弹层子树来源**（点击来源沿可视树上溯的根非 Window——PopupRoot——即弹层内），禁止无条件 `ClosePopups()`。
  - 违反代价：Popup 内容虽宿于独立 HWND，其输入事件会被 WPF 拼回宿主逻辑树路由到容器的 PreviewMouseDown——无过滤即把弹层内点击当「外部点击」，弹层一交互（选日期/输时间）立即被关闭，主操作永远完不成（已实际发生，见 [pitfalls/2026-11-20-弹层内点击被容器级外部自收误关弹层.md](features/任务详情/pitfalls/弹层内点击被容器级外部自收误关弹层.md)）。
  - 强制点：`src/easyTodo.App/Views/DetailSheet.xaml.cs`（IsPopupSubtreeClick 判定）；新增任何「容器 PreviewMouseDown 自收 + Popup(StaysOpen=True)」组合照此办理。
  - ⚠️ 事件挂法无编译期强制，属约定。
  - 代码索引：见 [atlas/features/任务详情.md](features/任务详情/任务详情.md)

- **INV-013**（2026-11-21 修订）前置要求边（PrerequisiteIds）允许「任意两个未删除任务」之间：初版限「同父兄弟且双方 Kind=Step」，随画布拖线建前置（用户口径「画布给一个待办添加多个前置待办」）放宽为不限同父/不限 Kind/顶层任务也可有前置——画布是跨树 DAG 编辑面；仍禁止自引用/重复/缺失或墓碑前置/环。读写路径必须经 `PrerequisiteGraph.ValidateSetPrerequisites` 校验 + `TodoService.SetPrerequisitesAsync` 写入（服务层去重保序）；画布连线手势经 `CanvasViewModel.ConnectAsync` 增量追加。「等 N 项」计数口径「**直接前置 ∪ 父祖先链**中未完成数」（不沿前置边传递；「连同前置一起完成」的完成集合仍用传递闭包 TransitivePrerequisites）被单测钉死（PrerequisiteGraphTests / PrerequisiteGraphQueryTests 深链用例），改口径先改测试。
  - 违反代价：前置环使拓扑排序/等 N 项计数死循环或漂移；绕过校验手写 PrerequisiteIds 会随同步扩散到其他设备。
  - 强制点：`src/easyTodo.Core/Relations/PrerequisiteGraph.cs:ValidateSetPrerequisites`（校验 + 深度上限防御按环拒绝）；`src/easyTodo.Core/TodoService.cs:CompleteAsync`（SetPrerequisitesAsync 唯一写入口，非法抛 InvalidOperationException）；`TodoService.DeleteAsync` 顺带清理树外任务对删除集的引用（删除集内部引用保留以便整树恢复）。
  - 修订缘由：见 [decisions/2026-11-21-画布连线改前置DAG.md](decisions/画布连线改前置DAG.md)（初版口径见 [decisions/2026-11-21-分步前置要求DAG与单父树分离.md](features/分步任务与父子关系/decisions/分步前置要求DAG与单父树分离.md)）。
  - 代码索引：见 [atlas/features/分步任务与父子关系.md](features/分步任务与父子关系/分步任务与父子关系.md)、[atlas/features/画布视图/画布视图.md](features/画布视图/画布视图.md)

- **INV-014** API Key 不得以明文持久化，也不得作为 Windows 凭据管理器的凭据值；凭据库只保存 32 字节解密主密钥。配置文件中的手填明文只允许作为加载迁移输入，加密成功后必须删除明文字段；同名外部凭据必须拒绝覆盖。
  - 违反代价：密钥随配置备份或同步泄露；误覆盖其他程序凭据；错误的持久化范围导致重启后主密钥不可用。
  - 强制点：`src/easyTodo.App/Ai/AiConfigFileService.cs:MigratePlainKeys`（迁移后原子回写）、`src/easyTodo.App/Ai/CredentialStore.cs:Read`（归属校验）、`src/easyTodo.App/Ai/ApiKeyCipher.cs:GenerateMasterKey`（32 字节主密钥）。
  - 代码索引：见 [atlas/features/AI模型配置.md](features/AI模型配置/AI模型配置.md)

- **INV-015** AI 请求的用户参数层必须按固定规则合并：厂商静态参数 → 模型同名参数整条替换 → 当前思考档位；传输独占键不可被用户层覆盖。生效档位只能由实际阶梯所有者保存：模型有独立阶梯时归模型，否则归厂商，禁止把继承值物化进模型。
  - 违反代价：模型切换后参数或思考强度静默失效；用户配置篡改 messages/model 等传输字段，导致请求失真或供应商拒绝。
  - 强制点：`src/easyTodo.App/Ai/RequestBodyComposer.cs:static`（合并与受保护键）、`src/easyTodo.App/ViewModels/SettingsViewModel.cs:LoadProvider`（有效档位归属）。
  - 代码索引：见 [atlas/features/AI模型配置.md](features/AI模型配置/AI模型配置.md)

- **INV-016** 任务保存失败必须保留内存修改，并通过 `ITodoStore.SaveFailed` 发出故障时的只读 JSON 快照；应用必须显示失败原因并提供导出，导出成功前不得关闭软件；保存失败不得广播 `TasksChangedMessage`。
  - 违反代价：用户看不到保存失败；直接退出丢失未落盘修改；导出旧磁盘数据导致误判已备份。
  - 强制点：`src/easyTodo.Core/Storage/JsonFileStore.cs:LoadAll`（失败事件与快照）、`src/easyTodo.App/App.xaml.cs:OnStartup`（统一通知）、`src/easyTodo.App/Views/SaveFailureDialog.xaml.cs`（导出前禁用关闭）、`src/easyTodo.App/Services/TaskExportService.cs:ExportAsync`（原子导出）。
  - 代码索引：见 [atlas/features/任务模型与存储.md](features/任务模型与存储/任务模型与存储.md)、[atlas/features/任务服务与视图.md](features/任务服务与视图/任务服务与视图.md)

- **INV-017** 软件内部交互必须保持静音；只有桌面右下角的待办提醒在实际显示时播放一次系统提示音，空队列、重复任务和排队提醒不得发声。界面不得使用手写字体。
  - 违反代价：无关操作突然发声影响用户；排队提醒重复响；手写体降低阅读速度。
  - 强制点：`src/easyTodo.App/Views/ReminderPopupWindow.xaml.cs:AddRange`（ShowNext 发声）、`src/easyTodo.App/App.xaml:ReadableFont`（ReadableFont）；测试 `tests/easyTodo.App.Tests/ReminderPopupTests.cs`。
  - 代码索引：见 [atlas/features/提醒调度与托盘常驻.md](features/提醒调度与托盘常驻/提醒调度与托盘常驻.md)、[atlas/features/纸堆主界面/纸堆主界面.md](features/纸堆主界面/纸堆主界面.md)

- **INV-018** 运行日志必须统一使用 Serilog，按日期切片并保留 30 天；调试、操作信息、警告和错误必须使用对应级别，异常必须保留堆栈。日志不得记录 API Key、Bearer Token、配对码或任务标题。
  - 违反代价：WinExe 标准输出不可靠导致问题无日志；自定义文件缺少滚动会持续占满磁盘；敏感信息落盘会随备份或日志分享泄露。
  - 强制点：`src/easyTodo.App/Services/AppLogging.cs:Configure`（目录、按天滚动、30 天保留、10 MB 单文件上限）、`src/easyTodo.App/App.xaml.cs:App`（启动初始化）、`src/easyTodo.App/Services/CrashLogRecovery.cs:BeginSession`（会话标记与系统崩溃记录导入）、`src/easyTodo.App/App.xaml.cs:RestartApp`（退出刷新）。
  - ⚠️ 禁止直接 `Console.WriteLine` 和敏感信息过滤目前依赖代码检查，没有编译期强制。
  - `Environment.FailFast`、原生崩溃、强制结束和断电无法被托管事件捕获，也不会执行 `finally`；不得假设 `OnExit` 一定运行，异常退出信息必须依靠会话标记在下次启动时导入 Windows 事件日志。
  - 代码索引：见 [atlas/features/运行日志.md](features/运行日志/运行日志.md)

- **INV-019** 全局动画必须读取 `PaperMotion`：`StandardDuration` 固定为 300ms，`CurrentDuration` 只保留关闭与完全两档并返回 0/300ms，其他全局动画使用 `Scale`；不得在待办纸切换、详情/当日纸级联、设置资料卷、AI 模型级联、画布展开折叠、详情特效、提醒或组件入口分别写死时长。关闭档必须直接显示最终状态，设置卷开合不得使用 stagger 延长整体过渡。
  - 违反代价：同类交互速度不一致，硬编码动画在关闭档残留，已删除的极速档分支被误恢复。
  - 强制点：`src/easyTodo.App/Infrastructure/PaperMotion.cs:AnimationSpeed`（只含 Off/Full，基准与时长真源）、`src/easyTodo.App/MainWindow.xaml.cs:AnimationMode`（两档切换与各动画入口）、`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs`、`src/easyTodo.App/Views/DetailSheet.xaml.cs`、`src/easyTodo.App/Views/ReminderPopupWindow.xaml.cs`、`src/easyTodo.App/Views/DesktopWidgetWindow.xaml.cs`；`tests/easyTodo.App.Tests/PaperMotionTests.cs`。
  - 代码索引：见 [纸堆主界面](features/纸堆主界面/纸堆主界面.md)、[设置资料卷](features/设置资料卷/设置资料卷.md)、[画布视图](features/画布视图/画布视图.md)
  - 修订缘由：用户要求只保留关闭与完全两个动画档位，删除极速档；原三档决策见 [全局动画三档时长](features/纸堆主界面/decisions/全局动画三档时长.md)（已废弃）。

- **INV-020** 通知只保留近 7 天且不进入同步；待办到期在应用运行中只弹桌面提醒，不立即写通知中心；弹窗显示 5 分钟后仍未完成/延期，或应用未运行时到期，才补写“待办到期”到通知中心（关闭弹窗不取消计时；应用退出前立即补写；启动补偿最多回溯 7 天，补写记录保持未读）。非到期通知只在主窗可见时直接显示，静默通知只增加未读；直接显示的通知在实际弹出时标记已读，打开信纸时也标记已读。通知中心与临时通知在点击外部、窗口尺寸/位置/状态变化、主窗失活或打开设置时关闭。待办逾期发布时必须删除同一任务的待办到期记录；任务完成时必须删除该任务的待办到期与待办逾期记录，任务完成包括本地完成与同步回拉完成，通知来源键对应的提醒/截止时刻已推进（重复滚动、改期、延期、删除提醒）时也必须删除旧记录，其他类型通知与其他任务保留；完成动作按来源决定通知中心是否关闭——按钮下方弹窗来源不打开通知中心，通知中心与信纸来源保持打开。
  - 违反代价：已处理的任务仍留下到期记录、未读数量失真；手机完成同步回电脑后通知仍残留；应用未运行期间错过的提醒丢失；历史通知无限增长或污染其他设备；后台通知突然弹出；弹窗遮挡设置或窗口操作；同一任务同时留下到期与逾期两封。
  - 强制点：`src/easyTodo.App/Services/NotificationService.cs:AppNotification`（7 天清理与本地存储）、Publish 内逾期删除同任务到期、`DeleteTaskReminders`（完成动作删除两类记录）、`DeleteStaleTaskReminders`（批量清理失效记录）、`src/easyTodo.App/Services/TaskReminderCleanup.cs:IsStale`（完成或来源键不匹配判定）、`src/easyTodo.App/MainWindow.xaml.cs:RemoveStaleTaskReminders`（订阅 TasksChangedMessage 与启动清理）、`src/easyTodo.App/App.xaml.cs:OnStartup`（ReminderDue 只弹窗）、`src/easyTodo.App/Services/ReminderScanPolicy.cs:ReminderScanPolicy`（启动/运行窗口判定）、`src/easyTodo.App/Views/ReminderPopupWindow.xaml.cs:DismissAsync`（关闭补写）、`src/easyTodo.App/MainWindow.xaml.cs:OnGlobalPreviewMouseDownForNotification`（普通通知弹出与关闭策略）、`NotificationActionOrigin` / `ExecuteNotificationAction`（来源路由）、`src/easyTodo.App/Views/NotificationCenter.cs:Refresh`（列表与已读更新，记录消失时重建）、`src/easyTodo.App/Views/NotificationCenter.cs:LayoutCards`（打开信纸）。
  - 代码索引：见 [通知中心](features/通知中心/通知中心.md)、[提醒调度与托盘常驻](features/提醒调度与托盘常驻/提醒调度与托盘常驻.md)
  - 修订缘由：补充同步回拉完成、重复任务滚动、改期/延期后的失效提醒清理，决策见 [通知记录按任务收敛](features/通知中心/decisions/通知记录按任务收敛.md)。

- **INV-021** 同步状态只能由真实同步会话回调驱动，禁止用本地保存后的定时器伪造“同步中/已同步”；会话获取、dirty 标记与退出补发必须原子，退出边界不得丢失变更。
  - 违反代价：用户误以为已同步；失败被隐藏；会话边界变更只能等待心跳，延长收敛时间。
  - 强制点：`src/easyTodo.Sync/Client/SyncClientHostedService.cs:TriggerSync`（Interlocked/Volatile 会话与 dirty 补发）、`src/easyTodo.App/ViewModels/TaskListViewModel.cs:UpdateSyncStatus`（真实状态展示）。
  - 代码索引：见 [atlas/features/局域网同步.md](features/局域网同步/局域网同步.md)

- **INV-022** 提醒延期必须经 `TodoService.SnoozeReminderAsync` 直接增加当前 `ReminderAt`，不得使用会按提醒规则重算的普通 `UpdateAsync`；延期不修改截止时间、提醒规则或重复规则。
  - 违反代价：延期值被覆盖或清空，用户关闭提醒后仍按原时间再次触发。
  - 强制点：`src/easyTodo.Core/TodoService.cs:UpdateAsync`（专用写入口）、`src/easyTodo.App/Services/ReminderScheduler.cs:ScanAsync`（桌面提醒与通知中心共用入口）。
  - 代码索引：见 [atlas/features/提醒调度与托盘常驻.md](features/提醒调度与托盘常驻/提醒调度与托盘常驻.md)、[atlas/features/通知中心.md](features/通知中心/通知中心.md)

- **INV-023** WPF 数值动画完成或控件卸载时必须释放动画时钟；布局动画不得长期保留 `HoldEnd`，带延迟的动画使用关键帧保留等待段，列表重建前停止卡片动画。
  - 违反代价：已完成的高度/位置动画继续参与后续布局，造成滚动偏移重置等顺序相关回归。
  - 强制点：`src/easyTodo.App/Views/NotificationEnvelope.cs:ApplyOverdueEmphasis`（`AnimateDouble` 使用 `FillBehavior.Stop`）、`src/easyTodo.App/Views/NotificationEnvelope.cs:OnSecondaryClick`（`StopAnimations`）、`src/easyTodo.App/Views/NotificationCenter.cs:Refresh`（重建前停止动画）。
  - 代码索引：见 [atlas/features/通知中心.md](features/通知中心/通知中心.md)

- **INV-024** 全部同步能力必须集中在单一 `easyTodo.Sync` 模块；App/UI/具体存储不得承载协议、配对、发现、SSE、防抖、LWW、游标或会话逻辑，Sync 模块不得反向依赖 App、WPF、WinForms 或具体存储。
  - 违反代价：未来迁移到云端时需要同时抽取多个项目并复制协议/裁决逻辑，产生双份实现、行为漂移和难以排查的耦合。
  - 强制点：目标项目引用图与架构测试；`easyTodo.Sync.csproj` 只允许引用 `easyTodo.Core` 和同步基础库，App 仅通过 Sync 暴露的端口交互。
  - ✅ 2026-12-02 已落地桌面端：旧 Core/Sync 协议、`SyncServer`、`Client` 已删除；`easyTodo.Core` 改为 `net10.0`；Android 客户端尚未实现。
  - 代码索引：见 [局域网同步](features/局域网同步/局域网同步.md)、[局域网同步 v2 桌面端落地](decisions/局域网同步v2桌面端落地.md)

- **INV-025** 禁止在 `TextBox.TextChanged` 或输入法组合事件处理栈内同步改写 `TextBox.Text` 或切换焦点；批量文本输入后的截断、拆分必须延迟到当前输入事件结束后执行，并在提交前用纯函数再计算一次。
  - 违反代价：WPF `TextStore` 在输入法组合结束阶段检测到内部不变量被破坏，调用 `Environment.FailFast` 直接终止进程；`DispatcherUnhandledException`、`AppDomain.UnhandledException` 与应用日志都来不及执行。
  - 强制点：`src/easyTodo.App/Views/TaskComposerOverlay.xaml.cs:OnTitleTextChanged`（`OnTitleTextChanged` 只安排拆分）、`:175`（延迟到 `DispatcherPriority.Background`）、`:214`（`SplitOverflow` 纯函数）、`:417`（提交前同步拆分）；测试 `tests/easyTodo.App.Tests/TaskComposerTitleLimitTests.cs`、`tests/easyTodo.App.Tests/TaskComposerTests.cs`。
  - 代码索引：见 [atlas/features/添加待办.md](features/添加待办/添加待办.md)、[pitfalls/2026-12-06-输入法批量提交触发WPF-FailFast闪退.md](pitfalls/输入法批量提交触发WPF-FailFast闪退.md)

- **INV-026** 后台任务与启动阶段的失败不得静默丢弃：`TaskScheduler.UnobservedTaskException` 必须发布系统错误通知而不只写日志；`Task.Run` / `RunAsync` 等 fire-and-forget 调用必须自带异常观察（try/catch 或 fault 续接）；需要确认结果的后台服务（主机 Kestrel 绑定端口）必须 `await` 启动结果并可上报失败。
  - 违反代价：端口被占用或无权限绑定时主机静默不可用，用户只看到同步一直不工作，日志之外没有任何提示（2026-12-12 实测 WSAEACCES 10013）。
  - 强制点：`src/easyTodo.App/App.xaml.cs`（`UnobservedTaskException` 发布通知）、`src/easyTodo.Sync/Server/SyncServerHostedService.cs`（`await _app.StartAsync` + `ServerStartFailed`）、`src/easyTodo.App/Infrastructure/Sync/TodoStoreSyncAdapter.cs`（fault 续接）。
  - 代码索引：见 [运行日志](features/运行日志/运行日志.md)、[Kestrel 绑定失败被未观察任务吞掉](pitfalls/Kestrel绑定失败被未观察任务吞掉.md)

- **INV-027** 主窗内容缩放必须由 `UiScalePolicy.Compute` 计算 `CurrentUiScale` 并经 `RootGrid.LayoutTransform` 应用；所有主窗布局计算必须使用缩放后的逻辑尺寸 `LayoutWidth`/`LayoutHeight` 或等价换算，独立 HWND 弹层必须按 `CurrentUiScale` 同步缩放与定位，不得直接拿窗口外层 `ActualWidth`/`ActualHeight` 当布局坐标。
  - 违反代价：高分辨率下主窗纸张与弹层错位，搜索弹层、通知信纸或时间弹层宽度与位置偏移一个缩放倍数。
  - 强制点：`src/easyTodo.App/Infrastructure/UiScalePolicy.cs:Compute`、`src/easyTodo.App/MainWindow.xaml.cs:ApplyUiScale`、`src/easyTodo.App/MainWindow.xaml.cs:LayoutWidth`、`src/easyTodo.App/MainWindow.xaml.cs:ConfigureNotificationPopupPlacement`、`src/easyTodo.App/Views/TitleSearchBox.cs:ContentScale`、`src/easyTodo.App/Views/NotificationCenter.cs:LayoutScale`、`src/easyTodo.App/Views/TaskComposerOverlay.xaml.cs:PositionTimePickerPopup`、`src/easyTodo.App/Views/DetailSheet.xaml.cs:PositionTimePickerPopup`；`tests/easyTodo.App.Tests/UiScalePolicyTests.cs`。
  - 代码索引：见 [纸堆主界面](features/纸堆主界面/纸堆主界面.md)、[添加待办](features/添加待办/添加待办.md)、[任务详情](features/任务详情/任务详情.md)、[通知中心](features/通知中心/通知中心.md)
  - 决策依据：[高分屏全局等比缩放](features/纸堆主界面/decisions/高分屏全局等比缩放.md)

- **INV-028** 窗口最小尺寸由 `WindowMinSizePolicy.Compute(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height)` 计算，期望下限为 365.5×500.5，屏幕装不下时必须按工作区夹取，窗口化后的最小尺寸不得超过当前屏幕工作区。
  - 违反代价：高缩放比或小屏幕下窗口最小高度超过屏幕高度，窗口无法完整放进屏幕。
  - 强制点：`src/easyTodo.App/Infrastructure/WindowMinSizePolicy.cs:Compute`、`src/easyTodo.App/MainWindow.xaml.cs:MainWindow`（构造时设置 MinWidth/MinHeight）；`tests/easyTodo.App.Tests/WindowMinSizePolicyTests.cs`。
  - 代码索引：见 [纸堆主界面](features/纸堆主界面/纸堆主界面.md)
  - 决策依据：[窗口最小尺寸按屏幕工作区夹取](features/纸堆主界面/decisions/窗口最小尺寸按屏幕工作区夹取.md)

## 修订缘由

- 原「HeaderBar 双宿主」具体场景随胶囊最小化改版删除，约束保留为通用规则。
- 补充 FailFast/原生崩溃无法捕获的边界，以及会话标记与系统崩溃记录导入。
- 到期提醒改为运行中只弹桌面提醒；未处理关闭或应用未运行才补写通知中心，启动补偿回溯 7 天。
- 逾期发布删除同任务待办到期，完成任务删除两类记录，完成动作按 Toast/Center/Letter 来源决定通知中心是否关闭；决策见 [decisions/2026-12-08-通知记录按任务收敛.md](features/通知中心/decisions/通知记录按任务收敛.md)。
- 补写触发改为弹窗显示 5 分钟后仍未处理；关闭弹窗不立即补写，退出前立即补写；决策见 [decisions/2026-12-12-到期提醒五分钟延迟进入通知中心.md](decisions/到期提醒五分钟延迟进入通知中心.md)。
- 动画档位收敛为关闭与完全两档，删除极速档；原三档决策标记已废弃，新决策见 [全局动画关闭与完全两档](features/纸堆主界面/decisions/全局动画关闭与完全两档.md)。
- 补充同步回拉完成、重复滚动、改期/延期后的失效通知清理，完成判定收敛到 `TaskReminderCleanup`；决策见 [通知记录按任务收敛](features/通知中心/decisions/通知记录按任务收敛.md)。
- 新增高分屏全局等比缩放与窗口最小尺寸工作区夹取约束，避免高分辨率下纸张与弹层比例不一致、小屏最小高度超过屏幕；决策见 [高分屏全局等比缩放](features/纸堆主界面/decisions/高分屏全局等比缩放.md) 与 [窗口最小尺寸按屏幕工作区夹取](features/纸堆主界面/decisions/窗口最小尺寸按屏幕工作区夹取.md)。
