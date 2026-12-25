# 运行日志

- 最后校验：2026-12-12
- 状态：已上线

## 1. 业务需求

应用把启动、任务操作、存储、提醒、同步与桌面组件的运行情况写入本地文件，便于排障。日志分调试、操作信息、警告、错误四级；按日期分文件，单文件达 10 MB 继续滚动，保留 30 天；只在本地保存，不上传。

日志文案面向人阅读：调试、信息与错误消息写成中文完整句，技术参数以句内名称和数值出现，不写 `hwnd=0x.. isDesktop=True` 之类英文键值串；异常必须随消息传入以保留堆栈。Microsoft Hosting/Kestrel 的英文 Info 不落文件，只保留 Warning 及以上。

除托管异常外，还需记录两类退出信息：

1. **退出原因**：托盘关闭/重启、更新重启、保存失败关闭、检测到已有实例、Windows 关机/注销、未处理异常；退出时写中文原因与退出代码。
2. **异常退出恢复**：`Environment.FailFast`、原生崩溃、强杀与断电不触发托管未处理异常，也不执行 `finally`。启动时写会话标记，正常退出删除；下次启动发现标记仍在时写「上次运行未正常退出」，并从 Windows 事件日志导入 `.NET Runtime` / `Application Error` 的 easyTodo 崩溃堆栈。

## 2. 入口与调用链

- 启动：`src/easyTodo.App/App.xaml.cs:OnStartup` 先调 `AppLogging.Configure` 再建 Host，使单实例检查、DI 组装与服务启动阶段的日志都能落盘。
- 配置：`src/easyTodo.App/Services/AppLogging.cs:Configure` 建 Serilog 全局日志器，路径 `%APPDATA%\easyTodo\logs\easyTodo-.log`，`RollingInterval.Day`、`retainedFileTimeLimit=30`、`fileSizeLimitBytes=10 MB`、`rollOnFileSizeLimit=true`；`MinimumLevel.Override("Microsoft", Warning)` 收敛框架英文 Info。
- Host：`Host.CreateDefaultBuilder().UseSerilog()`（`src/easyTodo.App/App.xaml.cs`）把框架日志转入同一日志器；业务代码直接用 Serilog 静态 `Log`，不再 `Console.WriteLine`。
- 组件诊断：`src/easyTodo.App/Services/WidgetLog.cs:Write` 保留调用入口，内部转 `Log.Debug`；显示/关闭日志已移除，只留画布点击/放置与分步族展开等低频诊断。
- 同步网络活动：主机记 SSE 建连/断开、撤销、变更推送；客户端记连接、中断与重连间隔、恢复、需重配对或已撤销；发现层记新主机。同步结果按设备名表达方向与条数，不记录 PIN/Token/证明/配对码/任务标题。
- 全局异常：`DispatcherUnhandledException` 写 Error，`AppDomain.UnhandledException` 写 Fatal，UI 线程异常记录后保活；`TaskScheduler.UnobservedTaskException` 写 Error、发布系统错误通知并标已观察；`FirstChanceException` 只记 `AccessViolationException`、`SEHException`、`OutOfMemoryException`、`BadImageFormatException` 四类。
- 退出原因：`src/easyTodo.App/App.xaml.cs:RequestExit` 记 `ExitReason`；`OnExit` 写「应用退出，退出原因：…，退出代码 …」；更新重启在 `src/easyTodo.App/Services/UpdateService.cs:ApplyAndRestart` 先写原因并清理会话标记。
- 异常退出恢复：`src/easyTodo.App/Services/CrashLogRecovery.cs:BeginSession` 在单实例检查通过后执行，检查 `session.open`，必要时 `ImportSystemCrashEvents` 读事件日志；`EndSession` 在 `OnExit` 与 `OnSessionEnding` 调用；更新器直接结束进程前由 `UpdateService` 清理标记。
- 同步服务器：`src/easyTodo.Sync/Server/SyncServerHostedService.cs:StartAsync` 用 `builder.Logging.AddSerilog(Log.Logger)` 接入 Kestrel 日志。
- 退出：`src/easyTodo.App/App.xaml.cs:OnExit` 停 Host 后调 `AppLogging.Close`，执行 `Log.CloseAndFlush`，避免丢缓冲日志。

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Services/AppLogging.cs` | 日志配置 | `Configure`、`Close` | 目录、按天滚动、30 天、10 MB、格式 |
| `src/easyTodo.App/Services/CrashLogRecovery.cs` | 异常退出恢复 | `BeginSession`、`EndSession` | 会话标记、事件日志导入、纯函数解析 |
| `src/easyTodo.App/Services/ExitReason.cs` | 退出原因 | `ExitReason` | 枚举、中文文案与会话结束映射 |
| `src/easyTodo.App/App.xaml.cs` | 生命周期接入 | `OnStartup`、`OnExit`、`RequestExit` | 初始化、Host、全局异常、会话标记、退出刷新 |
| `src/easyTodo.App/Services/UpdateService.cs` | 更新退出 | `ApplyAndRestart` | 更新前写原因并清标记，失败恢复 |
| `src/easyTodo.App/Views/SaveFailureDialog.xaml.cs` | 保存失败退出 | `SaveFailureDialog` | 关闭时登记退出原因 |
| `src/easyTodo.App/Views/TaskComposerOverlay.xaml.cs` | 输入区面包屑 | `TaskComposerOverlay` | 输入法组合与标题拆分，仅记录长度 |
| `src/easyTodo.App/Services/WidgetLog.cs` | 组件诊断入口 | `Write` | 转 Serilog Debug，调用点不变 |
| `src/easyTodo.App/Services/ForegroundWatcher.cs` | 前台监听 | `ForegroundWatcher` | 只做壳类名判定，不写前台切换日志 |
| `src/easyTodo.Core/Storage/JsonFileStore.cs` | 存储日志 | `JsonFileStore` | 加载、保存、备份、失败阶段与异常 |
| `src/easyTodo.Core/TodoService.cs` | 任务操作日志 | `TodoService` | 增删改、完成、恢复、前置、墓碑清理 |
| `src/easyTodo.Core/Scheduling/HolidayCalendar.cs` | 节假日日志 | `HolidayCalendar` | 缓存、超时、空数据、手动刷新 |
| `src/easyTodo.Sync/Discovery/SyncDiscoveryService.cs` | 发现日志 | `SyncDiscoveryService` | 广告、扫描、探活与失败原因 |
| `src/easyTodo.Sync/Server/SyncServerHostedService.cs` | 同步日志 | `StartAsync` | Kestrel、配对、鉴权、SSE；不记敏感值 |
| `src/easyTodo.Sync/Client/SyncClientHostedService.cs` | 客户端日志 | `SyncClientHostedService` | SSE 重连、对账、退避 |

## 4. 数据流 / 关键流程

1. 启动创建日志目录与 Serilog 日志器。
2. 单实例检查通过后写会话标记；上次标记未清理时写异常退出警告并导入崩溃事件。
3. 业务按级别写中文完整句；异常经 `Log.Error(ex, ...)` / `Log.Warning(ex, ...)` 保留堆栈；框架英文 Info 被级别覆盖跳过。
4. 文件 Sink 按日期命名；当前文件达 10 MB 生成同日后续文件。
5. 写入与滚动时清理超过 30 天的文件。
6. 退出时写退出原因、停 Host、清会话标记、刷新并关闭日志器；关机/注销与更新重启同样清标记。

输出格式含时间、级别、来源上下文、消息与异常堆栈。任务操作只记任务 Id 与必要状态，不记标题；同步日志不记配对码、Token 与 API Key。

## 5. 对外接口

无 HTTP 接口或事件。日志文件由用户在本机 `%APPDATA%\easyTodo\logs\` 查看。

## 6. 配置与依赖

- 第三方：Serilog、Serilog.Sinks.File、Serilog.Extensions.Hosting、Serilog.Extensions.Logging。
- 环境变量：无，日志目录固定为 `%APPDATA%`。
- 包版本固定在 `src/easyTodo.App/easyTodo.App.csproj`、`src/easyTodo.Core/easyTodo.Core.csproj`、`src/easyTodo.Sync/easyTodo.Sync.csproj`。

## 7. 已知限制与注意事项

- 日志可能含设备名、IP、任务 Id 与文件路径；分享前应检查。
- 没有日志查看器、压缩归档或远程上传。
- 30 天保留按文件时间计算；10 MB 上限避免异常高频日志占满磁盘。
- `FailFast`、原生崩溃与强杀无法被托管事件捕获；只能由下次启动的会话标记发现并从事件日志导入；事件日志被清或不可读时只能记「上次运行未正常退出」。
- 会话标记在 `%APPDATA%\easyTodo\logs\session.open`；强制结束或断电后保留、下次按异常退出处理，属预期行为。

## 8. 业务规则

- [INV-018](../../invariants.md#inv-018) —— 统一 Serilog、按天保留 30 天、级别与堆栈要求，禁止记录敏感值。
- [INV-025](../../invariants.md#inv-025) —— 输入法组合栈内不得同步改写文本或切换焦点。
- [INV-026](../../invariants.md#inv-026) —— 后台与启动阶段失败不得静默丢弃，未观察任务必须发布系统错误通知。

## 9. 设计理由

- [统一使用Serilog按天保留30天日志](decisions/统一使用Serilog按天保留30天日志.md) —— 用成熟日志器替换控制台与自定义写文件。
- [异常退出检测与系统崩溃记录导入](decisions/异常退出检测与系统崩溃记录导入.md) —— 会话标记 + 事件日志导入覆盖托管异常触达不到的退出。
- [运行日志文案使用中文可读句](decisions/运行日志文案使用中文可读句.md) —— 面向人阅读，技术参数以句内名称与数值表达。

## 10. 已知坑点

- [输入法批量提交触发WPF-FailFast闪退](../../pitfalls/输入法批量提交触发WPF-FailFast闪退.md) —— 输入法组合栈内改写文本会触发 FailFast。
- [Kestrel绑定失败被未观察任务吞掉](../../pitfalls/Kestrel绑定失败被未观察任务吞掉.md) —— 后台启动结果必须 await 并可上报失败。
