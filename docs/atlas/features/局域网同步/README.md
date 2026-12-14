# 局域网同步

- 最后校验：2026-12-13
- 状态：已上线（桌面端 v3）；Android 客户端待开发

## 1. 业务需求

- 使用角色：同一局域网里用多台设备的用户。
- 使用场景：一台 Windows 电脑作主机，桌面客户端经 mDNS/UDP 发现主机，输入六位配对码换取设备令牌，之后自动同步。
- 解决的问题：手工导出/导入任务会丢数据、冲突；若客户端把「拉回来的数据」当本地修改回传，会形成无限同步回声。
- 成功标准：本地编辑 30 秒内推到主机并广播给其他设备；断网重连后自动补发；只有真实网络会话才显示「同步中」。

协议与配对、发现、同步、游标、会话逻辑全部集中在单一 `easyTodo.Sync` 模块，App 只做设置映射、存储适配、变更触发与界面展示。

## 2. 入口与调用链

- 入口：`src/easyTodo.App/App.xaml.cs` 的 DI 把 `SyncOptions` 工厂（读 settings.json 的 Role/SyncDeviceId/SyncStoreId/SyncHostUrl/SyncToken/SyncManualDisconnect/SyncHostPort）+ `TaskStore`（适配器）+ `StatusChanged` + `ServerStartFailed` 交给 `AddEasyTodoSync`，按角色启动 `SyncServerHostedService` / `SyncClientHostedService` / `SyncDiscoveryService`。
- 存储：`JsonFileStore` → `SyncTaskRepository`（`ITodoStore` / `IFullTaskStore` / `ISyncOperationStore`）：本地保存 diff 当前任务 → 追加发件箱 → 原子写任务表；远端应用在同一把写锁内读取、合并、写任务表，不产生发件箱。
- 主机启动：读 sync-server-state.json（StoreId/revision）与任务最大 `Revision` 取大 → `ReplayOperationLogAsync` 按版本升序重放 → Kestrel 绑定 `http://0.0.0.0:{SyncHostPort}` → 绑定成功才 `PushHostLocalChangesAsync` 消费退出前未推送的发件箱。
- 主机端点（HTTP camelCase）：/api/v1/health（匿名）、`/api/v1/pair/challenge`、`/api/v1/pair/confirm`、`/api/v1/sync`、/api/v1/events（SSE：`ready` + `revision`、20 秒 keepalive）、`/api/v1/heartbeat`、`/api/v1/disconnect`。
- 客户端启动：有 Token 且未手动断开 → 探活取 `StoreId` → `ConnectAsync`（初始化 SSE + 30 秒心跳 + 首轮对账）。
- 对账：`SyncClientHostedService.SyncOnceAsync` —— 读发件箱（单次最多 1000 条）→ 请求带 storeId/cursor/fullSync/mergeLocal/changes → 只确认并删除本次真正发送的操作 → 剩余操作触发下一轮。
- 关键分支：全量条件 = 无状态文件或离线超过 30 天；`resetRequired` 用主机集合替换本地但保留未发送发件箱；`401` 需重新配对，`403` 设备已撤销；SSE 断线退避 2s→60s→120s，30 分钟后停止；失败退避 5s/15s/60s。
- 关键数据转换点：`SyncClientBridge` 把 `TasksChangedMessage` 转成 30 秒防抖上传，来自同步的刷新（FromSync）直接忽略；网络恢复立即对账。

- 代码锚点：`src/easyTodo.Sync/Contracts/SyncContracts.cs:SyncOptions`、`src/easyTodo.Sync/Protocol/SyncProtocol.cs:SyncProtocol`、`src/easyTodo.Sync/Server/SyncServerHostedService.cs:SyncServerHostedService`、`src/easyTodo.Sync/Server/SyncOperationLog.cs:SyncOperationLog`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.Sync/Contracts/SyncContracts.cs` | 契约 | `SyncOptions`、`ISyncTaskStore`、`ISyncOperationStore`、`SyncStatus` | 含 `Port` / `ServerStartFailed`；协议常量版本 3 |
| `src/easyTodo.Sync/Protocol/SyncProtocol.cs` | 协议纯函数 | `SyncProtocol` | LWW、墓碑级联、PIN HMAC 证明、Token 哈希、配对限流 |
| `src/easyTodo.Sync/Server/SyncServerHostedService.cs` | 主机引擎 | `SyncServerHostedService`、`ConnectedDevices`、`PairedDevicesChanged` | Kestrel、端点、设备表、SSE 通道、主机发件箱消费、操作日志重放 |
| `src/easyTodo.Sync/Server/SyncOperationLog.cs` | 操作日志 | `SyncOperationLog` | 启动重放后清空，只覆盖未压实尾部 |
| `src/easyTodo.Sync/Server/SyncServerFailure.cs` | 绑定失败文案 | `SyncServerFailure` | 按 `SocketError` 归类并引导改端口 |
| `src/easyTodo.Sync/Client/SyncClientHostedService.cs` | 客户端引擎 | `SyncOnceAsync` | 发件箱上传与确认、SSE 重连、心跳、全量/增量对账、游标 |
| `src/easyTodo.Sync/Discovery/SyncDiscoveryService.cs` | 发现 | `SyncDiscoveryService` | mDNS `_easytodo._tcp` + UDP 58082；主机未监听时跳过广告 |
| `src/easyTodo.Sync/Composition/ServiceCollectionExtensions.cs` | 组装 | `AddEasyTodoSync` | 按角色启动三个 HostedService |
| `src/easyTodo.App/Infrastructure/Sync/SyncTaskRepository.cs` | 事务型存储 | `SyncTaskRepository` | 发件箱、任务表、远端写锁、启动补写 |
| `src/easyTodo.App/Infrastructure/Sync/TodoStoreSyncAdapter.cs` | 适配 | `TodoStoreSyncAdapter` | 远端写入后刷新 `TodoService` 缓存 |
| `src/easyTodo.App/Infrastructure/Sync/SyncUiService.cs` | 界面门面 | `SyncUiService`、`SetHostPort` | 配对/连接/断开/撤销/候选刷新/改名/手动同步 |
| `src/easyTodo.App/Infrastructure/Sync/SyncHostPort.cs` | 地址与端口 | `SyncHostPort.TryParse`、`SyncHostPort.Endpoint` | 1–65535 校验 |
| `src/easyTodo.App/Infrastructure/Sync/PortOccupancy.cs` | 占用检测 | `PortOccupancyProbe.Check`、`PortOccupancyText.Describe` | 先查 TCP 属主表，再以独占绑定兜底 |
| `src/easyTodo.App/ViewModels/SyncStatusText.cs` | 芯片文案 | `SyncStatusText.Format` | 按 `SyncPhase` 与最近成功时间生成 |
| `src/easyTodo.App/Views/SettingsDocumentsOverlay.cs` | 同步连接页 | — | 角色、配对、设备、发现、连接；本机 IP 只读 `IP:端口` |
| `tests/easyTodo.Sync.Tests/SyncServerIntegrationTests.cs` | 回归 | SyncServerIntegrationTests | 进程内 Kestrel：配对、fail-closed、双向收敛、旧版本拒绝、字段契约 |

## 4. 数据流 / 关键流程

1. 配对：`challenge`（deviceId 必须 GUID）→ 客户端 `HMAC-SHA256(PIN, …)` → `confirm`；挑战 60 秒有效、成功即消费，重放返回 `409 challenge_used`；错误 PIN/过期/设备不符统一 `pair_failed`。
2. 鉴权：`Authorization: Bearer <token>`；主机只存 `SHA-256(token)` 并反查设备；请求体设备与令牌绑定设备不符返回 403；`/sync`、/events、`/heartbeat`、`/disconnect` 一律 fail-closed。
3. 发件箱：本地保存先持久化待发操作再写任务表；每条含本地唯一标识、完整任务快照与入队时间；删除用墓碑表达；主机确认后才删除。
4. 主机确认：`/sync` 的读取、合并、保存、分版本在同一任务写锁内完成；主机本地编辑走同一条发件箱链路，不整表写回覆盖在途任务。
5. 版本与游标：每应用一条变更推进版本；客户端按游标拉 `revision > cursor`；被拒绝的旧版本连同主机权威版本一起下发。
6. 记录级 LWW：`UpdatedAt` 新者胜，平局 `DeviceId` 字典序大者胜；数据空间有持久化 `StoreId` 与单调递增版本。
7. 首次合并：数据空间不同时询问「合并本地任务 / 以主机为准 / 取消」；合并把全部本地任务登记为待发操作，可分批上传；以主机为准清空发件箱。
8. 日志：记录设备 SSE 建立/断开、撤销、发件箱推送、客户端连接与重连间隔、发现新主机；同步结果按设备名表达方向（上传/应用/拒绝/下发条数，版本 N）；不记录 PIN、证明、Token、配对码、任务内容。

## 5. 对外接口

- HTTP：/api/v1/health、`/pair/challenge`、`/pair/confirm`、`/sync`、/events（SSE）、`/heartbeat`、`/disconnect`；字段 camelCase。
- 发现：mDNS `_easytodo._tcp`（TXT ver/id/store/name，SRV 实际端口）+ UDP 58082 `DISCOVER`→`OFFER`。
- 事件：`PairedDevicesChanged`、`StatusChanged`、`ServerStartFailed`。

## 6. 配置与依赖

- settings.json：`SyncHostPort`（默认 58080）、`SyncDeviceId`、`SyncStoreId`、`SyncHostUrl`、`SyncToken`、`SyncManualDisconnect`。
- 数据文件（`%APPDATA%\easyTodo\data\`）：sync-outbox.json、sync-operation-log.json、sync-server-state.json、sync-state.json、设备表。
- 第三方：Kestrel（内置）、mDNS/UDP 广播。

## 7. 已知限制与注意事项

- Android 客户端待开发，必须按版本 3 的「发件箱 + 版本游标」语义实现，不能沿用整表差异上传。
- 主机绑定 `0.0.0.0`，未做单网卡绑定与防火墙规则细化；公共网络下启动主机不额外警告。
- 端口被占用/无权限绑定时不自动换端口：只提示失败，需用户改端口并重启。
- UDP 探测只向 `255.255.255.255` 与回环广播；多网卡子网地址待补；mDNS/UDP 被拦截时需手填地址。
- 记录级 LWW 整条覆盖，同时编辑同一任务不同字段可能丢一侧；设备时间回拨仍可能让旧修改获胜。
- 客户端任务文件损坏但同步状态文件仍在时，当前不会主动识别缺失任务。
- 并发的删除与新增前置可能留下悬空前置：界面按缺失节点跳过，任务再编辑时由前置校验收敛。
- 可信局域网明文 HTTP，不防同网段监听者，不宣传为端到端加密。
- 「已连接设备」只覆盖当前 SSE 会话：离线设备不显示也不能在设置页撤销。

## 8. 业务规则

- [INV-004](../../invariants.md) —— DI 扩展不得注册工厂所指向的类型，只注册 HostedService（否则启动卡死）。
- [INV-005](../../invariants.md) —— 同步范围白名单：只传 `TodoTask`；布局、窗口位置、AI 配置、凭据、去重状态本地不同步。
- [INV-024](../../invariants.md) —— 同步写路径与前端一致走发件箱 + 主机写锁，禁止整表覆盖。

## 9. 设计理由

- [局域网同步 v2 桌面端落地](../../decisions/局域网同步v2桌面端落地.md) —— 同步收口到单一模块，客户端主动 SSE 替代反向 notify。
- [同步改为发件箱与操作日志](decisions/同步改为发件箱与操作日志.md) —— 快照差异无法判定「已确认」，改发件箱 + 操作日志 + 任务表检查点。
- [同步能力集中于单一模块](decisions/同步能力集中于单一模块.md) —— 协议与引擎不散落在 App/Core。
- [同步状态只报告真实会话](decisions/同步状态只报告真实会话.md) —— 假「已同步」会误导用户以为数据已落主机。
- [同步主机端口可配置与绑定失败通知](../../decisions/同步主机端口可配置与绑定失败通知.md) —— 端口冲突必须可改且要告知，不能静默不监听。

## 10. 已知坑点

- [同步回声应用远端结果被当成本地变更](pitfalls/同步回声应用远端结果被当成本地变更.md) —— 应用远端后回传一次空变更，形成同步反馈环。
- [同步快照被当成已确认状态导致变更丢失](pitfalls/同步快照被当成已确认状态导致变更丢失.md) —— 用任务表快照推断已同步会漏传。
- [同步整表写回与本地编辑并发覆盖](pitfalls/同步整表写回与本地编辑并发覆盖.md) —— 整表写回覆盖在途编辑。
- [同步会话退出丢失 dirty 补发](pitfalls/同步会话退出丢失dirty补发.md) —— 变更落在会话退出边界后只能等心跳。
- [任务变化广播重置同步芯片文案](pitfalls/任务变化广播重置同步芯片文案.md) —— 列表刷新把「上次同步」重置为「等待同步」。
- [DI 接口未映射启动即崩](pitfalls/DI接口未映射启动即崩.md) —— 新增服务未注册导致启动失败。
- [DI 自引用注册导致启动卡死](pitfalls/DI自引用注册导致启动卡死.md) —— 工厂注册自身类型造成无限递归。
- [同步回拉悬空前置导致列表刷新崩溃](../../pitfalls/同步回拉悬空前置导致列表刷新崩溃.md) —— 悬空前置让列表刷新抛异常。
