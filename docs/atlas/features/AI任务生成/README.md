# AI 任务生成

- 最后校验：2026-12-13
- 状态：已上线（设置配置、中央输入区入口、真实请求与本地降级均已接线）

## 1. 业务需求

用户在中央添加待办输入区用自然语言描述任务，点「AI 拆解」后由当前生效厂商生成一条或多条任务及一层步骤。标题与任务细节分开发送：模型提炼简短标题；细节只列输入中实际存在的地点、时间、事件，按【地点】【时间】【事件】分行，缺失项省略，末尾「原文依据：」原样引用输入。

- 截止时间：有日期无时刻时取当日 09:00，`dueAt` 必须带 `+08:00`。
- 重复：输入含重复词（每天/每周/每月/每年/只工作日/只节假日）时同时设置重复规则。
- 提醒：用户明确提醒方式则照用；未说明且有截止时间默认准时；无截止时间不设提醒。
- 拆分口径：先后发生的独立事情输出多条任务，后一条用 `prerequisiteIndexes` 指向前一条，禁止汇总父任务；`steps` 只用于同一任务的细分动作。
- 降级：未配置、Key 不可用、模型缺失、网络/协议失败或内容不合格时不阻断操作，改用本地中文时间规则创建任务，并保留细节、提醒与重复。

AI 厂商、模型和思考强度只在设置资料卷配置；请求体合并是设置意图与真实请求之间的唯一转换层。

## 2. 入口与调用链

- 入口：中央输入区「AI 拆解」→ `src/easyTodo.App/MainWindow.xaml.cs:AddViaAiAsync`；空输入拦截，首次使用确认隐私（`AppSettings.AiPrivacyConfirmed`）。
- 配置读取：`src/easyTodo.App/Ai/AiTaskGenerator.cs:GenerateAsync` → `AiConfigFileService.ActiveProvider` / `TryGetApiKey` → `DefaultModel`。
- 提示词：`src/easyTodo.App/Ai/PromptBuilder.cs:Build`；系统提示词要求标题提炼、细节标签、09:00 默认与 `prerequisiteIndexes`，注入时钟固定东八区。
- 请求体：`src/easyTodo.App/Ai/AiTaskGenerator.cs:BuildTransportBody` → `RequestBodyComposer.ComposeRequest`（`messages`/`model`/`stream`/`response_format` 等传输独占键不可被用户参数覆盖）。
- 请求：`POST {baseUrl}/chat/completions`，30 秒超时；HTTP 400 且错误明确指向 `response_format` 时按 `json_schema → json_object → 移除` 三档降级，仅改格式参数。
- 解析：`src/easyTodo.App/Ai/AiTaskGenerator.cs:CreateFromAiJsonAsync` 去 json 围栏取 `tasks`；`dueAt` 经 `AiDueAtPolicy.Normalize`，`recurrence` 经 `AiRecurrencePolicy.Resolve`，`reminder` 经 `AiReminderPolicy.Resolve`；每条优先模型 `details`，首条缺省回退输入细节；`steps` 固定 `TaskKind.Step`。
- 前置写入：全部任务创建后读 `prerequisiteIndexes`，只接受小于当前下标且标题有效者，去重后经 `TodoService.SetPrerequisitesAsync` 写入。
- 降级：任一步失败 → `src/easyTodo.App/Ai/AiTaskGenerator.cs:LocalFallbackAsync` → `Notify` 原因 → `NaturalTimeParser.Parse` → `TodoService.AddAsync`，写回提醒与重复。
- 返回 `FallbackLevel.Ai / Local / Bare`：成功显示提示，降级原因经 `Notify` 显示并写入通知中心。

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/MainWindow.xaml.cs` | 中央输入区入口 | `AddViaAiAsync` | 隐私确认、处理中状态、结果与降级原因显示 |
| `src/easyTodo.App/Ai/AiTaskGenerator.cs` | 生成编排与降级 | `GenerateAsync`、`CreateFromAiJsonAsync`、`LocalFallbackAsync` | 请求、格式降级、JSON 校验、归一与前置写入 |
| `src/easyTodo.App/Ai/PromptBuilder.cs` | 提示词与时间上下文 | `Build` | 东八区、细节格式、09:00、`recurrence`、禁止汇总父任务 |
| `src/easyTodo.App/Ai/AiDueAtPolicy.cs` | 截止时间归一 | `Normalize` | 无时刻统一 09:00；模型缺日期回退本地日期 |
| `src/easyTodo.App/Ai/AiRecurrencePolicy.cs` | 重复规则归一 | `Resolve` | 模型值优先，缺失回退本地重复词 |
| `src/easyTodo.App/Ai/AiReminderPolicy.cs` | 提醒归一 | `Resolve` | 本地明确提醒优先；无截止时间不提醒 |
| `src/easyTodo.App/Ai/AiConfigFileService.cs` | 配置读取 | `ActiveProvider` | 当前厂商/默认模型、Key 解密 |
| `src/easyTodo.App/Ai/RequestBodyComposer.cs` | 参数合并 | `ComposeRequest` | 传输保护键、厂商/模型/档位合并 |
| `src/easyTodo.App/App.xaml.cs` | DI 接线 | `App` | 配置服务、模型列表客户端与生成器注册 |
| `tests/easyTodo.Ai.Tests/AiTaskGeneratorTests.cs` | 回归 | `AiTaskGeneratorTests` | 认证、合并、格式降级、归一、前置链与降级 |
| `tests/easyTodo.Ai.Tests/PromptBuilderTests.cs` | 提示词回归 | PromptBuilderTests | 东八区、细节格式、`prerequisiteIndexes` |
| `tests/easyTodo.Ai.Tests/AiDueAtPolicyTests.cs` 等三个策略测试 | 纯函数回归 | AiDueAtPolicyTests | 09:00、重复回退、提醒默认准时 |

## 4. 数据流 / 关键流程

1. 生成器只读 `AiConfigFileService` 的当前内存配置，设置保存后立即生效。
2. `BuildTransportBody` 固定模型、messages、非流式与 JSON Schema；`ComposeRequest` 再合入用户参数层。
3. 思考档位按「模型独立阶梯优先，否则继承厂商阶梯与当前档位」解析；`null` 表示不发送该参数。
4. 用户只给日期时 `dueAt` 取该日 09:00；含重复词时填 `recurrence`；用户消息分标题与细节两段。
5. 结果逐条经 `TodoService.AddAsync` 入库；先归一截止时间，再写重复与提醒。
6. 全部任务入库后把 `prerequisiteIndexes` 映射为真实任务 Id 并写前置关系；越界、自引用、重复、无效标题过滤。
7. 本地降级同样走 `TodoService`，时间校验、同步版本与变更广播不被绕过。

## 5. 对外接口

- HTTP：OpenAI 兼容 `POST {baseUrl}/chat/completions`，契约见 [interfaces.md](../../interfaces.md#openai-兼容模型接口)。
- 事件：`AiTaskGenerator.Notify` 在本地降级时发布原因；主窗显示底部提示并写入 [通知中心](../通知中心/README.md)，通知提供「打开模型设置」动作。
- 定时任务：无。

## 6. 配置与依赖

- providers.json：当前厂商、默认模型、认证、静态参数、阶梯与档位；路径见 [system-resources.md](../../system-resources.md)。
- API Key：仅存 AES-256-GCM 密文，主密钥来自 Windows Credential Manager。
- 网络：`HttpClient` 直连，30 秒超时；只在端点明确拒绝 `response_format` 时做最多两次格式降级，不跨厂商故障转移。
- 时钟：注入 `TimeProvider`；提示词转东八区，本地降级仍用系统本地时间。

## 7. 已知限制与注意事项

- 不引用 `Microsoft.Extensions.AI`，保留 `HttpClient` 直连（2026-11-27 用户定案）。
- 只支持一层步骤，不推断步骤时间；汇总父任务只靠提示词禁止，生成器不做语义识别。
- 重复规则只在模型填 `recurrence` 或输入含重复词时设置；拆分出的多条任务共用同一回退来源。
- 提醒只读本地解析与归一后的截止时间，模型 JSON 不参与提醒判定。
- 格式降级只识别 HTTP 400 且错误文本指向 `response_format` / `json_schema` 的响应。
- 凭据库读写需真实 Windows 环境；单测注入主密钥工厂。
- 配置与模型列表的交互细节见 [AI模型配置](../AI模型配置/README.md)，本页不重复。

## 8. 业务规则

- [INV-001](../../invariants.md#inv-001) —— 生成与降级入库都必须经 `TodoService`。
- [INV-013](../../invariants.md#inv-013) —— 前置关系经 `SetPrerequisitesAsync` 校验写入，禁止自引用与环。
- [INV-015](../../invariants.md#inv-015) —— 请求参数按厂商 → 模型 → 档位合并，传输独占键不可覆盖。

## 9. 设计理由

- [AI保持HttpClient直连](../../decisions/AI保持HttpClient直连.md) —— 不引入 Microsoft.Extensions.AI，沿用现有请求与降级链。
- [AI时间统一东八区](decisions/AI时间统一东八区.md) —— 提示词与 `dueAt` 固定 `+08:00`，避免跨时区偏移。
- [AI生成任务的截止时间与重复规则归一](decisions/AI生成任务的截止时间与重复规则归一.md) —— 归一逻辑收敛为纯函数，模型缺失时回退本地解析。
- [AI生成任务使用前置下标链禁止汇总父任务](decisions/AI生成任务使用前置下标链禁止汇总父任务.md) —— 先后独立任务拆多条，用 `prerequisiteIndexes` 表达顺序。
- [AI生成任务未说明提醒时默认准时](decisions/AI生成任务未说明提醒时默认准时.md) —— 有截止时间即准时提醒，显式提醒优先。
- [多厂商参数分层与思考档位继承](../AI模型配置/decisions/多厂商参数分层与思考档位继承.md) —— 参数合并与档位归属规则。
- [API-Key密文与凭据主密钥分离](../AI模型配置/decisions/API-Key密文与凭据主密钥分离.md) —— Key 只落密文，主密钥走凭据库。

## 10. 已知坑点

- [模型端点拒绝JSON-Schema导致AI拆解降级](pitfalls/模型端点拒绝JSON-Schema导致AI拆解降级.md) —— DeepSeek 等端点拒绝 `response_format`，需三档格式降级。
- [AI生成任务丢失重复规则](pitfalls/AI生成任务丢失重复规则.md) —— 模型未返回 `recurrence` 时必须回退本地重复词。
