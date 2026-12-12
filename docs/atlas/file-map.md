# 文件 → 功能反查表

最后校验：2026-12-13

> 只收录有业务含义的源文件。表格是唯一数据源；目录树由 project-atlas-write 的 render-file-map-tree.sh 生成，不要手改。

## 按目录浏览

<!-- file-tree:start -->
```text
src/
├── easyTodo.App/
│   ├── Ai/
│   │   ├── AiConfigFileService.cs — [AI模型配置] 原子保存、明文 Key 加密迁移、解密与主密钥轮换（次：AI任务生成）
│   │   ├── AiDueAtPolicy.cs — [AI任务生成] AI 截止时间归一纯函数：无明确时刻统一当日 09:00，模型缺日期时回退本地日期
│   │   ├── AiModelListClient.cs — [AI模型配置] OpenAI 兼容 GET /models、连接测试、15 秒超时与错误反馈
│   │   ├── AiRecurrencePolicy.cs — [AI任务生成] AI 重复规则归一纯函数：模型值优先，缺失或无法识别时回退本地重复词
│   │   ├── AiReminderPolicy.cs — [AI任务生成] AI 提醒归一纯函数：本地明确提醒优先；否则有截止时间默认准时，无截止时间不提醒
│   │   ├── AiTaskGenerator.cs — [AI任务生成] 当前厂商/模型请求、标题与细节输入、response_format 格式降级、AI JSON 逐条写入 details、截止时间/重复规则/提醒归一、先后任务 prerequisiteIndexes 解析并写入前置关系、本地解析降级；HttpClient 直连，不引入 Microsoft.Extensions.AI（次：AI模型配置）
│   │   ├── ApiKeyCipher.cs — [AI模型配置] AES-256-GCM 与 32 字节主密钥生成
│   │   ├── CredentialStore.cs — [AI模型配置] Windows 凭据主密钥、命名账户、归属校验与本机持久化
│   │   ├── PromptBuilder.cs — [AI任务生成] 系统提示词、东八区时间上下文、标题与细节用户消息、结构化输出 Schema；要求提炼标题，按【地点】【时间】【事件】标注实际存在的信息、原样引用原文，缺时刻默认 09:00，并按重复词填写 recurrence；禁止汇总父任务，先后独立任务用 prerequisiteIndexes 表达前置关系
│   │   ├── ProviderCatalog.cs — [AI模型配置] 配置收敛、旧字段兼容、默认值与明文迁移标记
│   │   ├── ProviderModels.cs — [AI模型配置] schema v2 厂商/认证/模型/阶梯配置与内置模板（次：AI任务生成）
│   │   └── RequestBodyComposer.cs — [AI模型配置] 厂商/模型/档位分层合并与传输保护键（次：AI任务生成）
│   ├── App.xaml — [纸堆主界面] 应用级色板、常规字体、标题栏圆角按钮与分段控件、纸张边框 Tooltip 样式（次：设置资料卷）
│   ├── App.xaml.cs — [纸堆主界面] Host 组装与 Serilog；会话标记与异常退出恢复；退出原因；未观察任务异常发布系统错误通知、底层严重异常；启动前订阅 ReminderDue/ReminderMissed/TaskOverdue/ScanFailed；到期运行中只弹桌面提醒并起 5 分钟延迟补写，启动补偿与退出前补写通知中心；全局异常与保存失败通知（携带异常全文）；同步主机端口绑定失败回调发布通知；同步设备 GUID 生成、SyncOptions 工厂、事务型任务存储与同步适配器注册；注册 `DesktopZOrderService` 单例供可见性服务使用；托盘显示主窗、配对码、重启与关闭接线；Host 启动后触发自动更新检查（次：通知中心、提醒调度与托盘常驻、快捷键、AI模型配置、设置资料卷、运行日志、自动更新、局域网同步、桌面组件）
│   ├── Infrastructure/
│   │   ├── ArtBrushes.cs — [纸堆主界面] 噪点 / 桌纹 / 横线纸 / 手裁轮廓 / 折角 / 撕边胶带 / 双线圈 / 白板点阵 / 便利贴磁贴 + 阴影同形烘焙（次：任务详情）
│   │   ├── CubicBezierEase.cs — [纸堆主界面] 纸张 / 纸条缓动曲线
│   │   ├── PaperMotion.cs — [纸堆主界面] 完全动画基准 300ms；关闭/极速/完全三档时长与全局动画缩放（次：设置资料卷、任务详情、画布视图）
│   │   ├── PaperShadowUpdater.cs — [纸堆主界面] 纸张阴影延迟刷新：尺寸变化合并为最后一次任务，停止变化 120ms 后重烘阴影（次：任务详情、日历视图、画布视图）
│   │   ├── Sync/
│   │   │   ├── PortOccupancy.cs — [局域网同步] 端口占用检测：查 IPv4 TCP 连接表拿占用进程名，独占绑定兜底；提示文案与表解析纯函数（次：设置资料卷）
│   │   │   ├── SyncClientBridge.cs — [局域网同步] `TasksChangedMessage`（忽略 `FromSync`）与网络恢复转发给同步客户端
│   │   │   ├── SyncHostPort.cs — [局域网同步] 本机同步地址显示与端口校验纯函数：`IP:port` 拼接、1–65535 范围校验（次：设置资料卷）
│   │   │   ├── SyncTaskRepository.cs — [局域网同步] 事务型任务存储：发件箱先写、任务表后写、远端写锁、启动补写、升级登记全部任务、首次合并登记全部任务（次：任务模型与存储）
│   │   │   ├── SyncUiService.cs — [局域网同步] 设置页与托盘的同步门面：配对/连接/断开/设备撤销/候选刷新、设备改名、本机 IP 与端口读写、手动同步；首次合并登记全部本地任务，以主机为准清空发件箱；只暴露在线 `ConnectedDevices`（次：设置资料卷）
│   │   │   └── TodoStoreSyncAdapter.cs — [局域网同步] `ITodoStore` → `ISyncTaskStore`/`ISyncOperationStore` 适配；远端写入后刷新 TodoService 缓存；后台刷新任务失败挂 fault 续接
│   │   ├── TaskSearchOrder.cs — [纸堆主界面] 标题搜索框与放置面板共用的候选口径：标题包含匹配（空查询匹配全部）+ 统一排序（未完成优先 → 截止时间近 → 最近更新，未定时排在有时限之后）（次：画布视图）
│   │   ├── WidgetTaskFilter.cs — [桌面组件] 组件任务范围纯函数：未删除 + Active + 到期日 = 今天，按 DueAt 排序
│   │   ├── WidgetVisibilityPolicy.cs — [桌面组件] 组件可见性与抬升判定纯函数：`ShouldShow`（显示范围 + 前台是否为桌面 + 是否显示桌面）、`ShouldDeferHide`（是否走隐藏延迟）、`ShouldRaise`（是否把窗口抬回上层）
│   │   └── WindowTaskViewSupport.cs — [通知中心] 去掉浮层 WS_EX_TOOLWINDOW 并挂主窗 owner，使 Popup 与信纸随主窗在任务视图分组与隐藏
│   ├── MainWindow.xaml — [纸堆主界面] 桌面场景容器 `DeskScene`（木纹/装饰/纸堆，设置开卷时作为背景快照的截取范围）与标题栏（左侧无框图标、右侧无边框满高按钮）、飞纸条、撤销纸条层级（次：设置资料卷）
│   ├── MainWindow.xaml.cs — [纸堆主界面] 自绘标题栏（同步芯片：箭头图标 + 上次同步时间 + 点击手动同步与旋转反馈、三档动画分段控件、通知与设置图标、无边框满高系统按钮与最大化反向外扩）、通知入口/队列/弹窗定位/Window 类级关闭处理器/`ParentSafely` 兼容 Run 的父级遍历/标题栏非客户区 HWND 钩子/失活关闭/延期与日志动作/弹窗点击打开通知中心/复制报错动作/按 Toast/Center/Letter 来源执行完成动作（弹窗来源不打开通知中心）/已删除纸清空按钮、搜索与资料卷（搜索默认只列未完成 + 截断与已完成提示行）、画布放置面板（输入过滤 + 最近放置置顶 + 已完成折叠）、布局引擎、resize Render 合并与无动画布局、级联关闭、列表/日历/画布、详情路由、列表删除范围弹窗与单条或整批撤销、快捷键与中央输入区、设置开卷背景快照与恢复（次：通知中心、日历视图、画布视图、任务详情、设置资料卷、快捷键、AI任务生成、局域网同步）
│   ├── Program.cs — [自动更新] WPF 入口，首先执行 Velopack 启动钩子
│   ├── Services/
│   │   ├── AppLogging.cs — [运行日志] Serilog 配置：日志目录、按天滚动、30 天保留、10 MB 单文件上限和退出刷新
│   │   ├── AppRestart.cs — [提醒调度与托盘常驻] 重启参数识别与 dotnet/exe 启动命令构造
│   │   ├── AutoStartService.cs — [设置资料卷] 开机自启动：当前用户 Run 键写入/删除、启动命令构造纯函数；启动时按设置对账（次：运行日志）
│   │   ├── CanvasLayoutStore.cs — [画布视图] canvas-layout.json 持久化
│   │   ├── CrashLogRecovery.cs — [运行日志] 会话标记、上次异常退出检测、Windows 事件日志崩溃记录导入、查询与标记解析纯函数
│   │   ├── DesktopZOrderService.cs — [桌面组件] ZposDesktop 1.1.0 原生库封装：初始化、注册/注销窗口、读取显示桌面状态、桌面状态回调；库缺失或入口异常时整体降级为无操作
│   │   ├── DueNotificationDelay.cs — [通知中心] 到期提醒 5 分钟延迟补写判定纯函数：任务仍活动、未删除且 ReminderAt 未变化才发布（次：提醒调度与托盘常驻）
│   │   ├── ExitReason.cs — [运行日志] 退出原因枚举、中文文案与会话结束原因映射纯函数
│   │   ├── ForegroundWatcher.cs — [桌面组件] 前台监听（事件 → 500ms 轮询降级）+ 桌面壳类名判定；`PollOnce` 供可见性服务每秒对账；不判定 Win+D 显示桌面（由 `DesktopZOrderService` 补齐）；Stop 清理钩子、轮询与去重状态（次：运行日志）
│   │   ├── HotkeyService.cs — [快捷键] 六动作可改绑表 Actions（含 task.create 默认空格）/ Matches 命中 / Bind 冲突校验落盘 / RegisterHotKey 系统级热键（次：设置资料卷）
│   │   ├── NotificationService.cs — [通知中心] 六种通知类型、主/附加动作、7 天清理、来源去重、已读状态、删除全部、原子保存、发布时刻 PublishedAt、异常全文 Detail；逾期发布删除同任务待办到期，`DeleteTaskReminders` 按任务删除两类提醒
│   │   ├── PageNavigationService.cs — [快捷键] 当前层页面数字直达：七张待办纸与五卷设置资料、默认数字与自定义数字合并、同层唯一冲突校验、顶部数字行/小键盘映射、settings.json `PageHotkeys` 持久化与重置（次：纸堆主界面、设置资料卷）
│   │   ├── ReminderNotifications.cs — [通知中心] 待办到期通知标题、消息、来源键与业务时间构造；5 分钟延迟补写、退出补写与启动补偿共用（次：提醒调度与托盘常驻）
│   │   ├── ReminderScanPolicy.cs — [提醒调度与托盘常驻] 启动补偿 7 天写通知中心、运行中 24h 弹桌面提醒、超出窗口跳过的纯函数判定（次：通知中心）
│   │   ├── ReminderScheduler.cs — [提醒调度与托盘常驻] 到期/逾期/扫描失败扫描；启动补偿触发 ReminderMissed、周期扫描触发 ReminderDue；SnoozeAsync 调用 TodoService.SnoozeReminderAsync（次：通知中心）
│   │   ├── SettingsStore.cs — [桌面组件] settings.json：组件启用/显示范围/置顶、通知即时弹出、自动更新检查、开机自启动、快捷键与页面数字；同步设备 GUID/设备名/StoreId/主机地址/主机端口/手动断开；旧组件可见性字段迁移；NaN 坐标持久化（次：通知中心、快捷键、自动更新、局域网同步、设置资料卷）
│   │   ├── TaskExportService.cs — [任务模型与存储] 将保存失败只读快照原子写入用户选择的 JSON 文件
│   │   ├── TombstonePruneService.cs — [局域网同步] 30 天墓碑物理清理（启动+24h）（次：提醒调度与托盘常驻）
│   │   ├── TrayIconService.cs — [提醒调度与托盘常驻] 托盘图标（Assets/app.ico 按 SM_CXSMICON 取帧，失败回退系统默认）+ 菜单（显示主窗/配对码/关闭软件/重启软件）（次：通知中心、局域网同步）
│   │   ├── TrayMenuText.cs — [提醒调度与托盘常驻] 托盘菜单文案纯函数：配对码动态文本与无括号弹窗说明（次：局域网同步）
│   │   ├── UpdateService.cs — [自动更新] Velopack 更新服务：固定 GitHub 源、24 小时自动检查、手动检查/下载/应用重启、状态与进度；`ActionState`/`AvailableVersion` 供关于页按钮文案；更新重启登记退出原因并清理会话标记（次：设置资料卷、运行日志）
│   │   ├── WidgetLog.cs — [桌面组件] 桌面组件诊断入口，内部转 Serilog Debug，文案为中文可读句（次：运行日志）
│   │   └── WidgetVisibilityService.cs — [桌面组件] 组件启用/关闭生命周期、显示范围策略与隐藏去抖；接入桌面状态回调（显示桌面期间强制显示并还原）、系统事件与每秒对账后的 Z 序抬升
│   ├── Update/
│   │   └── VelopackWiring.cs — [自动更新] Velopack 启动钩子配置，关闭启动时自动应用已下载更新
│   ├── ViewModels/
│   │   ├── CalendarViewModel.cs — [日历视图] 骨架占位 VM
│   │   ├── CanvasViewModel.cs — [画布视图] 画布投影（两类边）/ 连线写前置边+按边类型断开 / 放置（分步家族整族 StepFamilyIds + PlaceMany + CreateAsync，2026-11-22 起新建识别重复词自动设重复类型）/ 重置；任务变化广播切回 UI 线程刷新（次：分步任务与父子关系）
│   │   ├── DetailViewModel.cs — [任务详情] 详情 VM（500ms 防抖 + 回显属性 + 时间线 + 线路布局 ApplyRailLayout→RailColumn/RailEdgeLanes）；任务变化广播切回 UI 线程刷新（次：分步任务与父子关系）
│   │   ├── NewTaskDraft.cs — [添加待办] 中央输入区数据：标题、细节、截止时间、提醒与重复规则
│   │   ├── OverdueGroupPolicy.cs — [纸堆主界面] 「逾期」分组判定纯函数：未删除、活动且实际展示时间早于当前时刻（次：任务服务与视图）
│   │   ├── SettingsViewModel.cs — [AI模型配置] 同步/AI/组件/通知/自动更新/开机自启动设置状态与存档；AI 厂商/模型草稿、连接测试、模型列表隔离、四列参数与思考表格、首个档位默认生效、ModelActiveLevelId（次：通知中心、局域网同步、桌面组件、设置资料卷、自动更新）
│   │   ├── SyncStatusText.cs — [局域网同步] 同步芯片文案纯函数：按 `SyncPhase` 与最近成功时间生成阶段文案（次：纸堆主界面）
│   │   ├── TaskItemViewModel.cs — [纸堆主界面] 条目 VM + 芯片（stepidx = 分步序号「i/N」；时间芯片不再区分逾期红色，2026-12-12；dueOverride/EffectiveDue 虚拟实例显示时间 + WeekGroup 按行分组；时间文案按本地时区显示）（次：分步任务与父子关系）
│   │   └── TaskListViewModel.cs — [纸堆主界面] 视图切换、五视图数据、前置过滤（同步回拉的悬空前置跳过）、未定时当前步骤折叠、逾期分类 OverdueItems（2026-12-12，TaskListViewModel 切回 UI 线程刷新）、详情路由、单条与整批撤销、当日纸、本地时区时间显示、清空已删除；`DependentCount` / `DeleteAsync` 返回墓碑集合 / `RestoreAsync(ids)` 整批恢复；同步芯片接线（保留最近成功时间并调用 `SyncStatusText.Format`，任务变化不再重置文案）（次：局域网同步、分步任务与父子关系、日历视图、任务服务与视图）
│   └── Views/
│       ├── CalendarView.xaml.cs — [日历视图] 独立日历视图壳（占位，主窗当前代码构建）
│       ├── CanvasView.xaml.cs — [画布视图] 独立画布视图壳（占位，主窗当前代码构建）
│       ├── ChainCanvasSheet.xaml.cs — [画布视图] 画布背纸控件 xaml + 子树投影 / 自动布局 / 拖拽 / 连线事件 / 展开钮 / 级联左侧导航 / 窄窗紧凑头部 / 「＋ 放置任务」 / 自动布局 / 拖拽 / 连线事件 / 展开钮 / 「＋ 放置任务」+ PlaceTask 手动放置（会话级 _extraIds，2026-11-22）（次：分步任务与父子关系、任务详情）
│       ├── DaySheet.xaml.cs — [日历视图] 当日纸控件 xaml + 活页纸壳外观 / 收回事件 / 级联左侧导航（任务行由主窗 BuildItemRow 注入）（次：纸堆主界面）
│       ├── DesktopWidgetWindow.xaml.cs — [桌面组件] 桌面小组件窗口（单行任务/相对提醒/分步折叠/圆圈完成/5行滚动/图钉置顶/主页按钮/胶囊最小化+拖拽/DIP 换算）；任务范围调用 `WidgetTaskFilter.TodayCandidates`（只今日到期）；`Handle`、`RaiseToTop(置顶)` 与 `EnsureRestored()` 供可见性服务抬升与还原
│       ├── DetailSheet.xaml.cs — [任务详情] 详情纸控件 xaml + 作文纸四形态 / 完成盖章 / 删除盖章 / 三格弹层（子树来源放行；时间格使用 PaperDateTimePicker 纸面月历与双表盘）/ 集合重建重挂 ItemsSource（行容器跟随广播刷新）/ ⇄画布切换钮 / git-graph 图道（线路驱动逐边路径 DrawRailPaths + 回退车道驱动，rail 列宽随车道数加宽）+ 圆圈点击 + 级联左侧导航（主窗实例化两张）（次：纸堆主界面、分步任务与父子关系）
│       ├── HighlightTextBox.cs — [添加待办] 带解析高亮的输入框：Adorner 按 Tokens 画时间/提醒/重复底色框，首尾插入点合成字符矩形，不改写文本（次：中文时间解析）
│       ├── NotificationCenter.cs — [通知中心] 428px 紧凑通知列表、全部/未读筛选、全部已读、删除全部、隐藏滚动条、单封直接展开、视口至少一封展开高度、无间距紧接、即时悬浮、按目标布局解析悬停、独立信纸请求；内嵌信纸的统一说明副标题、逾期「仍未完成」印章、按钮间距与异常全文滚动块；系统错误异常首行与全文同一滚动块、上报时间日期在时间右侧、REGISTERED 行上移；记录消失时重建列表
│       ├── NotificationEnvelope.cs — [通知中心] 380×152/224 信封、六类类型色、航空条纹、齿孔邮票、邮戳、条码、头部未读印章（时间左侧并留间距）、头部发布时间、逾期标题半高高亮（字号 18/23，位于类型名与截止时间中点）、系统错误副标题/异常首行摘要/复制报错按钮；内容列左缘 34px；无左侧类型长条与取走盖章
│       ├── NotificationLetterWindow.cs — [通知中心] 独立信纸窗口、固定最终大小、内容从信封矩形扩展/缩回、打开时置顶于通知中心、通知正文与动作、应用失活关闭、随主窗归组
│       ├── PaperCalendar.xaml.cs — [添加待办] 纸面月历：月份切换、日期选择与当前月高亮（次：任务详情）
│       ├── PaperDateTimePicker.xaml.cs — [添加待办] 纸面时间选择器：月历、小时/分钟表盘、删除时间与相对时间快捷按钮；选择、清空与窗口定位（次：任务详情）
│       ├── PaperDial.xaml.cs — [添加待办] 纸面表盘：24 小时与 60 分钟选择、键盘操作（次：任务详情）
│       ├── PaperInputDialog.cs — [设置资料卷] 纸面输入弹窗：标题/说明/输入框/错误提示/确定取消，实时校验与回车/Esc（次：局域网同步）
│       ├── RecurrenceDeleteDialog.xaml.cs — [任务详情] 删除重复任务三选模态对话框（仅当前/未来所有/全部）
│       ├── ReminderPopupWindow.xaml.cs — [提醒调度与托盘常驻] 到期提醒弹窗：队列、正式类型、去斜纹、放大字号、三档动画、标题区盖章与实际显示音效（次：通知中心）
│       ├── SaveFailureDialog.xaml.cs — [任务模型与存储] 保存失败原因、未保存警告、导出与退出流程；关闭软件时登记退出原因（次：运行日志）
│       ├── SettingsDocumentsOverlay.cs — [设置资料卷] 五卷不透明档案纸与固定槽位 / 正文隐藏滚动条的 ScrollViewer / 四孔打孔带、档号、回形针、公文双线、方格表单 / 预览打孔带与「资料 · 0X」编号及静态骨架 / 纸片按钮与启用状态 / 同步连接页（角色两段式、本机设备与左边框按钮单元格、只读本机 IP + 修改端口弹窗、在线设备列表无刷新、设备改名、发现与连接）与桌面组件页 / 关于卷通知、更新按钮状态、开机自启动、程序目录与数据目录复制 / 设备变化只重建列表区域 / 醒目页眉提示 → 内联编辑、防抖与滚动恢复 / AI 厂商与模型级联 / 快捷键双列滚动索引 / 设置检索 MatchEntries（次：快捷键、AI模型配置、局域网同步、桌面组件、自动更新）
│       ├── SheetView.xaml.cs — [纸堆主界面] 单张纸控件 xaml + 纸壳（手裁/台历/白板/活页纸）+ PlayFlip 目标纸张翻转 + 窄屏字号与预览标题字距（次：日历视图）
│       ├── StepDeleteDialog.xaml.cs — [分步任务与父子关系] 列表删除分步待办的二选弹窗（删除当前待办和后置待办 / 只删除当前待办 / 取消；无标题栏与外框，正文加粗回显当前待办与后置待办数）（次：纸堆主界面）
│       ├── StepDependencyDialog.xaml.cs — [任务详情] 分步虚线圆圈三选弹窗（连同前置一起完成 / 仍要完成 / 取消；无标题栏与外框，纸面渐变底，标题、正文、按钮文字居中，正文加粗回显当前待办与未完成前置数）（次：分步任务与父子关系）
│       ├── StepViews/
│       │   ├── StepGraphView.xaml.cs — [分步任务与父子关系] 图形视图占位（由画布承载能力）
│       │   └── StepTimelineView.xaml.cs — [分步任务与父子关系] 时间线视图占位（未接线）
│       ├── TaskComposerOverlay.xaml.cs — [添加待办] 中央添加待办输入区：时间/提醒/重复、PaperDateTimePicker 弹层与窗口定位、标题/细节、多行粘贴、Enter/Shift+Enter、AI 处理中状态；提醒/重复下拉框与时间按钮同款纸片样式，字段标题 24×28 居中，标题/细节占位提示；解析命中词换算到两个 HighlightTextBox；标题溢出按输入法组合状态延迟拆分，提交前同步拆分；组合与拆分面包屑日志（次：纸堆主界面、快捷键、AI任务生成、运行日志、中文时间解析）
│       ├── TaskListView.xaml.cs — [纸堆主界面] 独立列表视图壳（占位，主窗当前代码构建）
│       ├── TimeConflictDialog.xaml.cs — [任务详情] 时间顺序冲突弹窗（Show 时间修改 / ShowConnect 画布连线：取消[默认]/强制执行，2026-11-22）（次：画布视图、分步任务与父子关系）
│       ├── TitleSearchBox.cs — [纸堆主界面] 标题栏中央搜索框：28px 高、4px 圆角；待办/设置条目双模式检索 + ↑/↓ 高亮与 Enter 激活统一走 HandleNavKey（窗级 + 弹层双隧道，焦点在何处都能选）；底部提示行 `SearchFooter` 只显示、不参与导航，可带点击（次：设置资料卷）
│       └── TrackingTextBlock.cs — [添加待办] 表盘数字沿圆形排列的文字绘制控件
├── easyTodo.Core/
│   ├── Abstractions/
│   │   ├── IConflictResolver.cs — [局域网同步] 裁决抽象（云端替换点）
│   │   ├── ITodoService.cs — [任务服务与视图] 服务接口；AddAsync 支持 title/dueAt/parentId/kind/note/ct；DeleteAsync 支持 includeDependents 并返回墓碑 id 集合
│   │   └── ITodoStore.cs — [任务模型与存储] 存储接口 + SaveFailed/TaskSaveFailure（阶段、路径、异常、任务数、只读 JSON 快照）；`IFullTaskStore` 供墓碑物理清理等本地权威全量写（次：局域网同步）
│   ├── Models/
│   │   └── TodoTask.cs — [任务模型与存储] 权威模型（第 4 章）
│   ├── Relations/
│   │   ├── PrerequisiteGraph.cs — [分步任务与父子关系] 前置要求 DAG 纯函数：校验(2026-11-21 放宽为任意两任务) / 传递闭包+反向后置闭包 / 就绪分层 LayerTopologicalOrder / 等 N 项(直接前置∪祖先链) / 拓扑排序
│   │   ├── RailLayout.cs — [任务详情] 图道线路驱动车道布局纯函数（2026-11-21 迁移 NextTodo rail.ts）：行序+边 → 任务列/边车道；place 逐行贪心（扇出/扇入共享，4 策略取交叉最少）+ 超 maxLanes 剪枝返回 null
│   │   ├── StepCurrentSelector.cs — [桌面组件] 当前步骤推导纯函数（前置感知：首个前置全完成的 Active，回退首个 Active）；桌面组件折叠行、当日纸/日历与未定时列表折叠共用；`CollapseToCurrentSteps` 负责列表行替换与后续步骤隐藏（次：分步任务与父子关系、日历视图、任务服务与视图）
│   │   └── TaskRelationValidator.cs — [分步任务与父子关系] 单父树校验 / 禁环 / 级联（前置 DAG 校验在 PrerequisiteGraph）
│   ├── Scheduling/
│   │   ├── HolidayApiClient.cs — [提醒调度与托盘常驻] 官方节假日 API 客户端（apisbo 按年拉取，10 秒超时）（次：任务服务与视图）
│   │   ├── HolidayCalendar.cs — [提醒调度与托盘常驻] 落盘缓存 + 有效期判断 + ManualRefreshAsync 手动刷新 + 假/班判定 GetKind（次：日历视图、任务服务与视图）
│   │   ├── RecurrenceCalculator.cs — [提醒调度与托盘常驻] 重复 NextOccurrence + OccursOn 日历虚拟展开（次：任务服务与视图）
│   │   └── ReminderCalculator.cs — [提醒调度与托盘常驻] 提醒策略推导
│   ├── Storage/
│   │   ├── JsonFileStore.cs — [任务模型与存储] 原子写 + 收敛 + 迁移 + 保存失败事件与只读快照
│   │   └── LoadConvergence.cs — [任务模型与存储] 收敛加载纯函数 + Save/Export 共用 SerializeFile
│   ├── Sync/
│   │   └── TasksChangedMessage.cs — [任务服务与视图] 变更广播；`FromSync` 区分本地编辑与同步应用，避免回声上传（次：局域网同步）
│   ├── TimeParsing/
│   │   ├── NaturalTimeParser.cs — [中文时间解析] 入口纯函数；新增 dateOnlyTime 重载；记录命中词在原文中的位置并输出 Tokens
│   │   ├── NaturalTimeResult.cs — [中文时间解析] 结果记录 + HasExplicitTime + Tokens + ReminderHintMapper/RecurrenceHintMapper
│   │   ├── NaturalTokenSpan.cs — [中文时间解析] 命中词位置（Start/Length/Kind）与分段纯函数：重叠消解、命中段/普通文本段、PlainText（次：添加待办）
│   │   └── TimeRules.cs — [中文时间解析] 规则表
│   ├── TodoService.cs — [任务服务与视图] 服务实现（串行写 + 缓存）；普通更新重算提醒，SnoozeReminderAsync 直接延期 ReminderAt；`DeleteAsync` 支持连同传递后置并返回根任务在首位的墓碑集合；墓碑清理走权威全量写（`PruneTombstonesAsync` 按 `DeletedAt <= cutoff`，清空已删除传 `TimeSpan.Zero`），同步后刷新缓存带 `fromSync` 标记（次：分步任务与父子关系、提醒调度与托盘常驻、局域网同步）
│   └── Updates/
│       ├── UpdateActionText.cs — [自动更新] 关于页更新按钮状态枚举与文案纯函数（检查中/已是最新/更新 vX.Y.Z/下载中/点击安装/失败/非安装版）（次：设置资料卷）
│       ├── UpdateCheckPolicy.cs — [自动更新] 自动更新检查开关与 24 小时间隔判断纯函数
│       └── UpdateSourceResolver.cs — [自动更新] 固定 GitHub 仓库地址校验与规范化纯函数
└── easyTodo.Sync/
    ├── Client/
    │   └── SyncClientHostedService.cs — [局域网同步] 发件箱上传与确认、30 秒防抖、SSE 重连、心跳、增量/全量对账、游标/最近成功时间/主机名；`PairingClient`
    ├── Composition/
    │   └── ServiceCollectionExtensions.cs — [局域网同步] `AddEasyTodoSync` 按角色装配主机/客户端/发现
    ├── Contracts/
    │   └── SyncContracts.cs — [局域网同步] `SyncOptions`（含 `Port` 与 `ServerStartFailed`）、HTTP camelCase / 发现 snake_case DTO、`ISyncTaskStore`/`ISyncOperationStore`/`SyncOperation`、`SyncStatus` 阶段、路由与协议常量（版本 3）
    ├── Discovery/
    │   └── SyncDiscoveryService.cs — [局域网同步] mDNS 广告/扫描、UDP 58082 应答与探测、候选去重与 health 探活；主机未监听时跳过广告
    ├── Protocol/
    │   └── SyncProtocol.cs — [局域网同步] LWW 与墓碑级联、PIN HMAC 证明、Token 哈希、配对限流
    └── Server/
        ├── SyncOperationLog.cs — [局域网同步] 主机尾部操作日志：已分配版本的任务快照，启动重放后清空
        ├── SyncServerFailure.cs — [局域网同步] 端口绑定失败提示文案纯函数：按 `SocketError.AccessDenied/AddressAlreadyInUse` 归类并引导修改本机端口
        └── SyncServerHostedService.cs — [局域网同步] Kestrel 主机、health/pair/sync/events/heartbeat/disconnect、设备哈希表与最近来源 IP、SSE 通道与在线设备过滤、实例级 SyncGate、`/sync` 在任务写锁内合并、主机发件箱消费、操作日志重放、设备表/连接变化事件；等待端口绑定结果，失败回调 `ServerStartFailed`；`IsListening` 供发现层判定

tests/
├── easyTodo.Ai.Tests/
│   └── AiReminderPolicyTests.cs — [AI任务生成] 提醒归一纯函数回归：未说明时默认准时、无截止时间不提醒、明确提醒优先、自定义偏移保留
├── easyTodo.App.Tests/
│   ├── AiSettingsEditingTests.cs — [AI模型配置] AI 参数/档位编辑滚动偏移、状态切换与模型/参数二次删除回归（次：设置资料卷）
│   ├── AutoStartAndExitReasonTests.cs — [设置资料卷] 开机自启动命令行与退出原因文案纯函数回归（次：运行日志）
│   ├── CalendarLayoutTests.cs — [日历视图] 日历月份导航与日格高度布局回归
│   ├── CascadeNavigationTests.cs — [纸堆主界面] 级联左侧导航、节点动态标签、窄窗画布保留、切页复位与 resize Dispatcher 等待回归（次：任务详情、日历视图）
│   ├── CrashLogRecoveryTests.cs — [运行日志] 崩溃事件查询与会话标记解析纯函数回归
│   ├── DesktopWidgetTests.cs — [桌面组件] 默认设置、旧显示范围迁移、图钉置顶与启用/关闭生命周期、主页按钮尺寸与从右到左排列回归
│   ├── DueNotificationDelayTests.cs — [通知中心] 5 分钟延迟补写判定：活动且提醒时刻未变才发布；完成、删除、延期与任务消失跳过（次：提醒调度与托盘常驻）
│   ├── NotificationPreviewTests.cs — [通知中心] 六类信封堆叠、悬停展开、独立信纸与桌面提醒 WPF 渲染回归
│   ├── NotificationTests.cs — [通知中心] 存储、去重、7 天保留、删除全部、六类外观、堆叠、筛选、即时悬浮、无间距切换、独立信纸、300ms 动画、失活关闭、延期、发布时刻、逾期半高高亮、逾期替换同任务到期、完成删除同任务到期与逾期、关闭按钮反馈、异常首行摘要、Detail 持久化与复制动作（次：提醒调度与托盘常驻）
│   ├── OverdueGroupPolicyTests.cs — [纸堆主界面] 逾期分组判定纯函数：边界时刻不算逾期，已完成/已删除/未定时不归入（次：任务服务与视图）
│   ├── PageNavigationTests.cs — [快捷键] 页面数字与修饰键精确匹配回归
│   ├── PaperCalendarTests.cs — [添加待办] 纸面月历、双表盘、快捷按钮与时间选择器回归（次：任务详情）
│   ├── PaperResizeTests.cs — [纸堆主界面] 四类纸张 resize 后延迟刷新阴影位图回归（次：任务详情、日历视图、画布视图）
│   ├── PortOccupancyTests.cs — [局域网同步] TCP 连接表解析纯函数：行宽、端口网络序与 PID 字节序、截断行与零行（次：设置资料卷）
│   ├── ReminderPopupTests.cs — [提醒调度与托盘常驻] 队列、音效、正式类型、去斜纹与字号回归（次：通知中心）
│   ├── ReminderRoutingAndTrayTests.cs — [提醒调度与托盘常驻] 到期通知来源键与业务时间、启动补偿/运行中扫描窗口、配对码文案、重启参数与启动命令纯函数回归（次：通知中心、局域网同步）
│   ├── SaveFailureTests.cs — [任务模型与存储] 保存失败导出读回与弹窗原因/警告
│   ├── SettingsDocumentStyleTests.cs — [设置资料卷] 五卷分类、不透明档案纸、四孔、预览打孔/骨架与骨架宽度纯函数、同步页与桌面组件页、关于卷三枚开关（即时弹出/自动检查/开机自启动）、开关说明与纸片按钮回归
│   ├── SyncHostPortTests.cs — [局域网同步] 本机地址与端口校验纯函数：`IP:port` 拼接、1–65535 边界与非法输入（次：设置资料卷）
│   ├── SyncStatusTextTests.cs — [局域网同步] 同步芯片文案纯函数回归：阶段标签、上次同步时间、离线时间后缀（次：纸堆主界面）
│   ├── TaskComposerTitleLimitTests.cs — [添加待办] 标题溢出拆分纯函数回归：边界、追加细节、自定义上限
│   ├── TaskListViewModelTests.cs — [纸堆主界面] 列表删除连同后置返回整批墓碑并一次恢复、今天纸逾期行移入 OverdueItems 的回归（次：分步任务与父子关系）
│   ├── TaskSearchOrderTests.cs — [纸堆主界面] 标题匹配大小写与空查询、未完成优先、截止时间近优先、未定时置后与最近更新兜底的纯函数回归（次：画布视图）
│   ├── TitleBarPolishTests.cs — [纸堆主界面] 标题栏图标、三档动画、同步状态、通知外部关闭与 resize 无动画布局回归（次：局域网同步、通知中心）
│   ├── WidgetTaskFilterTests.cs — [桌面组件] 今日范围、未定时排除、已完成/已删除排除与按 DueAt 排序回归
│   └── WidgetVisibilityPolicyTests.cs — [桌面组件] 显示范围、前台是否为桌面、显示桌面状态与抬升判定的纯函数回归
├── easyTodo.Core.Tests/
│   ├── LastWriteWinsResolverTests.cs — [局域网同步] LWW 时序、平局拆分、墓碑与级联纯函数回归（引用 `easyTodo.Sync.Protocol`）
│   ├── NaturalTokenSpanTests.cs — [中文时间解析] 命中词分段纯函数回归：时间/提醒/重复着色区间、PlainText、相邻同类合并与不同类相接（次：添加待办）
│   ├── RailLayoutTests.cs — [任务详情] 图道线路布局 9 用例（镜像 NextTodo rail.test.ts：链 1 车道/扇出 2/扇入 2/汇入 3/宁多车道不交叉/超限剪枝/车道不穿无关节点列/无边 null/反序边跳过）
│   ├── StepCurrentSelectorTests.cs — [分步任务与父子关系] 当前步骤推导与未定时列表折叠纯函数回归：前置门控、完成后推进、父行替换、后续步骤隐藏、全完成回退父任务（次：桌面组件、日历视图）
│   ├── Storage/
│   │   └── JsonFileStoreTests.cs — [任务模型与存储] 原子写、收敛、迁移、失败阶段、快照隔离与导出读回
│   └── TodoServiceTests.cs — [任务服务与视图] 写路径、广播、关系校验、保存失败后内存保留/下次成功落盘与提醒延期不重算回归；清空已删除的墓碑边界（含等于截止时刻）；连同后置删除返回根任务首位且包含级联闭包的墓碑集合（次：提醒调度与托盘常驻）
└── easyTodo.Sync.Tests/
    ├── SyncServerFailureTests.cs — [局域网同步] 端口绑定失败文案纯函数：AccessDenied、AddressAlreadyInUse、Aggregate 解包与普通异常回退
    └── SyncServerIntegrationTests.cs — [局域网同步] 进程内 Kestrel：配对、fail-closed 鉴权、双向收敛、旧版本拒绝、health/revision、camelCase 字段契约
```
<!-- file-tree:end -->

## 文件 → 功能反查表（唯一数据源）

| 文件 | 主归属功能 | 次要归属 | 说明 |
|---|---|---|---|
| `src/easyTodo.Core/Models/TodoTask.cs` | [任务模型与存储](features/任务模型与存储.md) | — | 权威模型（第 4 章） |
| `src/easyTodo.Core/Abstractions/ITodoStore.cs` | [任务模型与存储](features/任务模型与存储.md) | [局域网同步](features/局域网同步.md) | 存储接口 + SaveFailed/TaskSaveFailure（阶段、路径、异常、任务数、只读 JSON 快照）；`IFullTaskStore` 供墓碑物理清理等本地权威全量写 |
| `src/easyTodo.Core/Storage/JsonFileStore.cs` | [任务模型与存储](features/任务模型与存储.md) | — | 原子写 + 收敛 + 迁移 + 保存失败事件与只读快照 |
| `src/easyTodo.Core/Storage/LoadConvergence.cs` | [任务模型与存储](features/任务模型与存储.md) | — | 收敛加载纯函数 + Save/Export 共用 SerializeFile |
| `src/easyTodo.Core/Abstractions/ITodoService.cs` | [任务服务与视图](features/任务服务与视图.md) | — | 服务接口；AddAsync 支持 title/dueAt/parentId/kind/note/ct；DeleteAsync 支持 includeDependents 并返回墓碑 id 集合 |
| `src/easyTodo.Core/TodoService.cs` | [任务服务与视图](features/任务服务与视图.md) | [分步任务与父子关系](features/分步任务与父子关系.md)、[提醒调度与托盘常驻](features/提醒调度与托盘常驻.md)、[局域网同步](features/局域网同步.md) | 服务实现（串行写 + 缓存）；普通更新重算提醒，SnoozeReminderAsync 直接延期 ReminderAt；`DeleteAsync` 支持连同传递后置并返回根任务在首位的墓碑集合；墓碑清理走权威全量写（`PruneTombstonesAsync` 按 `DeletedAt <= cutoff`，清空已删除传 `TimeSpan.Zero`），同步后刷新缓存带 `fromSync` 标记 |
| `src/easyTodo.Core/Sync/TasksChangedMessage.cs` | [任务服务与视图](features/任务服务与视图.md) | [局域网同步](features/局域网同步.md) | 变更广播；`FromSync` 区分本地编辑与同步应用，避免回声上传 |
| `src/easyTodo.Sync/Contracts/SyncContracts.cs` | [局域网同步](features/局域网同步.md) | — | `SyncOptions`（含 `Port` 与 `ServerStartFailed`）、HTTP camelCase / 发现 snake_case DTO、`ISyncTaskStore`/`ISyncOperationStore`/`SyncOperation`、`SyncStatus` 阶段、路由与协议常量（版本 3） |
| `src/easyTodo.Sync/Protocol/SyncProtocol.cs` | [局域网同步](features/局域网同步.md) | — | LWW 与墓碑级联、PIN HMAC 证明、Token 哈希、配对限流 |
| `src/easyTodo.Sync/Server/SyncServerHostedService.cs` | [局域网同步](features/局域网同步.md) | — | Kestrel 主机、health/pair/sync/events/heartbeat/disconnect、设备哈希表与最近来源 IP、SSE 通道与在线设备过滤、实例级 SyncGate、`/sync` 在任务写锁内合并、主机发件箱消费、操作日志重放、设备表/连接变化事件；等待端口绑定结果，失败回调 `ServerStartFailed`；`IsListening` 供发现层判定 |
| `src/easyTodo.Sync/Server/SyncServerFailure.cs` | [局域网同步](features/局域网同步.md) | — | 端口绑定失败提示文案纯函数：按 `SocketError.AccessDenied/AddressAlreadyInUse` 归类并引导修改本机端口 |
| `src/easyTodo.Sync/Server/SyncOperationLog.cs` | [局域网同步](features/局域网同步.md) | — | 主机尾部操作日志：已分配版本的任务快照，启动重放后清空 |
| `src/easyTodo.Sync/Client/SyncClientHostedService.cs` | [局域网同步](features/局域网同步.md) | — | 发件箱上传与确认、30 秒防抖、SSE 重连、心跳、增量/全量对账、游标/最近成功时间/主机名；`PairingClient` |
| `src/easyTodo.Sync/Discovery/SyncDiscoveryService.cs` | [局域网同步](features/局域网同步.md) | — | mDNS 广告/扫描、UDP 58082 应答与探测、候选去重与 health 探活；主机未监听时跳过广告 |
| `src/easyTodo.Sync/Composition/ServiceCollectionExtensions.cs` | [局域网同步](features/局域网同步.md) | — | `AddEasyTodoSync` 按角色装配主机/客户端/发现 |
| `src/easyTodo.Core/Scheduling/ReminderCalculator.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | — | 提醒策略推导 |
| `src/easyTodo.Core/Scheduling/RecurrenceCalculator.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [任务服务与视图](features/任务服务与视图.md) | 重复 NextOccurrence + OccursOn 日历虚拟展开 |
| `src/easyTodo.Core/Scheduling/HolidayCalendar.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [日历视图](features/日历视图.md)、[任务服务与视图](features/任务服务与视图.md) | 落盘缓存 + 有效期判断 + ManualRefreshAsync 手动刷新 + 假/班判定 GetKind |
| `src/easyTodo.Core/Scheduling/HolidayApiClient.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [任务服务与视图](features/任务服务与视图.md) | 官方节假日 API 客户端（apisbo 按年拉取，10 秒超时） |
| `src/easyTodo.Core/Relations/TaskRelationValidator.cs` | [分步任务与父子关系](features/分步任务与父子关系.md) | — | 单父树校验 / 禁环 / 级联（前置 DAG 校验在 PrerequisiteGraph） |
| `src/easyTodo.Core/Relations/PrerequisiteGraph.cs` | [分步任务与父子关系](features/分步任务与父子关系.md) | — | 前置要求 DAG 纯函数：校验(2026-11-21 放宽为任意两任务) / 传递闭包+反向后置闭包 / 就绪分层 LayerTopologicalOrder / 等 N 项(直接前置∪祖先链) / 拓扑排序 |
| `src/easyTodo.Core/Relations/RailLayout.cs` | [任务详情](features/任务详情.md) | — | 图道线路驱动车道布局纯函数（2026-11-21 迁移 NextTodo rail.ts）：行序+边 → 任务列/边车道；place 逐行贪心（扇出/扇入共享，4 策略取交叉最少）+ 超 maxLanes 剪枝返回 null |
| `src/easyTodo.Core/TimeParsing/NaturalTimeParser.cs` | [中文时间解析](features/中文时间解析.md) | — | 入口纯函数；新增 dateOnlyTime 重载；记录命中词在原文中的位置并输出 Tokens |
| `src/easyTodo.Core/TimeParsing/NaturalTimeResult.cs` | [中文时间解析](features/中文时间解析.md) | — | 结果记录 + HasExplicitTime + Tokens + ReminderHintMapper/RecurrenceHintMapper |
| `src/easyTodo.Core/TimeParsing/NaturalTokenSpan.cs` | [中文时间解析](features/中文时间解析.md) | [添加待办](features/添加待办.md) | 命中词位置（Start/Length/Kind）与分段纯函数：重叠消解、命中段/普通文本段、PlainText |
| `src/easyTodo.Core/TimeParsing/TimeRules.cs` | [中文时间解析](features/中文时间解析.md) | — | 规则表 |
| `src/easyTodo.Core/Updates/UpdateSourceResolver.cs` | [自动更新](features/自动更新.md) | — | 固定 GitHub 仓库地址校验与规范化纯函数 |
| `src/easyTodo.Core/Updates/UpdateCheckPolicy.cs` | [自动更新](features/自动更新.md) | — | 自动更新检查开关与 24 小时间隔判断纯函数 |
| `src/easyTodo.Core/Updates/UpdateActionText.cs` | [自动更新](features/自动更新.md) | [设置资料卷](features/设置资料卷.md) | 关于页更新按钮状态枚举与文案纯函数（检查中/已是最新/更新 vX.Y.Z/下载中/点击安装/失败/非安装版） |
| `src/easyTodo.Core/Abstractions/IConflictResolver.cs` | [局域网同步](features/局域网同步.md) | — | 裁决抽象（云端替换点） |
| `src/easyTodo.App/Infrastructure/Sync/SyncTaskRepository.cs` | [局域网同步](features/局域网同步.md) | [任务模型与存储](features/任务模型与存储.md) | 事务型任务存储：发件箱先写、任务表后写、远端写锁、启动补写、升级登记全部任务、首次合并登记全部任务 |
| `src/easyTodo.App/Infrastructure/Sync/TodoStoreSyncAdapter.cs` | [局域网同步](features/局域网同步.md) | — | `ITodoStore` → `ISyncTaskStore`/`ISyncOperationStore` 适配；远端写入后刷新 TodoService 缓存；后台刷新任务失败挂 fault 续接 |
| `src/easyTodo.App/Infrastructure/Sync/SyncUiService.cs` | [局域网同步](features/局域网同步.md) | [设置资料卷](features/设置资料卷.md) | 设置页与托盘的同步门面：配对/连接/断开/设备撤销/候选刷新、设备改名、本机 IP 与端口读写、手动同步；首次合并登记全部本地任务，以主机为准清空发件箱；只暴露在线 `ConnectedDevices` |
| `src/easyTodo.App/Infrastructure/Sync/SyncHostPort.cs` | [局域网同步](features/局域网同步.md) | [设置资料卷](features/设置资料卷.md) | 本机同步地址显示与端口校验纯函数：`IP:port` 拼接、1–65535 范围校验 |
| `src/easyTodo.App/Infrastructure/Sync/PortOccupancy.cs` | [局域网同步](features/局域网同步.md) | [设置资料卷](features/设置资料卷.md) | 端口占用检测：查 IPv4 TCP 连接表拿占用进程名，独占绑定兜底；提示文案与表解析纯函数 |
| `src/easyTodo.App/Infrastructure/Sync/SyncClientBridge.cs` | [局域网同步](features/局域网同步.md) | — | `TasksChangedMessage`（忽略 `FromSync`）与网络恢复转发给同步客户端 |
| `src/easyTodo.App/App.xaml` | [纸堆主界面](./features/纸堆主界面/README.md) | [设置资料卷](features/设置资料卷.md) | 应用级色板、常规字体、标题栏圆角按钮与分段控件、纸张边框 Tooltip 样式 |
| `src/easyTodo.App/Program.cs` | [自动更新](features/自动更新.md) | — | WPF 入口，首先执行 Velopack 启动钩子 |
| `src/easyTodo.App/App.xaml.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [通知中心](features/通知中心.md)、[提醒调度与托盘常驻](features/提醒调度与托盘常驻.md)、[快捷键](features/快捷键.md)、[AI模型配置](features/AI模型配置.md)、[设置资料卷](features/设置资料卷.md)、[运行日志](features/运行日志.md)、[自动更新](features/自动更新.md)、[局域网同步](features/局域网同步.md)、[桌面组件](features/桌面组件.md) | Host 组装与 Serilog；会话标记与异常退出恢复；退出原因；未观察任务异常发布系统错误通知、底层严重异常；启动前订阅 ReminderDue/ReminderMissed/TaskOverdue/ScanFailed；到期运行中只弹桌面提醒并起 5 分钟延迟补写，启动补偿与退出前补写通知中心；全局异常与保存失败通知（携带异常全文）；同步主机端口绑定失败回调发布通知；同步设备 GUID 生成、SyncOptions 工厂、事务型任务存储与同步适配器注册；注册 `DesktopZOrderService` 单例供可见性服务使用；托盘显示主窗、配对码、重启与关闭接线；Host 启动后触发自动更新检查 |
| `src/easyTodo.App/Infrastructure/TaskSearchOrder.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [画布视图](./features/画布视图/README.md) | 标题搜索框与放置面板共用的候选口径：标题包含匹配（空查询匹配全部）+ 统一排序（未完成优先 → 截止时间近 → 最近更新，未定时排在有时限之后） |
| `src/easyTodo.App/Services/NotificationService.cs` | [通知中心](features/通知中心.md) | — | 六种通知类型、主/附加动作、7 天清理、来源去重、已读状态、删除全部、原子保存、发布时刻 PublishedAt、异常全文 Detail；逾期发布删除同任务待办到期，`DeleteTaskReminders` 按任务删除两类提醒 |
| `src/easyTodo.App/Views/NotificationCenter.cs` | [通知中心](features/通知中心.md) | — | 428px 紧凑通知列表、全部/未读筛选、全部已读、删除全部、隐藏滚动条、单封直接展开、视口至少一封展开高度、无间距紧接、即时悬浮、按目标布局解析悬停、独立信纸请求；内嵌信纸的统一说明副标题、逾期「仍未完成」印章、按钮间距与异常全文滚动块；系统错误异常首行与全文同一滚动块、上报时间日期在时间右侧、REGISTERED 行上移；记录消失时重建列表 |
| `src/easyTodo.App/Views/NotificationLetterWindow.cs` | [通知中心](features/通知中心.md) | — | 独立信纸窗口、固定最终大小、内容从信封矩形扩展/缩回、打开时置顶于通知中心、通知正文与动作、应用失活关闭、随主窗归组 |
| `src/easyTodo.App/Views/NotificationEnvelope.cs` | [通知中心](features/通知中心.md) | — | 380×152/224 信封、六类类型色、航空条纹、齿孔邮票、邮戳、条码、头部未读印章（时间左侧并留间距）、头部发布时间、逾期标题半高高亮（字号 18/23，位于类型名与截止时间中点）、系统错误副标题/异常首行摘要/复制报错按钮；内容列左缘 34px；无左侧类型长条与取走盖章 |
| `src/easyTodo.App/Infrastructure/WindowTaskViewSupport.cs` | [通知中心](features/通知中心.md) | — | 去掉浮层 WS_EX_TOOLWINDOW 并挂主窗 owner，使 Popup 与信纸随主窗在任务视图分组与隐藏 |
| `src/easyTodo.App/MainWindow.xaml.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [通知中心](features/通知中心.md)、[日历视图](features/日历视图.md)、[画布视图](./features/画布视图/README.md)、[任务详情](features/任务详情.md)、[设置资料卷](features/设置资料卷.md)、[快捷键](features/快捷键.md)、[AI任务生成](features/AI任务生成.md)、[局域网同步](features/局域网同步.md) | 自绘标题栏（同步芯片：箭头图标 + 上次同步时间 + 点击手动同步与旋转反馈、三档动画分段控件、通知与设置图标、无边框满高系统按钮与最大化反向外扩）、通知入口/队列/弹窗定位/Window 类级关闭处理器/`ParentSafely` 兼容 Run 的父级遍历/标题栏非客户区 HWND 钩子/失活关闭/延期与日志动作/弹窗点击打开通知中心/复制报错动作/按 Toast/Center/Letter 来源执行完成动作（弹窗来源不打开通知中心）/已删除纸清空按钮、搜索与资料卷（搜索默认只列未完成 + 截断与已完成提示行）、画布放置面板（输入过滤 + 最近放置置顶 + 已完成折叠）、布局引擎、resize Render 合并与无动画布局、级联关闭、列表/日历/画布、详情路由、列表删除范围弹窗与单条或整批撤销、快捷键与中央输入区、设置开卷背景快照与恢复 |
| `src/easyTodo.App/MainWindow.xaml` | [纸堆主界面](./features/纸堆主界面/README.md) | [设置资料卷](features/设置资料卷.md) | 桌面场景容器 `DeskScene`（木纹/装饰/纸堆，设置开卷时作为背景快照的截取范围）与标题栏（左侧无框图标、右侧无边框满高按钮）、飞纸条、撤销纸条层级 |
| `src/easyTodo.App/Views/SheetView.xaml.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [日历视图](features/日历视图.md) | 单张纸控件 xaml + 纸壳（手裁/台历/白板/活页纸）+ PlayFlip 目标纸张翻转 + 窄屏字号与预览标题字距 |
| `src/easyTodo.App/Views/SettingsDocumentsOverlay.cs` | [设置资料卷](features/设置资料卷.md) | [快捷键](features/快捷键.md)、[AI模型配置](features/AI模型配置.md)、[局域网同步](features/局域网同步.md)、[桌面组件](features/桌面组件.md)、[自动更新](features/自动更新.md) | 五卷不透明档案纸与固定槽位 / 正文隐藏滚动条的 ScrollViewer / 四孔打孔带、档号、回形针、公文双线、方格表单 / 预览打孔带与「资料 · 0X」编号及静态骨架 / 纸片按钮与启用状态 / 同步连接页（角色两段式、本机设备与左边框按钮单元格、只读本机 IP + 修改端口弹窗、在线设备列表无刷新、设备改名、发现与连接）与桌面组件页 / 关于卷通知、更新按钮状态、开机自启动、程序目录与数据目录复制 / 设备变化只重建列表区域 / 醒目页眉提示 → 内联编辑、防抖与滚动恢复 / AI 厂商与模型级联 / 快捷键双列滚动索引 / 设置检索 MatchEntries |
| `src/easyTodo.App/Views/TitleSearchBox.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [设置资料卷](features/设置资料卷.md) | 标题栏中央搜索框：28px 高、4px 圆角；待办/设置条目双模式检索 + ↑/↓ 高亮与 Enter 激活统一走 HandleNavKey（窗级 + 弹层双隧道，焦点在何处都能选）；底部提示行 `SearchFooter` 只显示、不参与导航，可带点击 |
| `src/easyTodo.App/Services/HotkeyService.cs` | [快捷键](features/快捷键.md) | [设置资料卷](features/设置资料卷.md) | 六动作可改绑表 Actions（含 task.create 默认空格）/ Matches 命中 / Bind 冲突校验落盘 / RegisterHotKey 系统级热键 |
| `src/easyTodo.App/Services/PageNavigationService.cs` | [快捷键](features/快捷键.md) | [纸堆主界面](./features/纸堆主界面/README.md)、[设置资料卷](features/设置资料卷.md) | 当前层页面数字直达：七张待办纸与五卷设置资料、默认数字与自定义数字合并、同层唯一冲突校验、顶部数字行/小键盘映射、settings.json `PageHotkeys` 持久化与重置 |
| `src/easyTodo.App/Services/TaskExportService.cs` | [任务模型与存储](features/任务模型与存储.md) | — | 将保存失败只读快照原子写入用户选择的 JSON 文件 |
| `src/easyTodo.App/Views/SaveFailureDialog.xaml.cs` | [任务模型与存储](features/任务模型与存储.md) | [运行日志](features/运行日志.md) | 保存失败原因、未保存警告、导出与退出流程；关闭软件时登记退出原因 |
| `src/easyTodo.App/Views/DetailSheet.xaml.cs` | [任务详情](features/任务详情.md) | [纸堆主界面](./features/纸堆主界面/README.md)、[分步任务与父子关系](features/分步任务与父子关系.md) | 详情纸控件 xaml + 作文纸四形态 / 完成盖章 / 删除盖章 / 三格弹层（子树来源放行；时间格使用 PaperDateTimePicker 纸面月历与双表盘）/ 集合重建重挂 ItemsSource（行容器跟随广播刷新）/ ⇄画布切换钮 / git-graph 图道（线路驱动逐边路径 DrawRailPaths + 回退车道驱动，rail 列宽随车道数加宽）+ 圆圈点击 + 级联左侧导航（主窗实例化两张） |
| `src/easyTodo.App/Views/StepDependencyDialog.xaml.cs` | [任务详情](features/任务详情.md) | [分步任务与父子关系](features/分步任务与父子关系.md) | 分步虚线圆圈三选弹窗（连同前置一起完成 / 仍要完成 / 取消；无标题栏与外框，纸面渐变底，标题、正文、按钮文字居中，正文加粗回显当前待办与未完成前置数） |
| `src/easyTodo.App/Views/StepDeleteDialog.xaml.cs` | [分步任务与父子关系](features/分步任务与父子关系.md) | [纸堆主界面](./features/纸堆主界面/README.md) | 列表删除分步待办的二选弹窗（删除当前待办和后置待办 / 只删除当前待办 / 取消；无标题栏与外框，正文加粗回显当前待办与后置待办数） |
| `src/easyTodo.App/Views/TimeConflictDialog.xaml.cs` | [任务详情](features/任务详情.md) | [画布视图](./features/画布视图/README.md)、[分步任务与父子关系](features/分步任务与父子关系.md) | 时间顺序冲突弹窗（Show 时间修改 / ShowConnect 画布连线：取消[默认]/强制执行，2026-11-22） |
| `src/easyTodo.App/Views/RecurrenceDeleteDialog.xaml.cs` | [任务详情](features/任务详情.md) | — | 删除重复任务三选模态对话框（仅当前/未来所有/全部） |
| `src/easyTodo.App/Views/ChainCanvasSheet.xaml.cs` | [画布视图](./features/画布视图/README.md) | [分步任务与父子关系](features/分步任务与父子关系.md)、[任务详情](features/任务详情.md) | 画布背纸控件 xaml + 子树投影 / 自动布局 / 拖拽 / 连线事件 / 展开钮 / 级联左侧导航 / 窄窗紧凑头部 / 「＋ 放置任务」 / 自动布局 / 拖拽 / 连线事件 / 展开钮 / 「＋ 放置任务」+ PlaceTask 手动放置（会话级 _extraIds，2026-11-22） |
| `src/easyTodo.App/Views/DaySheet.xaml.cs` | [日历视图](features/日历视图.md) | [纸堆主界面](./features/纸堆主界面/README.md) | 当日纸控件 xaml + 活页纸壳外观 / 收回事件 / 级联左侧导航（任务行由主窗 BuildItemRow 注入） |
| `src/easyTodo.App/Views/TaskListView.xaml.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | — | 独立列表视图壳（占位，主窗当前代码构建） |
| `src/easyTodo.App/Infrastructure/CubicBezierEase.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | — | 纸张 / 纸条缓动曲线 |
| `src/easyTodo.App/Infrastructure/PaperMotion.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [设置资料卷](features/设置资料卷.md)、[任务详情](features/任务详情.md)、[画布视图](./features/画布视图/README.md) | 完全动画基准 300ms；关闭/极速/完全三档时长与全局动画缩放 |
| `src/easyTodo.App/Infrastructure/PaperShadowUpdater.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [任务详情](features/任务详情.md)、[日历视图](features/日历视图.md)、[画布视图](./features/画布视图/README.md) | 纸张阴影延迟刷新：尺寸变化合并为最后一次任务，停止变化 120ms 后重烘阴影 |
| `src/easyTodo.App/Infrastructure/ArtBrushes.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [任务详情](features/任务详情.md) | 噪点 / 桌纹 / 横线纸 / 手裁轮廓 / 折角 / 撕边胶带 / 双线圈 / 白板点阵 / 便利贴磁贴 + 阴影同形烘焙 |
| `src/easyTodo.Core/Relations/StepCurrentSelector.cs` | [桌面组件](features/桌面组件.md) | [分步任务与父子关系](features/分步任务与父子关系.md)、[日历视图](features/日历视图.md)、[任务服务与视图](features/任务服务与视图.md) | 当前步骤推导纯函数（前置感知：首个前置全完成的 Active，回退首个 Active）；桌面组件折叠行、当日纸/日历与未定时列表折叠共用；`CollapseToCurrentSteps` 负责列表行替换与后续步骤隐藏 |
| `src/easyTodo.App/Services/AppLogging.cs` | [运行日志](features/运行日志.md) | — | Serilog 配置：日志目录、按天滚动、30 天保留、10 MB 单文件上限和退出刷新 |
| `src/easyTodo.App/Services/CrashLogRecovery.cs` | [运行日志](features/运行日志.md) | — | 会话标记、上次异常退出检测、Windows 事件日志崩溃记录导入、查询与标记解析纯函数 |
| `src/easyTodo.App/Services/ExitReason.cs` | [运行日志](features/运行日志.md) | — | 退出原因枚举、中文文案与会话结束原因映射纯函数 |
| `src/easyTodo.App/Services/AutoStartService.cs` | [设置资料卷](features/设置资料卷.md) | [运行日志](features/运行日志.md) | 开机自启动：当前用户 Run 键写入/删除、启动命令构造纯函数；启动时按设置对账 |
| `src/easyTodo.App/Services/WidgetLog.cs` | [桌面组件](features/桌面组件.md) | [运行日志](features/运行日志.md) | 桌面组件诊断入口，内部转 Serilog Debug，文案为中文可读句 |
| `src/easyTodo.App/ViewModels/TaskListViewModel.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [局域网同步](features/局域网同步.md)、[分步任务与父子关系](features/分步任务与父子关系.md)、[日历视图](features/日历视图.md)、[任务服务与视图](features/任务服务与视图.md) | 视图切换、五视图数据、前置过滤（同步回拉的悬空前置跳过）、未定时当前步骤折叠、逾期分类 OverdueItems（2026-12-12，TaskListViewModel 切回 UI 线程刷新）、详情路由、单条与整批撤销、当日纸、本地时区时间显示、清空已删除；`DependentCount` / `DeleteAsync` 返回墓碑集合 / `RestoreAsync(ids)` 整批恢复；同步芯片接线（保留最近成功时间并调用 `SyncStatusText.Format`，任务变化不再重置文案） |
| `src/easyTodo.App/ViewModels/SyncStatusText.cs` | [局域网同步](features/局域网同步.md) | [纸堆主界面](./features/纸堆主界面/README.md) | 同步芯片文案纯函数：按 `SyncPhase` 与最近成功时间生成阶段文案 |
| `src/easyTodo.App/ViewModels/NewTaskDraft.cs` | [添加待办](features/添加待办.md) | — | 中央输入区数据：标题、细节、截止时间、提醒与重复规则 |
| `src/easyTodo.App/Views/TaskComposerOverlay.xaml.cs` | [添加待办](features/添加待办.md) | [纸堆主界面](./features/纸堆主界面/README.md)、[快捷键](features/快捷键.md)、[AI任务生成](features/AI任务生成.md)、[运行日志](features/运行日志.md)、[中文时间解析](features/中文时间解析.md) | 中央添加待办输入区：时间/提醒/重复、PaperDateTimePicker 弹层与窗口定位、标题/细节、多行粘贴、Enter/Shift+Enter、AI 处理中状态；提醒/重复下拉框与时间按钮同款纸片样式，字段标题 24×28 居中，标题/细节占位提示；解析命中词换算到两个 HighlightTextBox；标题溢出按输入法组合状态延迟拆分，提交前同步拆分；组合与拆分面包屑日志 |
| `src/easyTodo.App/Views/HighlightTextBox.cs` | [添加待办](features/添加待办.md) | [中文时间解析](features/中文时间解析.md) | 带解析高亮的输入框：Adorner 按 Tokens 画时间/提醒/重复底色框，首尾插入点合成字符矩形，不改写文本 |
| `src/easyTodo.App/Views/PaperDateTimePicker.xaml.cs` | [添加待办](features/添加待办.md) | [任务详情](features/任务详情.md) | 纸面时间选择器：月历、小时/分钟表盘、删除时间与相对时间快捷按钮；选择、清空与窗口定位 |
| `src/easyTodo.App/Views/PaperCalendar.xaml.cs` | [添加待办](features/添加待办.md) | [任务详情](features/任务详情.md) | 纸面月历：月份切换、日期选择与当前月高亮 |
| `src/easyTodo.App/Views/PaperDial.xaml.cs` | [添加待办](features/添加待办.md) | [任务详情](features/任务详情.md) | 纸面表盘：24 小时与 60 分钟选择、键盘操作 |
| `src/easyTodo.App/Views/PaperInputDialog.cs` | [设置资料卷](features/设置资料卷.md) | [局域网同步](features/局域网同步.md) | 纸面输入弹窗：标题/说明/输入框/错误提示/确定取消，实时校验与回车/Esc |
| `src/easyTodo.App/Views/TrackingTextBlock.cs` | [添加待办](features/添加待办.md) | — | 表盘数字沿圆形排列的文字绘制控件 |
| `src/easyTodo.App/ViewModels/TaskItemViewModel.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [分步任务与父子关系](features/分步任务与父子关系.md) | 条目 VM + 芯片（stepidx = 分步序号「i/N」；时间芯片不再区分逾期红色，2026-12-12；dueOverride/EffectiveDue 虚拟实例显示时间 + WeekGroup 按行分组；时间文案按本地时区显示） |
| `src/easyTodo.App/ViewModels/OverdueGroupPolicy.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [任务服务与视图](features/任务服务与视图.md) | 「逾期」分组判定纯函数：未删除、活动且实际展示时间早于当前时刻 |
| `src/easyTodo.App/ViewModels/DetailViewModel.cs` | [任务详情](features/任务详情.md) | [分步任务与父子关系](features/分步任务与父子关系.md) | 详情 VM（500ms 防抖 + 回显属性 + 时间线 + 线路布局 ApplyRailLayout→RailColumn/RailEdgeLanes）；任务变化广播切回 UI 线程刷新 |
| `src/easyTodo.App/Views/CalendarView.xaml.cs` | [日历视图](features/日历视图.md) | — | 独立日历视图壳（占位，主窗当前代码构建） |
| `src/easyTodo.App/ViewModels/CalendarViewModel.cs` | [日历视图](features/日历视图.md) | — | 骨架占位 VM |
| `src/easyTodo.App/Views/CanvasView.xaml.cs` | [画布视图](./features/画布视图/README.md) | — | 独立画布视图壳（占位，主窗当前代码构建） |
| `src/easyTodo.App/ViewModels/CanvasViewModel.cs` | [画布视图](./features/画布视图/README.md) | [分步任务与父子关系](features/分步任务与父子关系.md) | 画布投影（两类边）/ 连线写前置边+按边类型断开 / 放置（分步家族整族 StepFamilyIds + PlaceMany + CreateAsync，2026-11-22 起新建识别重复词自动设重复类型）/ 重置；任务变化广播切回 UI 线程刷新 |
| `src/easyTodo.App/Services/CanvasLayoutStore.cs` | [画布视图](./features/画布视图/README.md) | — | canvas-layout.json 持久化 |
| `src/easyTodo.App/Views/StepViews/StepTimelineView.xaml.cs` | [分步任务与父子关系](features/分步任务与父子关系.md) | — | 时间线视图占位（未接线） |
| `src/easyTodo.App/Views/StepViews/StepGraphView.xaml.cs` | [分步任务与父子关系](features/分步任务与父子关系.md) | — | 图形视图占位（由画布承载能力） |
| `src/easyTodo.App/Views/ReminderPopupWindow.xaml.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [通知中心](features/通知中心.md) | 到期提醒弹窗：队列、正式类型、去斜纹、放大字号、三档动画、标题区盖章与实际显示音效 |
| `src/easyTodo.App/ViewModels/SettingsViewModel.cs` | [AI模型配置](features/AI模型配置.md) | [通知中心](features/通知中心.md)、[局域网同步](features/局域网同步.md)、[桌面组件](features/桌面组件.md)、[设置资料卷](features/设置资料卷.md)、[自动更新](features/自动更新.md) | 同步/AI/组件/通知/自动更新/开机自启动设置状态与存档；AI 厂商/模型草稿、连接测试、模型列表隔离、四列参数与思考表格、首个档位默认生效、ModelActiveLevelId |
| `src/easyTodo.App/Services/TombstonePruneService.cs` | [局域网同步](features/局域网同步.md) | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | 30 天墓碑物理清理（启动+24h） |
| `tests/easyTodo.Sync.Tests/SyncServerIntegrationTests.cs` | [局域网同步](features/局域网同步.md) | — | 进程内 Kestrel：配对、fail-closed 鉴权、双向收敛、旧版本拒绝、health/revision、camelCase 字段契约 |
| `tests/easyTodo.Sync.Tests/SyncServerFailureTests.cs` | [局域网同步](features/局域网同步.md) | — | 端口绑定失败文案纯函数：AccessDenied、AddressAlreadyInUse、Aggregate 解包与普通异常回退 |
| `tests/easyTodo.Core.Tests/RailLayoutTests.cs` | [任务详情](features/任务详情.md) | — | 图道线路布局 9 用例（镜像 NextTodo rail.test.ts：链 1 车道/扇出 2/扇入 2/汇入 3/宁多车道不交叉/超限剪枝/车道不穿无关节点列/无边 null/反序边跳过） |
| `tests/easyTodo.Core.Tests/LastWriteWinsResolverTests.cs` | [局域网同步](features/局域网同步.md) | — | LWW 时序、平局拆分、墓碑与级联纯函数回归（引用 `easyTodo.Sync.Protocol`） |
| `tests/easyTodo.Core.Tests/Storage/JsonFileStoreTests.cs` | [任务模型与存储](features/任务模型与存储.md) | — | 原子写、收敛、迁移、失败阶段、快照隔离与导出读回 |
| `tests/easyTodo.Core.Tests/TodoServiceTests.cs` | [任务服务与视图](features/任务服务与视图.md) | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | 写路径、广播、关系校验、保存失败后内存保留/下次成功落盘与提醒延期不重算回归；清空已删除的墓碑边界（含等于截止时刻）；连同后置删除返回根任务首位且包含级联闭包的墓碑集合 |
| `tests/easyTodo.Core.Tests/NaturalTokenSpanTests.cs` | [中文时间解析](features/中文时间解析.md) | [添加待办](features/添加待办.md) | 命中词分段纯函数回归：时间/提醒/重复着色区间、PlainText、相邻同类合并与不同类相接 |
| `tests/easyTodo.Ai.Tests/AiReminderPolicyTests.cs` | [AI任务生成](features/AI任务生成.md) | — | 提醒归一纯函数回归：未说明时默认准时、无截止时间不提醒、明确提醒优先、自定义偏移保留 |
| `tests/easyTodo.Core.Tests/StepCurrentSelectorTests.cs` | [分步任务与父子关系](features/分步任务与父子关系.md) | [桌面组件](features/桌面组件.md)、[日历视图](features/日历视图.md) | 当前步骤推导与未定时列表折叠纯函数回归：前置门控、完成后推进、父行替换、后续步骤隐藏、全完成回退父任务 |
| `tests/easyTodo.App.Tests/PageNavigationTests.cs` | [快捷键](features/快捷键.md) | — | 页面数字与修饰键精确匹配回归 |
| `tests/easyTodo.App.Tests/ReminderPopupTests.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [通知中心](features/通知中心.md) | 队列、音效、正式类型、去斜纹与字号回归 |
| `tests/easyTodo.App.Tests/ReminderRoutingAndTrayTests.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [通知中心](features/通知中心.md)、[局域网同步](features/局域网同步.md) | 到期通知来源键与业务时间、启动补偿/运行中扫描窗口、配对码文案、重启参数与启动命令纯函数回归 |
| `tests/easyTodo.App.Tests/DueNotificationDelayTests.cs` | [通知中心](features/通知中心.md) | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | 5 分钟延迟补写判定：活动且提醒时刻未变才发布；完成、删除、延期与任务消失跳过 |
| `tests/easyTodo.App.Tests/OverdueGroupPolicyTests.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [任务服务与视图](features/任务服务与视图.md) | 逾期分组判定纯函数：边界时刻不算逾期，已完成/已删除/未定时不归入 |
| `tests/easyTodo.App.Tests/SyncHostPortTests.cs` | [局域网同步](features/局域网同步.md) | [设置资料卷](features/设置资料卷.md) | 本机地址与端口校验纯函数：`IP:port` 拼接、1–65535 边界与非法输入 |
| `tests/easyTodo.App.Tests/PortOccupancyTests.cs` | [局域网同步](features/局域网同步.md) | [设置资料卷](features/设置资料卷.md) | TCP 连接表解析纯函数：行宽、端口网络序与 PID 字节序、截断行与零行 |
| `tests/easyTodo.App.Tests/NotificationTests.cs` | [通知中心](features/通知中心.md) | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | 存储、去重、7 天保留、删除全部、六类外观、堆叠、筛选、即时悬浮、无间距切换、独立信纸、300ms 动画、失活关闭、延期、发布时刻、逾期半高高亮、逾期替换同任务到期、完成删除同任务到期与逾期、关闭按钮反馈、异常首行摘要、Detail 持久化与复制动作 |
| `tests/easyTodo.App.Tests/NotificationPreviewTests.cs` | [通知中心](features/通知中心.md) | — | 六类信封堆叠、悬停展开、独立信纸与桌面提醒 WPF 渲染回归 |
| `tests/easyTodo.App.Tests/TitleBarPolishTests.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [局域网同步](features/局域网同步.md)、[通知中心](features/通知中心.md) | 标题栏图标、三档动画、同步状态、通知外部关闭与 resize 无动画布局回归 |
| `tests/easyTodo.App.Tests/PaperResizeTests.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [任务详情](features/任务详情.md)、[日历视图](features/日历视图.md)、[画布视图](./features/画布视图/README.md) | 四类纸张 resize 后延迟刷新阴影位图回归 |
| `tests/easyTodo.App.Tests/CalendarLayoutTests.cs` | [日历视图](features/日历视图.md) | — | 日历月份导航与日格高度布局回归 |
| `tests/easyTodo.App.Tests/PaperCalendarTests.cs` | [添加待办](features/添加待办.md) | [任务详情](features/任务详情.md) | 纸面月历、双表盘、快捷按钮与时间选择器回归 |
| `tests/easyTodo.App.Tests/SettingsDocumentStyleTests.cs` | [设置资料卷](features/设置资料卷.md) | — | 五卷分类、不透明档案纸、四孔、预览打孔/骨架与骨架宽度纯函数、同步页与桌面组件页、关于卷三枚开关（即时弹出/自动检查/开机自启动）、开关说明与纸片按钮回归 |
| `tests/easyTodo.App.Tests/AutoStartAndExitReasonTests.cs` | [设置资料卷](features/设置资料卷.md) | [运行日志](features/运行日志.md) | 开机自启动命令行与退出原因文案纯函数回归 |
| `tests/easyTodo.App.Tests/CrashLogRecoveryTests.cs` | [运行日志](features/运行日志.md) | — | 崩溃事件查询与会话标记解析纯函数回归 |
| `tests/easyTodo.App.Tests/TaskComposerTitleLimitTests.cs` | [添加待办](features/添加待办.md) | — | 标题溢出拆分纯函数回归：边界、追加细节、自定义上限 |
| `tests/easyTodo.App.Tests/AiSettingsEditingTests.cs` | [AI模型配置](features/AI模型配置.md) | [设置资料卷](features/设置资料卷.md) | AI 参数/档位编辑滚动偏移、状态切换与模型/参数二次删除回归 |
| `tests/easyTodo.App.Tests/TaskListViewModelTests.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [分步任务与父子关系](features/分步任务与父子关系.md) | 列表删除连同后置返回整批墓碑并一次恢复、今天纸逾期行移入 OverdueItems 的回归 |
| `tests/easyTodo.App.Tests/TaskSearchOrderTests.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [画布视图](./features/画布视图/README.md) | 标题匹配大小写与空查询、未完成优先、截止时间近优先、未定时置后与最近更新兜底的纯函数回归 |
| `tests/easyTodo.App.Tests/CascadeNavigationTests.cs` | [纸堆主界面](./features/纸堆主界面/README.md) | [任务详情](features/任务详情.md)、[日历视图](features/日历视图.md) | 级联左侧导航、节点动态标签、窄窗画布保留、切页复位与 resize Dispatcher 等待回归 |
| `tests/easyTodo.App.Tests/SaveFailureTests.cs` | [任务模型与存储](features/任务模型与存储.md) | — | 保存失败导出读回与弹窗原因/警告 |
| `src/easyTodo.App/Services/ReminderScheduler.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [通知中心](features/通知中心.md) | 到期/逾期/扫描失败扫描；启动补偿触发 ReminderMissed、周期扫描触发 ReminderDue；SnoozeAsync 调用 TodoService.SnoozeReminderAsync |
| `src/easyTodo.App/Services/ReminderScanPolicy.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [通知中心](features/通知中心.md) | 启动补偿 7 天写通知中心、运行中 24h 弹桌面提醒、超出窗口跳过的纯函数判定 |
| `src/easyTodo.App/Services/ReminderNotifications.cs` | [通知中心](features/通知中心.md) | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | 待办到期通知标题、消息、来源键与业务时间构造；5 分钟延迟补写、退出补写与启动补偿共用 |
| `src/easyTodo.App/Services/DueNotificationDelay.cs` | [通知中心](features/通知中心.md) | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | 到期提醒 5 分钟延迟补写判定纯函数：任务仍活动、未删除且 ReminderAt 未变化才发布 |
| `src/easyTodo.App/Services/TrayIconService.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [通知中心](features/通知中心.md)、[局域网同步](features/局域网同步.md) | 托盘图标（Assets/app.ico 按 SM_CXSMICON 取帧，失败回退系统默认）+ 菜单（显示主窗/配对码/关闭软件/重启软件） |
| `src/easyTodo.App/Services/TrayMenuText.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | [局域网同步](features/局域网同步.md) | 托盘菜单文案纯函数：配对码动态文本与无括号弹窗说明 |
| `src/easyTodo.App/Services/AppRestart.cs` | [提醒调度与托盘常驻](features/提醒调度与托盘常驻.md) | — | 重启参数识别与 dotnet/exe 启动命令构造 |
| `src/easyTodo.App/Views/DesktopWidgetWindow.xaml.cs` | [桌面组件](features/桌面组件.md) | — | 桌面小组件窗口（单行任务/相对提醒/分步折叠/圆圈完成/5行滚动/图钉置顶/主页按钮/胶囊最小化+拖拽/DIP 换算）；任务范围调用 `WidgetTaskFilter.TodayCandidates`（只今日到期）；`Handle`、`RaiseToTop(置顶)` 与 `EnsureRestored()` 供可见性服务抬升与还原 |
| `src/easyTodo.App/Infrastructure/WidgetTaskFilter.cs` | [桌面组件](features/桌面组件.md) | — | 组件任务范围纯函数：未删除 + Active + 到期日 = 今天，按 DueAt 排序 |
| `src/easyTodo.App/Infrastructure/WidgetVisibilityPolicy.cs` | [桌面组件](features/桌面组件.md) | — | 组件可见性与抬升判定纯函数：`ShouldShow`（显示范围 + 前台是否为桌面 + 是否显示桌面）、`ShouldDeferHide`（是否走隐藏延迟）、`ShouldRaise`（是否把窗口抬回上层） |
| `src/easyTodo.App/Services/DesktopZOrderService.cs` | [桌面组件](features/桌面组件.md) | — | ZposDesktop 1.1.0 原生库封装：初始化、注册/注销窗口、读取显示桌面状态、桌面状态回调；库缺失或入口异常时整体降级为无操作 |
| `tests/easyTodo.App.Tests/DesktopWidgetTests.cs` | [桌面组件](features/桌面组件.md) | — | 默认设置、旧显示范围迁移、图钉置顶与启用/关闭生命周期、主页按钮尺寸与从右到左排列回归 |
| `tests/easyTodo.App.Tests/WidgetTaskFilterTests.cs` | [桌面组件](features/桌面组件.md) | — | 今日范围、未定时排除、已完成/已删除排除与按 DueAt 排序回归 |
| `tests/easyTodo.App.Tests/WidgetVisibilityPolicyTests.cs` | [桌面组件](features/桌面组件.md) | — | 显示范围、前台是否为桌面、显示桌面状态与抬升判定的纯函数回归 |
| `tests/easyTodo.App.Tests/SyncStatusTextTests.cs` | [局域网同步](features/局域网同步.md) | [纸堆主界面](./features/纸堆主界面/README.md) | 同步芯片文案纯函数回归：阶段标签、上次同步时间、离线时间后缀 |
| `src/easyTodo.App/Services/ForegroundWatcher.cs` | [桌面组件](features/桌面组件.md) | [运行日志](features/运行日志.md) | 前台监听（事件 → 500ms 轮询降级）+ 桌面壳类名判定；`PollOnce` 供可见性服务每秒对账；不判定 Win+D 显示桌面（由 `DesktopZOrderService` 补齐）；Stop 清理钩子、轮询与去重状态 |
| `src/easyTodo.App/Services/WidgetVisibilityService.cs` | [桌面组件](features/桌面组件.md) | — | 组件启用/关闭生命周期、显示范围策略与隐藏去抖；接入桌面状态回调（显示桌面期间强制显示并还原）、系统事件与每秒对账后的 Z 序抬升 |
| `src/easyTodo.App/Services/SettingsStore.cs` | [桌面组件](features/桌面组件.md) | [通知中心](features/通知中心.md)、[快捷键](features/快捷键.md)、[自动更新](features/自动更新.md)、[局域网同步](features/局域网同步.md)、[设置资料卷](features/设置资料卷.md) | settings.json：组件启用/显示范围/置顶、通知即时弹出、自动更新检查、开机自启动、快捷键与页面数字；同步设备 GUID/设备名/StoreId/主机地址/主机端口/手动断开；旧组件可见性字段迁移；NaN 坐标持久化 |
| `src/easyTodo.App/Ai/ProviderModels.cs` | [AI模型配置](features/AI模型配置.md) | [AI任务生成](features/AI任务生成.md) | schema v2 厂商/认证/模型/阶梯配置与内置模板 |
| `src/easyTodo.App/Ai/ProviderCatalog.cs` | [AI模型配置](features/AI模型配置.md) | — | 配置收敛、旧字段兼容、默认值与明文迁移标记 |
| `src/easyTodo.App/Ai/RequestBodyComposer.cs` | [AI模型配置](features/AI模型配置.md) | [AI任务生成](features/AI任务生成.md) | 厂商/模型/档位分层合并与传输保护键 |
| `src/easyTodo.App/Ai/ApiKeyCipher.cs` | [AI模型配置](features/AI模型配置.md) | — | AES-256-GCM 与 32 字节主密钥生成 |
| `src/easyTodo.App/Ai/AiConfigFileService.cs` | [AI模型配置](features/AI模型配置.md) | [AI任务生成](features/AI任务生成.md) | 原子保存、明文 Key 加密迁移、解密与主密钥轮换 |
| `src/easyTodo.App/Ai/CredentialStore.cs` | [AI模型配置](features/AI模型配置.md) | — | Windows 凭据主密钥、命名账户、归属校验与本机持久化 |
| `src/easyTodo.App/Ai/AiModelListClient.cs` | [AI模型配置](features/AI模型配置.md) | — | OpenAI 兼容 GET /models、连接测试、15 秒超时与错误反馈 |
| `src/easyTodo.App/Ai/PromptBuilder.cs` | [AI任务生成](features/AI任务生成.md) | — | 系统提示词、东八区时间上下文、标题与细节用户消息、结构化输出 Schema；要求提炼标题，按【地点】【时间】【事件】标注实际存在的信息、原样引用原文，缺时刻默认 09:00，并按重复词填写 recurrence；禁止汇总父任务，先后独立任务用 prerequisiteIndexes 表达前置关系 |
| `src/easyTodo.App/Ai/AiDueAtPolicy.cs` | [AI任务生成](features/AI任务生成.md) | — | AI 截止时间归一纯函数：无明确时刻统一当日 09:00，模型缺日期时回退本地日期 |
| `src/easyTodo.App/Ai/AiRecurrencePolicy.cs` | [AI任务生成](features/AI任务生成.md) | — | AI 重复规则归一纯函数：模型值优先，缺失或无法识别时回退本地重复词 |
| `src/easyTodo.App/Ai/AiReminderPolicy.cs` | [AI任务生成](features/AI任务生成.md) | — | AI 提醒归一纯函数：本地明确提醒优先；否则有截止时间默认准时，无截止时间不提醒 |
| `src/easyTodo.App/Ai/AiTaskGenerator.cs` | [AI任务生成](features/AI任务生成.md) | [AI模型配置](features/AI模型配置.md) | 当前厂商/模型请求、标题与细节输入、response_format 格式降级、AI JSON 逐条写入 details、截止时间/重复规则/提醒归一、先后任务 prerequisiteIndexes 解析并写入前置关系、本地解析降级；HttpClient 直连，不引入 Microsoft.Extensions.AI |
| `src/easyTodo.App/Services/UpdateService.cs` | [自动更新](features/自动更新.md) | [设置资料卷](features/设置资料卷.md)、[运行日志](features/运行日志.md) | Velopack 更新服务：固定 GitHub 源、24 小时自动检查、手动检查/下载/应用重启、状态与进度；`ActionState`/`AvailableVersion` 供关于页按钮文案；更新重启登记退出原因并清理会话标记 |
| `src/easyTodo.App/Update/VelopackWiring.cs` | [自动更新](features/自动更新.md) | — | Velopack 启动钩子配置，关闭启动时自动应用已下载更新 |
