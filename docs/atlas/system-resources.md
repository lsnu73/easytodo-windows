# 系统资源清单

最后校验：2026-12-12
适用项目类型：C 端客户端（WPF 桌面 App）

> 登记 easyTodo 在用户设备上实际写入、占用或监听的资源。退出应用不等于删除用户数据；安装/卸载行为未找到脚本依据的部分标 `?`。

## 环境变量

| 变量 | 作用 | 设置方式（安装器 / 运行时 / 用户手动） | 默认值 | 何时清除 |
|---|---|---|---|---|
| 无 | 应用不通过环境变量读取业务配置或凭据 | — | — | — |

## 注册表（仅 Windows）

| 键路径 | 值名 | 作用 | 写入时机 | 卸载是否清除 |
|---|---|---|---|---|
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` | `easyTodo` | 开机自启动：用户登录后启动 easyTodo；值为当前程序完整路径（dotnet 运行时附加入口程序集） | 用户在设置「关于」卷开启时写入；应用启动时按 `AutoStartEnabled` 对账；关闭时删除 | 在设置中关闭或手动删除该值 |

## 文件与目录

| 路径 | 内容 | 何时创建 | 是否必须保留 | 卸载 / 退出时是否清除 |
|---|---|---|---|---|
| %APPDATA%\easyTodo\config\providers.json | AI 厂商/模型配置与 API Key 密文 | 首次加载 AI 配置或保存设置 | 迁移配置时应保留 | 退出不删；卸载 ? |
| %APPDATA%\easyTodo\config\settings.json | 同步（角色、设备 GUID、设备名、数据空间、主机地址、设备 Token、手动断开）、组件、通知、自动更新、快捷键、页面数字、隐私确认等设置 | 首次保存设置 | 是 | 退出不删；卸载 ? |
| %APPDATA%\easyTodo\config\holidays.json | 用户节假日覆盖数据 | 数据加载/保存时 | 是 | 退出不删；卸载 ? |
| %APPDATA%\easyTodo\config\holidays-cache.json | 官方节假日年度缓存 | 成功拉取或手动刷新 | 否，可重新拉取 | 退出不删；卸载 ? |
| %APPDATA%\easyTodo\data\tasks.json | 任务全量数据 | 首次保存任务 | 是，核心用户数据 | 退出不删；卸载 ? |
| %APPDATA%\easyTodo\data\canvas-layout.json | 画布卡片与视口布局 | 保存画布布局 | 建议保留 | 退出不删；卸载 ? |
| %APPDATA%\easyTodo\data\reminder-state.json | 提醒调度游标/状态 | 提醒服务运行 | 否 | 退出不删；卸载 ? |
| %APPDATA%\easyTodo\data\notifications.json | 近 7 天通知、已读状态与通知动作 | 首次产生通知 | 否 | 退出不删；过期记录由通知服务清理；卸载 ? |
| %APPDATA%\easyTodo\data\sync-server-state.json | 主机数据空间 StoreId 与 revision | 主机角色启动 | 是（丢弃后数据空间重建，客户端需重新全量对账） | 退出不删；卸载 ? |
| %APPDATA%\easyTodo\data\sync-devices.json | 已配对设备（名称、Token 哈希、配对/最近联系时间） | 主机首次配对设备 | 是（删除后所有客户端需重新配对） | 退出不删；撤销设备会原子重写；卸载 ? |
| %APPDATA%\easyTodo\data\sync-state.json | 客户端 StoreId、游标、最近成功时间与最近连接主机名 | 客户端首次同步 | 否，可丢弃后全量对账 | 退出不删；旧版快照字段不再使用；卸载 ? |
| %APPDATA%\easyTodo\data\sync-outbox.json | 本机尚未被主机确认的任务操作（发件箱） | 首次本地任务保存或升级迁移 | 是，未同步编辑；丢弃会重发或丢失待确认变更 | 退出不删；保存任务前先写，同步确认后原子重写；卸载 ? |
| %APPDATA%\easyTodo\data\sync-operation-log.json | 主机本轮运行已分配版本、尚未压实到任务表的操作日志 | 主机应用同步或本地发件箱后 | 通常可丢弃（任务表是检查点）；损坏会丢失本轮崩溃恢复能力 | 启动重放后清空；原子 `.tmp` 替换；卸载 ? |
| %APPDATA%\easyTodo\data\sync-tokens.json（旧版） | 旧版明文配对令牌；升级时迁移为 sync-devices.json 的哈希记录 | 旧版本配对时 | 迁移后不再写入 | 保留但不读取；卸载 ? |
| %APPDATA%\easyTodo\logs\easyTodo-*.log | Serilog 运行日志，按日期和文件大小滚动 | 应用启动后首次写日志 | 否 | 退出不删；保留 30 天；卸载 ? |
| %APPDATA%\easyTodo\logs\session.open | 会话标记：记录本次启动时间，用于下次启动检测异常退出 | 单实例检查通过后写入 | 否 | 正常退出、关机/注销或更新重启时删除；崩溃/强制结束/断电后保留 |
| %LOCALAPPDATA%\easyTodo\current | Velopack 安装版程序文件 | 首次安装或更新 | 是，安装目录 | 由 Velopack 卸载器处理；实机清理策略 ? |
| %LOCALAPPDATA%\easyTodo\Update.exe | Velopack 更新器 | 首次安装 | 是，更新依赖 | 由 Velopack 卸载器处理；实机清理策略 ? |
| %LOCALAPPDATA%\easyTodo\*.nupkg / *.partial | Velopack 完整包、增量包与未完成下载 | 检查或下载更新 | 否，更新缓存 | 退出不删；Velopack 启动时清理旧包；卸载 ? |

## 持久化数据

| 数据 | 存放位置 | 格式 | 备份 / 迁移方式 | 版本兼容策略 |
|---|---|---|---|---|
| 任务 | data\tasks.json | JSON，含墓碑与同步版本 | 用户自行备份；局域网同步复制任务记录 | 存储加载收敛，坏记录降级 |
| AI 配置 | config\providers.json | schema v2 JSON，原子 `.tmp` 替换 | 手改明文 Key 后加载自动加密迁移；换机需同时迁移凭据账户 | `ProviderCatalog` 兼容旧 `providers` / `activeProviderId` 等别名并补默认值 |
| 应用设置 | config\settings.json | JSON | 用户自行备份 | 缺字段使用默认值；不同步 AI Key；旧组件可见性字段迁移到 `WidgetShowInOtherApps`；自动更新只保存开关与最后检查时间 |
| 画布布局 | data\canvas-layout.json | JSON | 用户自行备份 | 无效项收敛，不阻止任务数据 |
| 提醒状态 | data\reminder-state.json | JSON | 无需迁移 | 过期记录由提醒服务清理 |
| 通知 | data\notifications.json | JSON | 无需迁移；不参与局域网同步 | 仅保留近 7 天，坏记录收敛加载 |
| 同步设备与游标 | data\sync-server-state.json、data\sync-devices.json、data\sync-state.json、data\sync-outbox.json、data\sync-operation-log.json | JSON，原子 `.tmp` 替换 | 主机状态、设备表与发件箱建议保留；客户端状态可丢弃后全量对账 | 设备表只存 Token 哈希；旧版明文令牌文件迁移为哈希；旧客户端状态快照字段忽略；发件箱先于任务表写入 |

## 缓存与日志

| 类型 | 位置 | 清理策略 | 最大占用 |
|---|---|---|---|
| 节假日年度缓存 | config\holidays-cache.json | 该年最后放假日期到期后重新拉取覆盖 | 按年份数据量，未设硬上限 |
| 运行日志 | logs\easyTodo-*.log | Serilog 按天滚动，保留 30 天；单文件达到 10 MB 时继续滚动 | 单文件 10 MB；总占用随日志量变化，受 30 天保留期限制 |
| Velopack 更新包 | %LOCALAPPDATA%\easyTodo\*.nupkg / *.partial | 应用启动时清理旧包，仅保留当前版本与最新本地版本 | 随发布包大小变化，未设应用层硬上限 |

## 系统服务 / 计划任务 / 开机自启

| 名称 | 类型（服务 / 计划任务 / 注册表 Run / LaunchAgent） | 作用 | 注册位置 | 卸载是否移除 |
|---|---|---|---|---|
| easyTodo 开机自启动 | 注册表 Run | 用户登录 Windows 后启动应用；默认关闭，由设置开关控制 | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `easyTodo` 值 | 在设置中关闭或手动删除；卸载 ? |

## 网络监听与端口

| 端口 | 用途 | 绑定地址 | 是否可配置 |
|---|---|---|---|
| 58080（默认） | 局域网同步主机 HTTP API（health/pair/sync/events/heartbeat/disconnect） | 0.0.0.0（仅主机角色监听） | 是，settings.json `SyncHostPort`（设置「同步连接 → 本机 IP」修改，重启应用生效） |
| 58082（默认） | 局域网同步 UDP 发现应答（主机）/ 探测广播（客户端） | 0.0.0.0（主机角色） | 是，`SyncOptions.DiscoveryPort` |

同步服务由角色配置决定监听：主机启动 Kestrel 与 UDP 应答并注册 mDNS；客户端不监听入站端口，只主动发起 HTTP/SSE。AI 配置只主动访问用户配置的厂商 HTTPS/HTTP 端点，不开放本地端口。

## 凭据与密钥

| 凭据 | 存储位置（系统钥匙串 / 凭据管理器 / 加密文件） | 加密方式 | 清除方式 |
|---|---|---|---|
| 默认 AI 主密钥 | Windows Credential Manager，Generic，目标 `easytodo/crypto-key` | 32 字节随机密钥；用于 AES-256-GCM，`CRED_PERSIST_LOCAL_MACHINE` | 在 Windows 凭据管理器中删除对应项；轮换会立即使旧密文不可用 |
| 命名 AI 主密钥 | Windows Credential Manager，目标 `easytodo/ai-key/<账户名>` | 同上；账户名由 providers.json 的 `keyringAccount` 指定 | 同上；删除前应确认没有厂商仍引用 |
| 厂商 API Key | config\providers.json 的 `apiKeyCipher` | AES-256-GCM：base64(nonce 12B + ciphertext + tag 16B) | 删除对应厂商配置或重录/轮换；不直接写入 Credential Manager |

所有主密钥凭据带 easyTodo 归属备注；读取到同账户但备注不匹配时拒绝覆盖，避免破坏其他应用的同名凭据。

## 卸载与残留清单

- 卸载时应当删除：Velopack 安装目录与更新器由安装器处理；`HKCU\...\Run` 的 `easyTodo` 开机启动值需在卸载时移除；`%APPDATA%\easyTodo`、凭据账户和日志是否删除仍为 `?`，需实机卸载验证。
- 按设计保留：退出应用不删除任务、配置、画布布局、通知或凭据；「删除 `%APPDATA%\easyTodo` 即重置」仅适用于文件数据。
- 已知残留（登记进 [tech-debt.md](tech-debt.md)）：仅删除应用数据目录不会删除 Credential Manager 主密钥；需要单独清理 `easytodo/crypto-key` 与被引用的 `easytodo/ai-key/*` 账户。
- 换机迁移：providers.json 的密文依赖原主密钥；仅复制 JSON 无法解密，应重新录入 API Key，或在受控环境迁移对应凭据。

## 已知限制

- 端口、文件路径与凭据名已按代码核实；运行日志按天滚动并保留 30 天。Velopack 安装目录已登记，但 `%APPDATA%` 与凭据的卸载清理策略仍需实机验证，保持 `?`。
- 主密钥和 API Key 的角色不可颠倒：恢复 providers.json 时必须同时考虑凭据可用性，不能把明文 Key 当作凭据库内容。
