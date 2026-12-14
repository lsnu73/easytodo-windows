# 通知中心

- 最后校验：2026-12-12
- 状态：已上线

## 1. 业务需求

标题栏通知按钮集中展示近 7 天本地通知，支持全部/未读筛选、全部已读、删除全部与通知动作；通知不进局域网同步。待办到期、待办逾期、系统错误、AI 配置错误、提醒扫描异常、里程碑使用不同颜色与邮政编号。

- 待办到期：应用运行中只弹桌面右下角提醒（不受「即时弹出」设置影响）；弹窗显示 5 分钟仍未完成/延期才补写「待办到期」到通知中心；关闭弹窗不立即补写，退出前立即补写；应用未运行时到期由启动补偿直接写入，最多回溯 7 天。
- 待办逾期：发布时删除同一任务的待办到期记录，用户未处理时通知中心只留逾期一封。
- 完成：从通知中心或信纸完成时同任务的到期与逾期记录一并删除，通知中心保持打开；从按钮下方弹窗完成时不打开通知中心。

列表为航空信封视觉：多封压缩态露 55px 信耳，指针进入即展开到 224px 并向下逐封跟随；单封直接展开。未读在信封头部时间左侧盖红色「未读」印章，点开信纸或标记已读后隐藏；类型只由头部编号颜色与信纸标签表达，不保留左侧色条。点信封后列表保持打开，信纸在独立窗口从信封矩形扩到弹窗右侧 8px，关闭时缩回；切换软件时弹窗与信纸同时关闭。点击通知弹窗与信纸以外任何区域（含主窗标题栏非客户区）关闭弹窗；单击顶部弹窗卡片本体打开通知中心，卡片按钮行为不变。

## 2. 入口与调用链

- 入口：标题栏 `NotificationButton` → `src/easyTodo.App/MainWindow.xaml.cs:OnNotificationClick` → `NotificationCenterPopup` 开合。
- 事件源：
  - `ReminderScheduler.ReminderDue` → 运行中到期；交 `ReminderPopupWindow` 排队弹窗，并由 `App.ScheduleDueNotification` 起 5 分钟计时。
  - `ReminderScheduler.ReminderMissed` → 启动补偿；直接 `App.PublishDueNotification` 写入待办到期。
  - `App.FlushPendingDueNotifications` → 退出时把未到点的到期提醒立即写入。
  - `ReminderScheduler.TaskOverdue` → 待办逾期；发布前删除同任务待办到期。
  - `ReminderScheduler.ScanFailed` → 扫描异常，按本地日期去重并提供「重新扫描」。
  - `AiTaskGenerator.Notify` → AI 配置错误，提供「打开模型设置」。
  - `App` 全局异常与保存失败 → 系统错误；异常全文经 `Publish(..., detail:)` 存入 `AppNotification.Detail`。
- 存储：`src/easyTodo.App/Services/NotificationService.cs:Publish` 生成记录 → 清理 7 天前 → 按 `SourceKey` 去重 → 原子写 notifications.json → 发布 `Published`/`Changed`；发布逾期时同一次保存删除同任务到期。`DeleteTaskReminders` 删除该任务的到期与逾期并保存，返回条数；`DeleteAll` 清空并原子保存。
- 弹出策略：`src/easyTodo.App/MainWindow.xaml.cs:OnNotificationPublished` 读 `NotificationsShowImmediately`；`TodoDue` 直接返回，不进即时队列。普通通知在主窗可见、未最小化、未展开画布且通知中心未开时进按钮下方队列，每次一封，8 秒自动关闭；点击卡片本体打开通知中心。
- 已读：直接显示的非到期通知在弹出时标已读，静默通知保持未读，待办到期保持未读；点击信封请求信纸时标已读。
- 列表：`src/easyTodo.App/Views/NotificationCenter.cs:Refresh` 按时间倒序建 `NotificationEnvelope`，更新全部/未读计数与按钮状态；单封 `SetExpanded(true)`；`UpdateReadStates` 在记录消失时重建列表。
- 堆叠：`src/easyTodo.App/Views/NotificationCenter.cs:LayoutCards` 按 55px 信耳步进，展开卡 224px，下一封紧接；`UpdateSize` 保证视口至少 224px，末卡额外保留 152px 高度。
- 悬浮：不做防抖；真实指针移动按目标布局（`GetAnimationBaseValue` 的 `Canvas.Top`/`Height`）命中一次，`HitCardIndex` 后绘制优先；`MouseLeave` 立即压缩；忽略同坐标合成移动。
- 信纸：`src/easyTodo.App/Views/NotificationCenter.cs:RequestLetter` 标已读并经 `NotificationLetterRequested` 传信封屏幕矩形；`MainWindow` 空间不足时先左移弹窗，再调 `NotificationLetterWindow.Open`。
- 信纸动画：`src/easyTodo.App/Views/NotificationLetterWindow.cs:Open` 窗口固定最终大小，只对内容层做 300ms 缩放/平移；`CloseLetter` 反向缩回；打开时 `SetWindowPos(HWND_TOPMOST)` 置顶于通知中心。
- 关闭：`src/easyTodo.App/MainWindow.xaml.cs:OnGlobalPreviewMouseDownForNotification`（`Window` 类级隧道）覆盖主窗与 Popup 独立可视树；`ParentSafely` 兼容 `Run` 等 `ContentElement`；标题栏非客户区由 `HwndSource.AddHook` 监听 `WM_NCLBUTTONDOWN`/`WM_NCLBUTTONDBLCLK` 兜底；500ms 抑制窗口避免主窗与信纸切换焦点互关。
- 任务视图归组：`src/easyTodo.App/Infrastructure/WindowTaskViewSupport.cs:FollowOwner` 把 Popup 与信纸挂主窗 owner 并去掉 `WS_EX_TOOLWINDOW`。
- 动作路由：信封与信纸主按钮触发 `NotificationActionRequested`，附加动作触发 `NotificationAdditionalActionRequested`；主窗 `ExecuteNotificationAction` 按来源（`Toast`/`Center`/`Letter`）分派；完成动作经 `DeleteTaskReminders` 删除两类提醒，来源非 Toast 时保持通知中心并刷新；系统错误附加动作 `CopyErrorInfo` 把 `Detail`（空则 `Message`）写入剪贴板。

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Services/NotificationService.cs` | 模型与本机存储 | Publish、`DeleteTaskReminders` | 六类型、7 天清理、去重、已读、原子保存、`Detail` |
| `src/easyTodo.App/Views/NotificationEnvelope.cs` | 单封信封 | `SetNotification` | 380×152/224、信耳、未读印章、逾期半高高亮、错误摘要 |
| `src/easyTodo.App/Views/NotificationCenter.cs` | 列表、信纸与取信 | Refresh、`LayoutCards`、`RequestLetter` | 筛选、堆叠、悬停命中、单封展开、记录消失重建 |
| `src/easyTodo.App/Views/NotificationLetterWindow.cs` | 独立信纸窗口 | `Open`、`CloseLetter` | 固定窗口大小、内容层动画、置顶、失活关闭 |
| `src/easyTodo.App/Infrastructure/WindowTaskViewSupport.cs` | 浮层归组 | `FollowOwner` | 去 `WS_EX_TOOLWINDOW`，随主窗隐藏 |
| `src/easyTodo.App/MainWindow.xaml.cs` | 入口与动作路由 | `OnNotificationClick`、`ExecuteNotificationAction` | 角标、队列、弹窗定位、关闭处理器、动作来源 |
| `src/easyTodo.App/App.xaml.cs` | 通知来源接线 | `PublishDueNotification` | 订阅提醒事件、延迟补写、退出补写 |
| `src/easyTodo.App/Services/ReminderNotifications.cs` | 到期通知数据 | `ReminderNotifications` | 标题、消息、来源键与 5 分钟延迟共用 |
| `src/easyTodo.App/Services/DueNotificationDelay.cs` | 延迟补写判定 | `DueNotificationDelay` | 任务仍活动且 `ReminderAt` 未变才发布 |
| `src/easyTodo.App/Services/ReminderScanPolicy.cs` | 提醒落点判定 | `ReminderScanPolicy` | 启动补偿 7 天；运行中弹窗窗口 24 小时 |
| `src/easyTodo.App/Views/ReminderPopupWindow.xaml(.cs)` | 桌面到期提醒 | `ReminderPopupWindow` | 三档动画；关闭只关弹窗 |
| `tests/easyTodo.App.Tests/NotificationTests.cs` | 通知回归 | NotificationTests | 存储、堆叠、悬停、信纸、逾期替换与完成删除 |
| `tests/easyTodo.App.Tests/ReminderRoutingAndTrayTests.cs` | 提醒路由回归 | ReminderRoutingAndTrayTests | 来源键、扫描窗口、托盘菜单 |
| `tests/easyTodo.App.Tests/NotificationPreviewTests.cs` | WPF 渲染回归 | NotificationPreviewTests | 六类信封、悬停、信纸与桌面提醒渲染 |

## 4. 数据流 / 关键流程

1. 事件源产生通知，`NotificationService` 在内存与磁盘同一步更新记录，主窗收到 `Published` 刷新角标。
2. 到期事件运行中只进桌面弹窗队列并起 5 分钟计时；完成/延期写库后不再记录，到点仍未处理才补写 `TodoDue`；退出前立即补写；启动补偿直接写 `TodoDue`；发布逾期时删除同任务 `TodoDue`。
3. 打开通知中心读取近 7 天记录；筛选只改展示不删数据。
4. 悬停信封立即展开并推开下方信封，向下扫过逐封接续。
5. 点信封标已读、隐藏印章并请求独立信纸；弹窗保持打开，信纸从信封矩形扩展后固定在弹窗右侧。
6. 信纸主按钮执行动作；任务类可延期，错误类可查看日志或复制报错信息；完成动作删除同任务两类提醒并按来源决定通知中心开合。
7. 关闭信纸缩回原矩形；切换软件时弹窗与信纸同时关闭；「删除全部」清空记录并刷新列表、角标与按钮。

### 视觉与交互规格

- 列表宽 428px，视口至少 224px 且不超过工作区；滚动条隐藏但可滚轮。
- 信封宽 380px，压缩高 152px、展开 224px、步进 55px，展开卡与下一封无间距；单封始终展开。
- 未读印章在头部时间左侧、红色约 −9°、字号 10；内容列左缘 34px。
- 逾期标题字号 18（展开 23），比类型名小一号；摘要框顶 81、高 30，位于类型名块与截止时间行中点；`TaskTitleHighlightBrush` 为 0.5 处硬切的 LinearGradientBrush，只染文字下半部；普通摘要字号 13、框顶 101。
- 类型色 / 信纸底色：到期 `#2B5A4C`/`#EEF1E7`、逾期 `#B07522`/`#F6EAD6`、系统错误 `#A32B2B`/`#F6E2E0`、里程碑 `#2F4FA2`/`#E6EBF6`、AI 配置错误 `#65558C`/`#EEE9F6`、扫描异常 `#4D4740`/`#EFEAE0`。
- 信纸内容宽 560px、外边距 12px；位置为弹窗右侧 8px、顶部下 12px，空间不足先左移弹窗；六类统一 11px 浅色说明副标题，底部三按钮间距 14px；逾期时间块右侧「仍未完成 / UNFINISHED」印章（1.8px 边框、−7°）。
- 动画：信封高度 140ms、卡片位移 190ms、标题 130ms、摘要 90ms（延迟 110ms）、按钮 100ms（延迟 130ms）；抽信 300ms、装回 280ms；均经 `PaperMotion` 缩放，动画结束释放时钟。

## 5. 对外接口

- HTTP：无。
- 服务：`NotificationService.DeleteTaskReminders(taskId)` 删除该任务到期与逾期记录并保存，返回条数（0 不触发 `Changed`）。
- 事件：`NotificationService.Published` / `Changed`，应用内事件，不进同步协议。
- 动作：`NotificationActionKind` 含打开任务、打开 AI 设置、完成任务、重新扫描、延期任务、查看日志、复制报错信息。
- 数据：`AppNotification.Detail` 保存系统错误异常全文，随 notifications.json 持久化。

## 6. 配置与依赖

- 设置：%APPDATA%\easyTodo\config\settings.json 的 `NotificationsShowImmediately`，只作用于普通通知。
- 数据：%APPDATA%\easyTodo\data\notifications.json，原子 `.tmp` 替换。
- 第三方：无；信封、邮戳、齿孔、条纹与条码均由 WPF 程序化绘制。

## 7. 已知限制与注意事项

- 只保留近 7 天且不参与同步，换机不带历史通知。
- 不接系统 Toast；到期提醒是应用内自绘弹窗。
- 进程崩溃或被强杀时不补写到期提醒，正常退出前会立即补写。
- 启动补偿最多回溯 7 天。
- 里程碑类型已有外观与模型，暂无固定事件源。
- 延期只加当前 `ReminderAt`，不改截止时间或重复规则；无可延期提醒时动作失败并提示。
- 工作区过窄时信纸位置受边界限制，无法保证始终完整位于弹窗右侧。
- 完成动作触发列表重建时，滚动位置与各信封展开状态会复位。
- 2026-12-02 前落盘的系统错误通知没有 `Detail`，信纸不展开异常块。

## 8. 业务规则

- [INV-020](../../invariants.md#inv-020) —— 7 天保留、到期延迟补写、逾期替换到期、完成删除两类提醒与来源决定开合。
- [INV-012](../../invariants.md#inv-012) —— 弹层外点击处理器必须放行弹层子树来源。
- [INV-022](../../invariants.md#inv-022) —— 延期经 `SnoozeReminderAsync` 只增加 `ReminderAt`。
- [INV-023](../../invariants.md#inv-023) —— 动画时钟必须释放，列表重建前停止卡片动画。

## 9. 设计理由

- [通知中心本地保留与堆叠交互](decisions/通知中心本地保留与堆叠交互.md) —— 航空信封舞台、55px 信耳与 7 天本地保留。
- [通知中心与信纸使用独立窗口](decisions/通知中心与信纸使用独立窗口.md) —— 信纸脱离通知中心内部布局，避免裁切与层级冲突。
- [通知记录按任务收敛](decisions/通知记录按任务收敛.md) —— 逾期替换到期、完成删除两类记录，避免同一任务多封。
- [待办到期提醒先弹窗后补写通知中心](../../decisions/待办到期提醒先弹窗后补写通知中心.md) —— 运行中只弹窗，5 分钟未处理才入中心。
- [到期提醒五分钟延迟进入通知中心](../../decisions/到期提醒五分钟延迟进入通知中心.md) —— 延迟判定与退出/启动补偿口径。

## 10. 已知坑点

- [通知末卡负边距裁切滚动](pitfalls/通知末卡负边距裁切滚动.md) —— 末卡需额外保留 152px 高度，避免裁切。
- [WPF布局动画完成后残留致滚动偏移](pitfalls/WPF布局动画完成后残留致滚动偏移.md) —— 动画时钟不释放会持续占用布局。
- [通知弹窗与信纸窗口焦点互相关闭](pitfalls/通知弹窗与信纸窗口焦点互相关闭.md) —— 需 500ms 抑制窗口。
- [展开信封挤压后下一封未跟随鼠标](pitfalls/展开信封挤压后下一封未跟随鼠标.md) —— 悬停按目标布局命中，忽略合成移动。
- [信纸窗口尺寸动画高度不生效](pitfalls/信纸窗口尺寸动画高度不生效.md) —— 窗口尺寸不可动画，改为内容层缩放。
- [TextBlock纯文本摘要被误判为高亮标题](pitfalls/TextBlock纯文本摘要被误判为高亮标题.md) —— 高亮判定需区分纯文本摘要。
- [点击通知文本Run触发父级遍历异常](../../pitfalls/点击通知文本Run触发父级遍历异常.md) —— `Run` 是 `ContentElement`，父级遍历走 `ParentSafely`。
