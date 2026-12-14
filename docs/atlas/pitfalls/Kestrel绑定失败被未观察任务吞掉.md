# 同步主机端口绑定失败被未观察任务吞掉

- 影响范围：主机角色的同步可用性；端口被占用/无权限时触发
- 复现条件：主机角色启动应用，58080 已被其他进程占用或被系统排除（如 `WSAEACCES 10013`）

## 表象

日志出现 `Microsoft.Extensions.Hosting.Internal.Host` 的 “Hosting failed to start” 与 `SocketException (10013)`，随后是 `TaskScheduler.UnobservedTaskException` 的 “A Task's exception(s) were not observed…”。界面没有任何通知，应用正常启动，但同步主机不可用；mDNS 仍打印“广告注册成功，端口 58080”，客户端发现后连接失败。

## 根因

主机启动用 `_ = _app.RunAsync(cancellationToken)` 拉起 Kestrel：`WebApplication.RunAsync` 内部才执行端口绑定，返回的 Task 被丢弃，绑定失败无人观察，只在终结器线程触发 `UnobservedTaskException`。而全局 `TaskScheduler.UnobservedTaskException` 处理器当时只写日志，不发布通知；`Host.StartAsync` 只等到了托管服务 `StartAsync` 的 `Task.CompletedTask`，因此看起来启动成功。发现层的 mDNS/UDP 广告独立于 Kestrel 绑定结果，于是广告了一个不可达端点。

## 已采用的修复

- `SyncServerHostedService.StartAsync` 改为 `await _app.StartAsync(cancellationToken)`，失败捕获后回调 `SyncOptions.ServerStartFailed`，不阻断应用启动；成功后才置 `IsListening=true` 并推送本地变更。
- App 订阅 `ServerStartFailed`，用 `SyncServerFailure.Describe` 生成中文原因并发布系统错误通知（携带异常全文）。
- 发现层在 `IsListening=false` 时跳过 mDNS/UDP 广告。
- 全局 `UnobservedTaskException` 处理器补充发布系统错误通知；`TodoStoreSyncAdapter` 的后台缓存刷新补 fault 续接。

## 复发防护

- 约束 [INV-026](../invariants.md#inv-026)：后台任务与启动阶段失败不得静默丢弃；`Task.Run`/`RunAsync` 必须观察异常，需要确认结果的启动服务必须 `await`。
- `tests/easyTodo.Sync.Tests/SyncServerFailureTests.cs` 覆盖 AccessDenied、AddressAlreadyInUse、Aggregate 解包与普通异常回退文案。
- 新增后台任务时检查：异常是否有 try/catch 或 fault 续接；失败是否需要变成用户可见通知。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/局域网同步.md](../features/局域网同步/README.md)、[atlas/features/运行日志.md](../features/运行日志/README.md)
- 触发位置：`src/easyTodo.Sync/Server/SyncServerHostedService.cs`（等待 `_app.StartAsync`）、`src/easyTodo.App/App.xaml.cs`（`UnobservedTaskException` 与 `ServerStartFailed` 通知）、`src/easyTodo.Sync/Discovery/SyncDiscoveryService.cs`（`IsListening` 门控）
