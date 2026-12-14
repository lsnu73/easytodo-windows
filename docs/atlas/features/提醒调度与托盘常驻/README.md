# 提醒调度与托盘常驻

- 最后校验：2026-12-12
- 状态：已上线

## 1. 业务需求

- 使用角色：靠软件提醒到点的用户。
- 使用场景：关掉主窗后软件仍在托盘运行；到期任务右下角滑入提醒弹窗，可就地完成或延期。
- 解决的问题：关窗即退出会漏提醒；弹窗一闪而过、多条提醒互相覆盖会让用户「看不见通知」；假「已通知」还会把提醒永久吞掉。
- 成功标准：每 45 秒扫描一次到期任务并逐封弹窗；完成/延期/关闭三选就地落库；弹窗显示 5 分钟未处理才补写通知中心；应用未运行时到期的提醒由启动补偿直接写通知中心。

## 2. 入口与调用链

- 入口：`App.OnStartup` 初始化 `TrayIconService`（托盘图标 + 菜单）与 `ReminderScheduler`（`IHostedService`）。
- 调度链：`ReminderScheduler.StartAsync` 立即补偿扫描 → 45 秒 `Timer` 周期 → `ScanAsync` 取 `ReminderAt <= now && Active && 未删除 && 未触发`。
- 分支：启动补偿（7 天内到期）→ `ReminderMissed` → `App.PublishDueNotification` 写通知中心；运行期（24h 内到期）→ `ReminderDue` → `App.GetPopup().AddRange` + `App.ScheduleDueNotification` 起 5 分钟计时；超出窗口只记日志。
- 弹窗链：`ReminderPopupWindow.AddRange`（Id 去重入队）→ `ShowNext`（填信封字段 → 播放一次系统提示音 → `PlayPopIn` 滑入 550ms）。
- 动作链：`RunActionAsync` → `Stamp(complete, minutes)` 盖章 → `CompleteAsync` / `SnoozeAsync` 落库 → `SettleAndAdvanceAsync`（停留 1.5s → `PlayFlyOut` 350ms → 下一封或关窗）。
- 延期：`ReminderScheduler.SnoozeAsync` → `TodoService.SnoozeReminderAsync` 直接增加 `ReminderAt`，不按提醒规则重算。
- 关键分支：关闭按钮 / Esc / 关窗只关闭弹窗，不立即写通知中心；5 分钟计时到点用 DueNotificationDelay.ShouldPublish 判定后补写；`App.FlushPendingDueNotifications` 在退出前立即补写。
- 关键数据转换点：去重表落 reminder-state.json（原子写、收敛加载、不进同步）。

- 代码锚点：`src/easyTodo.App/Services/ReminderScheduler.cs:ScanAsync`、`src/easyTodo.App/Services/ReminderScanPolicy.cs:ReminderScanPolicy`、`src/easyTodo.App/Services/DueNotificationDelay.cs:DueNotificationDelay.ShouldPublish`、`src/easyTodo.App/Services/ReminderNotifications.cs:ReminderNotifications`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Services/ReminderScheduler.cs` | 扫描 / 去重 / 补偿 / 延期 | `ScanAsync`、`SnoozeAsync` | 启动补偿发 `ReminderMissed`，周期扫描发 `ReminderDue` |
| `src/easyTodo.App/Services/ReminderScanPolicy.cs` | 落点判定 | `ReminderScanPolicy` | 启动 7 天写通知中心、运行中 24h 弹窗、超出跳过 |
| `src/easyTodo.App/Services/DueNotificationDelay.cs` | 延迟补写判定 | DueNotificationDelay.ShouldPublish、`Delay` | 仍活动、未删除且 `ReminderAt` 未变才补写 |
| `src/easyTodo.App/Services/ReminderNotifications.cs` | 通知数据 | `ReminderNotifications` | 标题、消息、来源键与业务时间共用 |
| `src/easyTodo.Core/TodoService.cs` | 延期写入口 | `SnoozeReminderAsync` | 直接增 `ReminderAt`，更新 LWW 字段后保存广播 |
| `src/easyTodo.App/Services/TrayIconService.cs` | 托盘图标与菜单 | `Initialize`、`LoadAppIcon` | 按 `SM_CXSMICON` 取帧；菜单四项 |
| `src/easyTodo.App/Services/TrayMenuText.cs` | 菜单文案 | `TrayMenuText` | 配对码动态文本与无括号说明 |
| `src/easyTodo.App/Services/AppRestart.cs` | 重启 | `AppRestart` | `--restart` 参数与启动命令构造 |
| `src/easyTodo.App/Assets/app.ico` | 应用图标 | — | 16–256 共 9 档，exe/窗口/托盘/安装包共用 |
| `src/easyTodo.App/Views/ReminderPopupWindow.xaml` | 提醒弹窗 | `AddRange`、`ShowNext`、`SettleAndAdvanceAsync` | 队列、标题区盖章、滑入滑出、每封发声 |
| `src/easyTodo.App/App.xaml.cs` | 组装与补写 | `ScheduleDueNotification`、`FlushPendingDueNotifications` | 托盘接线、5 分钟计时 |
| `tests/easyTodo.App.Tests/ReminderPopupTests.cs` | 回归 | ReminderPopupTests | 空队列、重复提醒、排队、发声、字号与盖章位置 |
| `tests/easyTodo.App.Tests/DueNotificationDelayTests.cs` | 回归 | DueNotificationDelayTests | 5 分钟补写判定 |

## 4. 数据流 / 关键流程

1. 扫描取候选后按 `ReminderScanPolicy` 分流：启动补偿写通知中心、运行期弹窗、超窗口只记日志。
2. 弹窗按队列逐封：`AddRange` 去重入队（当前展示 + `_queue`），`ShowNext` 填字段、发声、滑入。
3. 用户动作 → 盖章（印章标注所选延期分钟）→ 落库 → 停留 1.5s → 滑出 → 下一封。
4. 弹窗显示起 5 分钟计时；到点用 DueNotificationDelay.ShouldPublish 判断（仍活动、未删除、`ReminderAt` 未变）才补写「待办到期」。
5. 应用退出前 `FlushPendingDueNotifications` 取消全部计时并按同口径立即补写。

弹窗版式：360×180 固定版面，浅绿白纸面、淡色封口、缩小降透明的飞机邮票与邮戳、TODO/NN 编号、收件地址线、标题（16.5）、设置时间行（12）、操作条；完成/延期印章落在标题区（`SealStamp`，210×60）。

动画铁律：入场只动位移/缩放、无旋转无淡入，且**必须在 `Show()` 之后 `Begin`**。

## 5. 对外接口

- 事件：`ReminderDue`（弹窗）、`ReminderMissed`（通知中心）、`GlobalRaised` 之外的托盘菜单回调。
- 进程：单实例互斥体；`--restart` 拉起新实例并 `WaitOne(10s)` 等旧实例释放锁。
- HTTP / 定时任务：无（扫描用进程内 `Timer`）。

## 6. 配置与依赖

- 数据文件：reminder-state.json（去重表，不进同步）。
- 第三方：WinForms 托盘（`UseWindowsForms` 的 WindowsDesktop SDK），需在 csproj 显式补回 `System.IO` 隐式 using。
- 资源：`Assets/app.ico`（csproj `ApplicationIcon` + `<Resource>`）。

## 7. 已知限制与注意事项

- 扫描周期当前 45 秒，按用户决定后续改为固定 1 分钟（任务时间最小单位为分钟）。
- 每个提醒时刻只弹一次（去重表）；改提醒时间或延期可再次触发。
- 5 分钟延迟固定为 `DueNotificationDelay.Delay`；关闭弹窗不取消计时，完成或延期会在到点时跳过。
- 启动补偿最多回溯 7 天；进程崩溃或强制结束时不会补写未处理提醒。
- 「重启软件」拉起新实例后最多等 10 秒单实例锁；旧实例退出过慢时新实例提示已在运行并退出。
- 托盘已无测试提醒、测试通知、重新生成配对码与撤销设备入口——设备管理只在设置资料卷同步页。

## 8. 业务规则

- [INV-017](../../invariants.md) —— 内部交互静音；只有提醒实际显示时播放一次系统提示音。
- [INV-020](../../invariants.md) —— 通知保留近 7 天且不进同步；运行中只弹桌面提醒，5 分钟后仍未处理才补写通知中心。
- [INV-022](../../invariants.md) —— 提醒延期必须经 `SnoozeReminderAsync`，不得走会重算 `ReminderAt` 的普通更新。
- [INV-019](../../invariants.md) —— 弹窗动画必须读 `PaperMotion`，三档时长统一。

## 9. 设计理由

- [提醒通知改航空信封版式与交互定稿](decisions/提醒通知改航空信封版式与交互定稿.md) —— 行式卡片还原不了信封构图，且失焦即收会让提醒被吞。
- [待办到期提醒先弹窗后补写通知中心](../../decisions/待办到期提醒先弹窗后补写通知中心.md) —— 先给即时操作入口，未处理才落通知中心。
- [到期提醒五分钟延迟进入通知中心](../../decisions/到期提醒五分钟延迟进入通知中心.md) —— 给用户处理窗口，避免边处理边刷通知。
- [提醒延期使用专用写入口](../../decisions/提醒延期使用专用写入口.md) —— 普通更新会按提醒规则重算，延期会被覆盖。
- [托盘菜单精简与重启实现](../../decisions/托盘菜单精简与重启实现.md) —— 托盘只留四项，重启用新实例 + 单实例锁交接。
- [托盘与 WinForms 混用](decisions/托盘与WinForms混用.md) —— 托盘走 WinForms NotifyIcon，与 WPF 混用的取舍。

## 10. 已知坑点

- [提醒弹窗退出期失活重入 Close 崩溃](pitfalls/提醒弹窗退出期失活重入Close崩溃.md) —— 退出期仍派发失活消息，`Deactivated → Close()` 重入抛错。
- [弹窗动画时钟停走致不可见或裁切](pitfalls/弹窗动画时钟停走致不可见或裁切.md) —— 在 `Show()` 前 `Begin`，动画时钟不走。
- [WinForms 混用与 Toolkit 包编译怪癖](pitfalls/WinForms混用与Toolkit包编译怪癖.md) —— 混用 WinForms 会带进编译与 using 问题。
- [托盘图标模糊且视觉偏小](../../pitfalls/托盘图标模糊且视觉偏小.md) —— 未按 `SM_CXSMICON` 取帧，托盘图标发虚。
