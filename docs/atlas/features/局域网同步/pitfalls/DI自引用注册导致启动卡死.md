# DI 自引用注册导致启动卡死（有进程、无窗口、无日志）

- 影响范围：应用启动路径（App.OnStartup）；任何使用 `AddTodoSyncServer/Client` 的装配
- 复现条件：扩展方法内 `services.AddSingleton(optionsFactory)` 且调用方传入的工厂是 `sp => sp.GetRequiredService<SyncOptions>()`

## 表象

进程存在、内存 ~50MB、`Responding=True`，但 `MainWindowHandle=0`、控制台零输出（连 Hosting lifetime 日志都没有）。用户视角：「有进程但没有任何页面」。注意它**不崩溃**——进程一直活着。

## 根因

`AddTodoSyncServer/Client` 扩展方法内部执行了 `services.AddSingleton(optionsFactory)`，而调用方传入的工厂是 `sp => sp.GetRequiredService<SyncOptions>()`——后注册覆盖前注册，`SyncOptions` 的工厂变成"解析 SyncOptions 自己"，DI 容器解析时无限递归（StackGuard 捕获后反复重试）。主窗从未走到 `Show()`。

用 `dotnet-stack report -p <pid>` 抓主线程堆栈看到 `b__6_5 → GetRequiredService → VisitRootCache → …` 无限循环定位。

## 已采用的修复

扩展方法只注册 HostedService，在工厂内消费 `optionsFactory(sp)` 的返回值，不再注册 SyncOptions（`SyncServerHostedService`/`SyncClientHostedService` 经构造函数注入实例）：

- `src/easyTodo.Sync/Composition/ServiceCollectionExtensions.cs`
- `src/easyTodo.Sync/Composition/ServiceCollectionExtensions.cs`

## 复发防护

- **INV-004**（docs/atlas/invariants.md）：DI 扩展方法不得注册调用方传入工厂所指向的类型；SyncOptions 唯一注册点在 App.xaml.cs。
- 启动验证必须检查 `MainWindowHandle != 0`，不能只看进程存活（冒烟脚本教训）。
- ? 单实例保护未实现（用户双击两次会开两个窗口），待办见 atlas tech-debt。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/局域网同步.md](../README.md)
- 触发位置：`src/easyTodo.App/App.xaml.cs` ConfigureServices 的同步注册段
