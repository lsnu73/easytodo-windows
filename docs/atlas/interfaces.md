# 对外接口契约与第三方对接

最后校验：2026-12-01

> 只登记契约级信息。实现细节与调用链在 `features/`，系统资源与清理方式在 `system-resources.md`；本文件不记录任何密钥值。

## 对外 API

### OpenAI 兼容模型接口

- 路由 / 方法 / 鉴权：
  - `GET {baseUrl}/models`：Bearer、`X-Api-Key`（头名可由 `auth.headerName` 指定）或无鉴权。
  - `POST {baseUrl}/chat/completions`：同样使用厂商认证；无鉴权时省略认证头。
- 关键请求字段：
  - 模型列表无请求体；客户端保留 Base URL 的路径并追加 `/models`，清除 query 与 fragment。
  - 生成请求传输层固定写入 `model`、`messages`、`stream=false`、`response_format`；厂商静态参数、模型静态参数和思考档位只能在用户参数层合并。`response_format` 初始为 `json_schema`，端点明确拒绝时降级为 `json_object` 或移除该字段。
  - 参数路径支持点号分隔的对象字段；模型同名静态参数整条替换厂商值。
- 关键响应字段：
  - 模型列表读取 `data` 数组，各项读取字符串 `id`；去重并按 ID 排序。
  - 生成响应读取 `choices[0].message.content`，由 `AiTaskGenerator` 校验标题、截止时间与一层步骤后写入任务服务。
- 错误码约定：
  - 模型列表非 2xx 返回可见错误；404 特判为「端点不提供模型列表，请手动填写模型 ID」；缺 `data` 数组或非法 JSON 也返回错误。
  - 生成请求非 2xx、网络失败、响应结构异常或内容校验失败均降级到本地中文时间解析，不静默丢弃建任务输入。
  - HTTP 400 且响应文本明确包含 `response_format` 或 `json_schema` 时，依次尝试 `json_object` 和移除 `response_format`；其他错误不重试。
- 限流：由各厂商决定；客户端未实现退避或跨厂商故障转移，仅对 `response_format` 不兼容执行格式降级。
- 超时：模型列表 15 秒；生成请求 30 秒。
- 认证与密钥管理：providers.json 只保存 AES-256-GCM 密文 `apiKeyCipher` 和 `keyringAccount`；32 字节主密钥保存在 Windows Credential Manager。手写明文 `apiKey` 在加载时自动迁移，Credential Manager 不保存厂商 API Key 明文。
- 已知兼容差异：部分本地服务没有 `/models`、使用自定义认证头或不接受统一思考参数；这些能力均可手工配置，模板不保证实际可用。2026-11-26 实测 DeepSeek 当前端点拒绝 `response_format=json_schema`，接受 `json_object`；客户端已按上述规则自动降级。
- 对接的功能：[features/AI模型配置.md](features/AI模型配置.md)、[features/AI任务生成.md](features/AI任务生成.md)
- 变更记录：2026-11-28 删除模型 Fallback 参数层，用户参数只保留厂商参数、模型参数和思考档位；2026-11-26 增加连接测试、模型列表端点、三类鉴权、参数分层、`response_format` 格式降级与超时/降级契约。

### 官方节假日接口

- 路由 / 方法 / 鉴权：按年份请求 apisbo 节假日数据，具体地址由 `HolidayApiClient` 常量定义；无鉴权。
- 关键请求字段：年份。
- 关键响应字段：法定放假日与调休上班日；解析后覆盖对应年份内置节假日数据。
- 错误码约定：非成功响应或数据不可用时降级到内置数据/周末判断，不阻断日历。
- 限流：客户端按年份缓存；手动刷新限制为一天一次，不依赖服务端配额约定。
- 超时：10 秒；无自动重试。
- 认证与密钥管理：空 —— 公共接口，无凭据。
- 已知怪癖：缓存有效期为该年最后一个放假日期；到期后重新拉取。
- 降级方案：`HolidayCalendar` 使用内置 `BuiltinJson`，无数据时按周末判断。
- 对接的功能：[features/日历视图.md](features/日历视图.md)、[features/任务服务与视图.md](features/任务服务与视图.md)
- 变更记录：2026-11-20 建立缓存与手动刷新契约。

### GitHub Releases 更新源

- 路由 / 方法 / 鉴权：Velopack `GithubSource` 读取公开 GitHub 仓库的 Release 资产；当前不携带访问令牌，受 GitHub 未认证请求限流约束。
- 关键请求字段：仓库地址由构建元数据 `RepositoryUrl` 提供；客户端读取 releases.win.json 及其中引用的完整包、增量包和安装包。
- 关键响应字段：版本号、资产文件名、SHA256 校验值、大小与下载地址；具体结构由 Velopack 更新清单定义。
- 错误码约定：仓库地址缺失或非 GitHub HTTPS 地址时直接返回配置错误；网络、校验或更新锁失败在关于页显示失败状态并写入 Serilog。
- 限流：公开仓库未认证请求受 GitHub 每小时限额约束；当前未实现令牌或镜像源。
- 超时：使用 Velopack 默认网络超时；应用层不额外重试。
- 认证与密钥管理：空 —— 当前只读取公开仓库，不保存 GitHub 凭据。
- 已知怪癖：首个 Release 没有旧包可生成增量；后续 Release 若旧资产不可用，Velopack 回退到完整包。
- 降级方案：检查失败不影响任务功能；用户可稍后重试或手动下载安装包。
- 对接的功能：[features/自动更新.md](features/自动更新.md)
- 变更记录：2026-11-30 接入 Velopack `GithubSource`，更新源固定为构建时注入的 GitHub 仓库。

## 消息队列

空 —— 当前项目不依赖消息队列。局域网同步使用 HTTP 协议，其契约见 [features/局域网同步.md](features/局域网同步.md)。

## 第三方服务对接

### 用户选择的 OpenAI 兼容厂商

- 用途：模型列表查询与自然语言建任务。
- 文档地址：由用户配置的厂商 Base URL 决定；模板覆盖智谱 GLM、DeepSeek、Qwen、Kimi、豆包、SiliconFlow、MiniMax、StepFun、混元、千帆及自定义/本地服务。
- 认证与密钥管理：见上方 OpenAI 兼容模型接口；主密钥账户和密文随 providers.json 迁移。
- 超时 / 重试 / 限流约定：列表 15 秒、生成 30 秒；不自动重试；厂商限流原样转为可见错误或生成降级。
- 已知怪癖：端点路径、认证头、模型 ID、思考参数、`response_format` 与 `/models` 支持情况不统一，不能用模板替代真实厂商文档。
- 降级方案：列表失败可手工添加模型；生成失败走本地解析创建任务。
- 对接的功能：[features/AI模型配置.md](features/AI模型配置.md)、[features/AI任务生成.md](features/AI任务生成.md)
