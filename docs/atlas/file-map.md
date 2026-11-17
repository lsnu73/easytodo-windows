# 文件 → 功能反查表

最后校验：2026-11-18

| 文件 | 功能 | 说明 |
|---|---|---|
| src/easyTodo.Core/Models/TodoTask.cs | 任务模型与存储 | 权威模型（第 4 章） |
| src/easyTodo.Core/Abstractions/ITodoStore.cs | 任务模型与存储 | 存储接口 |
| src/easyTodo.Core/Abstractions/ITodoService.cs | 任务服务与视图 | 服务接口（第 5 章） |
| src/easyTodo.Core/Abstractions/IConflictResolver.cs | 局域网同步 | 裁决抽象（云端替换点） |
| src/easyTodo.Core/Storage/JsonFileStore.cs | 任务模型与存储 | 原子写 + 收敛 + 迁移 |
| src/easyTodo.Core/Storage/LoadConvergence.cs | 任务模型与存储 | 收敛加载纯函数 |
| src/easyTodo.Core/TimeParsing/NaturalTimeParser.cs | 中文时间解析 | 入口纯函数（第 6 章） |
| src/easyTodo.Core/TimeParsing/TimeRules.cs | 中文时间解析 | 规则表 |
| src/easyTodo.Core/Scheduling/ReminderCalculator.cs | 提醒与重复 | 提醒策略推导 |
| src/easyTodo.Core/Scheduling/RecurrenceCalculator.cs | 提醒与重复 | 重复 NextOccurrence |
| src/easyTodo.Core/Scheduling/HolidayCalendar.cs | 提醒与重复 | 法定节假日/调休 |
| src/easyTodo.Core/Relations/TaskRelationValidator.cs | 分步任务与父子关系 | 单父/禁环/级联 |
| src/easyTodo.Core/Sync/SyncContracts.cs | 局域网同步 | 协议契约 + SyncOptions |
| src/easyTodo.Core/Sync/LastWriteWinsResolver.cs | 局域网同步 | LWW 裁决 |
| src/easyTodo.SyncServer/SyncEndpoints.cs | 局域网同步 | Minimal API 端点 |
| src/easyTodo.SyncServer/SyncServerHostedService.cs | 局域网同步 | Kestrel 托管 |
| src/easyTodo.SyncServer/ServiceCollectionExtensions.cs | 局域网同步 | AddTodoSyncServer |
| src/easyTodo.Client/SyncClientHostedService.cs | 局域网同步 | 心跳/对账 |
| src/easyTodo.Client/SyncTrigger.cs | 局域网同步 | 防抖即时同步 |
| src/easyTodo.Client/Discovery/MdnsAdvertiser.cs | 局域网同步 | 主机注册 |
| src/easyTodo.Client/Discovery/MdnsDiscovery.cs | 局域网同步 | 客户端发现 |
| src/easyTodo.Client/Pairing/PairingService.cs | 局域网同步 | 配对换 token |
| src/easyTodo.Client/ServiceCollectionExtensions.cs | 局域网同步 | AddTodoSyncClient |
| src/easyTodo.App/App.xaml.cs | 纸堆主界面 | Host 组装（3.3） |
| src/easyTodo.App/MainWindow.xaml(.cs) | 纸堆主界面 | 主窗 |
| src/easyTodo.App/Views/*.xaml | 各视图 | TaskList/Calendar/Canvas/Settings/DesktopWidget |
| src/easyTodo.App/Views/StepViews/*.xaml | 分步任务与父子关系 | 时间线/图形展示 |
| src/easyTodo.App/ViewModels/*.cs | 各视图 | MVVM |
| src/easyTodo.App/Services/ReminderScheduler.cs | 提醒与重复 | 到期扫描 |
| src/easyTodo.App/Services/ToastService.cs | 提醒与重复 | 系统通知 |
| src/easyTodo.App/Services/AiTaskGenerator.cs | AI任务生成 | 生成管线 |
| src/easyTodo.App/Ai/ProviderCatalog.cs | AI任务生成 | providers.json 收敛 |
| src/easyTodo.App/Ai/RequestBodyComposer.cs | AI任务生成 | 请求体合并纯函数 |
| src/easyTodo.App/Ai/CredentialStore.cs | AI任务生成 | 凭据管理器主密钥 |
| src/easyTodo.App/Ai/PromptBuilder.cs | AI任务生成 | 提示词 |
| src/easyTodo.App/Services/ForegroundWatcher.cs | 桌面组件 | 前台监听 |
| src/easyTodo.App/Services/WidgetVisibilityService.cs | 桌面组件 | 可见性策略 |
| src/easyTodo.App/Update/VelopackWiring.cs | 自动更新 | Velopack 接线 |

| src/easyTodo.Core/TodoService.cs | 任务服务与视图 | 服务实现（串行写+缓存） |
| src/easyTodo.Core/Sync/TasksChangedMessage.cs | 任务服务与视图 | 变更广播 |
| src/easyTodo.Core/TimeParsing/NaturalTimeResult.cs | 中文时间解析 | 结果记录 + Hint |
| src/easyTodo.App/Views/SheetView.xaml(.cs) | 纸堆主界面 | 单张纸控件 |
| src/easyTodo.App/Views/DetailSheet.xaml(.cs) | 纸堆主界面 | 详情纸控件 |
| src/easyTodo.App/Views/ReminderPopupWindow.xaml(.cs) | 提醒调度与托盘常驻 | 应用内提醒弹窗 |
| src/easyTodo.App/Services/TrayIconService.cs | 提醒调度与托盘常驻 | 托盘图标 |
| src/easyTodo.App/Services/SettingsStore.cs | 桌面组件 | settings.json |
| src/easyTodo.App/Services/CanvasLayoutStore.cs | 画布视图 | 布局持久化 |
| src/easyTodo.App/ViewModels/TaskItemViewModel.cs | 纸堆主界面 | 条目 VM |
| src/easyTodo.App/ViewModels/DetailViewModel.cs | 纸堆主界面 | 详情 VM（500ms 防抖） |
| src/easyTodo.App/ViewModels/CanvasViewModel.cs | 画布视图 | 画布 VM |
| src/easyTodo.App/Ai/ApiKeyCipher.cs | AI任务生成 | AES-256-GCM |
| src/easyTodo.App/Ai/AiConfigFileService.cs | AI任务生成 | 文件服务 + 明文迁移 |
| src/easyTodo.App/Ai/ProviderModels.cs | AI任务生成 | providers.json 模型 |
| src/easyTodo.App/Ai/ProviderCatalog.cs | AI任务生成 | 收敛器 |
| src/easyTodo.App/Ai/AiTaskGenerator.cs | AI任务生成 | 生成管线（Ai/） |
| src/easyTodo.App/Services/ReminderScheduler.cs | 提醒调度与托盘常驻 | 到期扫描（实装） |
| src/easyTodo.App/Services/ForegroundWatcher.cs | 桌面组件 | 前台监听（实装） |
| src/easyTodo.App/Services/WidgetVisibilityService.cs | 桌面组件 | 可见性策略（实装） |
| src/easyTodo.App/Services/ToastService.cs | 提醒调度与托盘常驻 | Toast（? 降级 stub） |
| src/easyTodo.Client/SyncTrigger.cs | 局域网同步 | 500ms 防抖触发器（实装） |
| tests/easyTodo.Core.Tests/TodoServiceTests.cs | 任务服务与视图 | 15 用例 |
| tests/easyTodo.Core.Tests/NaturalTimeParserTests.cs | 中文时间解析 | 40 用例 |
| tests/easyTodo.Core.Tests/LastWriteWinsResolverTests.cs | 局域网同步 | 7 用例 |
| tests/easyTodo.Core.Tests/Storage/JsonFileStoreTests.cs | 任务模型与存储 | 8 用例 |
| tests/easyTodo.Ai.Tests/RequestBodyComposerTests.cs | AI任务生成 | 12 用例 |
| tests/easyTodo.Ai.Tests/ProviderCatalogTests.cs | AI任务生成 | 13 用例 |
| tests/easyTodo.Ai.Tests/ApiKeyCipherTests.cs | AI任务生成 | 5 用例 |

<!-- file-tree:start -->
<!-- file-tree:end -->
