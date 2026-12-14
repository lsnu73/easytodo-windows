# 统一使用 Serilog 按天保留 30 天日志

- 状态：已采纳
- 关联约束：INV-018
- 关联坑点：暂无

## 背景

应用原有日志分为两条通道：业务代码直接调用 `Console.WriteLine`，桌面组件和全局异常写入自定义 `widget.log`。WinExe 运行时标准输出不可靠，`widget.log` 又没有日期、级别和保留策略，无法满足问题排查和磁盘占用控制要求。用户要求统一使用 Serilog，记录操作信息、警告和错误，按日期切片并保留 30 天。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：Serilog 文件 Sink，全局静态日志器，Host 与 Kestrel 共用 | 接入简单；支持级别、异常堆栈、日期滚动和时间保留；下层项目可直接记录日志 | 全局日志器需要统一初始化；测试进程未初始化时不写文件 |
| B：仅 Host 使用 `ILogger<T>`，逐类注入 | 与 DI 结合紧，测试替换方便 | Core/Client/SyncServer 需要额外抽象和大量构造参数；静态工具类不便使用 |
| C：继续使用自定义文件日志，只补日期和清理 | 不增加依赖 | 需要自行实现级别、滚动、并发和保留策略，重复造轮子 |

## 结论与理由

采用方案 A。App 启动时创建 Serilog 全局日志器，文件写入 `%APPDATA%\easyTodo\logs\easyTodo-.log`，按天滚动，单文件 10 MB，保留 30 天。Host 和 Kestrel 接入同一日志器，业务代码统一调用 Serilog 静态方法。日志不记录 API Key、Bearer Token、配对码或任务标题，避免本地日志泄露敏感信息。

如果未来需要远程日志、用户自定义保留期或多个应用实例同时写同一日志目录，应重新评估全局静态日志器和当前保留策略。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/运行日志.md](../README.md)
- 核心文件：`src/easyTodo.App/Services/AppLogging.cs`（`Configure`）、`src/easyTodo.App/App.xaml.cs`（启动初始化）、`src/easyTodo.App/App.xaml.cs`（退出刷新）、`src/easyTodo.Sync/Server/SyncServerHostedService.cs`（Kestrel 接入）
