# AI 任务生成

最后校验：2026-12-13
状态：✅ 已落地（设置配置、中央添加待办入口、标题与细节请求、真实请求均已接线；保持 HttpClient 直连；2026-12-04 起细节格式精简、缺时刻默认 09:00、按重复词设置重复规则；2026-12-06 起先后独立任务用 prerequisiteIndexes 表达前置关系，禁止汇总父任务；2026-12-13 起用户未说明提醒方式时，有截止时间默认准时）

- 关联功能：[AI模型配置.md](AI模型配置.md)（厂商、模型、Key 与思考强度的现行入口）、[设置资料卷.md](设置资料卷.md)
- 关联 lore：[API Key 密文与凭据主密钥分离](../../lore/decisions/2026-11-26-API-Key密文与凭据主密钥分离.md)、[多厂商参数分层与思考档位继承](../../lore/decisions/2026-11-26-多厂商参数分层与思考档位继承.md)、[AI时间统一东八区](../../lore/decisions/2026-11-26-AI时间统一东八区.md)、[AI生成任务的截止时间与重复规则归一](../../lore/decisions/2026-12-04-AI生成任务的截止时间与重复规则归一.md)、[AI生成任务使用前置下标链禁止汇总父任务](../../lore/decisions/2026-12-06-AI生成任务使用前置下标链禁止汇总父任务.md)、[AI生成任务未说明提醒时默认准时](../../lore/decisions/2026-12-13-AI生成任务未说明提醒时默认准时.md)
- 关联坑点：[模型端点拒绝JSON-Schema导致AI拆解降级](../../lore/pitfalls/2026-11-26-模型端点拒绝JSON-Schema导致AI拆解降级.md)、[AI生成任务丢失重复规则](../../lore/pitfalls/2026-12-04-AI生成任务丢失重复规则.md)

## 业务需求

用户在中央添加待办输入区中用自然语言描述任务，点击「AI 拆解」后由当前生效厂商生成一条或多条任务及一层步骤。标题与任务细节分别发送给模型；模型需要提炼简短标题，细节只列输入中实际存在的地点、时间、事件等信息，用【地点】【时间】【事件】等标签分行，没有的信息直接省略，末尾“原文依据：”原样引用用户输入。有日期但没有具体时刻时截止时间取当日 09:00；输入含重复词（每天/每周/每月/每年/只工作日/只节假日）时同时设置重复规则。提醒方式以用户输入为准：明确说了准时或提前/延后 N 分钟·小时·天就用该规则；没说且生成结果有截止时间时默认准时；没有截止时间则不设提醒。先后发生的多件独立事情必须输出为多条独立任务，后一条通过 `prerequisiteIndexes` 指向前一条，禁止用汇总父任务包住多件待办；`steps` 只用于同一任务的细分动作。未配置、密钥不可用、模型缺失、网络/协议失败或 AI 内容不合格时，不阻断操作，自动用本地中文时间规则创建任务，并保留任务细节、提醒与重复信息。成功结果与本地降级结果都经统一 `TodoService` 写路径入库。

AI 厂商、模型和思考强度只在设置资料卷配置；待办页不承担模型管理。请求体合并是设置意图与真实请求之间的唯一转换层，用户自定义参数不能覆盖传输独占字段。系统提示词和注入给模型的当前时间统一使用东八区（UTC+8），模型返回的 `dueAt` 必须带 `+08:00` 时区。

## 入口与调用链

```
中央添加待办输入区「AI 拆解」（MainWindow.xaml.cs:1948 / AddViaAiAsync）
  → NewTaskDraft 提供 Title / Details / DueAt / Reminder / Recurrence
  → 空输入拦截；首次使用确认隐私（AppSettings.AiPrivacyConfirmed）
  → AiTaskGenerator.GenerateAsync(title, details)（Ai/AiTaskGenerator.cs:38）
      ├─ AiConfigFileService.ActiveProvider → TryGetApiKey
      ├─ DefaultModel；PromptBuilder.Build(title, details, now)
      │    ├─ 系统提示词要求：同一任务的细分动作才用 steps；先后独立事情拆成多条任务，后一条用 prerequisiteIndexes 指向前一条；禁止生成“任务总结”“总任务”“汇总”“安排”等汇总父任务
      │    └─ 用户消息分别包含「任务标题」与可选「任务细节」，时间仍固定 UTC+8
      ├─ BuildTransportBody（:128）→ RequestBodyComposer.ComposeRequest
      ├─ POST {baseUrl}/chat/completions（30 秒超时）
      │    └─ 400 且错误明确指向 response_format 时：json_schema → json_object → 移除 response_format
      ├─ choices[0].message.content
      ├─ CreateFromAiJsonAsync(content, details, userInput)（:149）：去 ```json 围栏 → tasks 数组
      │     第一遍收集标题有效的任务；第二遍按数组顺序创建任务并记录真实 Id；
      │     title / details / dueAt / recurrence 读取 → steps 仅一层
      │     dueAt 经 AiDueAtPolicy.Normalize：用户无明确时刻时统一当日 09:00
      │     recurrence 经 AiRecurrencePolicy.Resolve：模型值优先，缺失回退本地重复词
      │     reminder 经 AiReminderPolicy.Resolve（:199）：本地明确提醒优先，
      │       否则有 dueAt 默认 OnTime，无 dueAt 保持 null
      │     → 每条任务优先保存模型返回的 details；首条缺省时回退输入细节，步骤 TaskKind.Step
      │     全部任务创建后读取 prerequisiteIndexes：只接受小于当前下标且标题有效的任务，
      │       去重后通过 TodoService.SetPrerequisitesAsync 写入前置关系；越界/自引用/无效标题过滤
      └─ 任一步失败 → LocalFallbackAsync(title, details, message)（:263）
            → Notify 消息（主窗已订阅并显示）→ NaturalTimeParser.Parse
            → TodoService.AddAsync(note: details)；写回提醒与 Recurrence
  → 返回 FallbackLevel.Ai / Local / Bare；AI 成功显示成功提示，降级原因由 Notify 显示
```

关键分支：无厂商、无 Key、无模型都直接本地降级；未配置思考强度不会阻断请求，只是不发送思考参数。AI 返回 `tasks` 但无合法 title 时也降级。模型返回的截止时间缺失或非法时先归一：用户只给日期、未给时刻时取当日 09:00；本地解析有日期而模型没给时用本地日期 09:00；两者都没有日期才创建无截止任务。重复规则由模型 `recurrence` 字段与本地重复词共同决定：模型值有效时优先，缺失或无法识别时回退本地解析（`AiRecurrencePolicy`）。提醒由 `AiReminderPolicy` 归一：用户输入明确写了提醒方式时用本地解析结果；没说且 `dueAt` 非空时默认 `OnTime`；没有 `dueAt` 时不设提醒。步骤不携带截止时间，并固定为 `TaskKind.Step`。每条生成任务优先保存模型返回的 `details`；首条没有返回细节时才回退到输入细节，后续任务不重复携带输入细节。先后独立任务的前置关系只在全部任务创建后写入：`prerequisiteIndexes` 必须小于当前任务下标且指向标题有效的任务，越界、自引用、重复和无效标题会被过滤；写入复用 `TodoService.SetPrerequisitesAsync` 的校验与持久化。本地降级写入唯一任务。生成请求只在 HTTP 400 且响应文本明确包含 `response_format` 或 `json_schema` 时执行格式降级，其他错误直接进入本地降级。

## 涉及文件

| 文件 | 说明 |
|---|---|
| `src/easyTodo.App/MainWindow.xaml.cs` | 中央输入区「AI 拆解」入口、隐私确认、处理中状态、生成结果与降级原因显示 |
| `src/easyTodo.App/Ai/AiTaskGenerator.cs` | 标题与细节请求、真实请求、response_format 兼容降级、AI JSON 校验/转换、截止时间/重复规则/提醒归一、先后任务前置下标解析与写入、本地降级与细节/提醒/重复写回 |
| `src/easyTodo.App/Ai/PromptBuilder.cs` | 系统提示词、东八区时间上下文、标题与细节用户消息、结构化输出 Schema；要求提炼标题，按【地点】【时间】【事件】标注实际存在的信息、原样引用原文，缺时刻默认 09:00，并按重复词填写 recurrence；明确禁止汇总父任务，先后独立任务用 prerequisiteIndexes 表达前置关系 |
| `src/easyTodo.App/Ai/AiDueAtPolicy.cs` | AI 截止时间归一纯函数：无明确时刻统一当日 09:00，模型缺日期时回退本地日期 |
| `src/easyTodo.App/Ai/AiRecurrencePolicy.cs` | AI 重复规则归一纯函数：模型值优先，缺失或无法识别时回退本地重复词 |
| `src/easyTodo.App/Ai/AiReminderPolicy.cs` | AI 提醒归一纯函数：本地明确提醒优先；否则有截止时间默认准时，无截止时间不提醒 |
| `src/easyTodo.App/Ai/AiConfigFileService.cs` | 当前厂商/默认模型解析、Key 解密、配置持久化 |
| `src/easyTodo.App/Ai/RequestBodyComposer.cs` | 传输层保护、厂商/模型/档位合并 |
| `src/easyTodo.App/Ai/ProviderModels.cs` | schema v2 配置模型与兼容别名 |
| `src/easyTodo.App/Ai/ApiKeyCipher.cs`、`src/easyTodo.App/Ai/CredentialStore.cs` | API Key 密文与 Windows 凭据主密钥 |
| `src/easyTodo.App/App.xaml.cs` | AI 配置服务、模型列表客户端与生成器 DI 注册 |
| `tests/easyTodo.Ai.Tests/AiTaskGeneratorTests.cs` | 生效配置、认证、参数合并、格式降级、AI 写入、缺时刻 09:00 与缺失重复回退、先后任务前置链、各级降级 |
| `tests/easyTodo.Ai.Tests/PromptBuilderTests.cs` | 系统提示词与注入时间固定为东八区；细节格式、默认 09:00、recurrence 要求；prerequisiteIndexes 与禁止汇总父任务规则 |
| `tests/easyTodo.Ai.Tests/AiDueAtPolicyTests.cs` | 无明确时刻默认 09:00、模型缺日期回退本地、无日期保持 null、显式时刻不覆盖 |
| `tests/easyTodo.Ai.Tests/AiRecurrencePolicyTests.cs` | 模型重复值映射、缺失/非法值回退本地、显式 none 不覆盖 |
| `tests/easyTodo.Ai.Tests/AiReminderPolicyTests.cs` | 无明确提醒且有截止时间默认准时；无截止时间不提醒；显式准时/固定/自定义偏移优先，即使没有截止时间也保留 |
| `tests/easyTodo.Ai.Tests/RequestBodyComposerTests.cs` | 合并顺序、保护键、路径与档位继承 |
| `tests/easyTodo.Ai.Tests/AiConfigFileServiceTests.cs` | 明文迁移、密文保存、解密失败与凭据标志 |

## 数据流 / 关键流程

1. 生成器只读 `AiConfigFileService` 的当前内存配置；设置页保存成功后立即可用，不另存第二份模型选择。
2. `BuildTransportBody` 固定模型 ID、messages、非流式与 JSON Schema；`ComposeRequest` 再合入用户参数层，`messages` / `model` / `stream` / `tools` / `tool_choice` / `input` / `response_format` / `n` 不可覆盖。
3. 思考档位按「模型独立阶梯优先，否则继承厂商阶梯与厂商当前档位」解析；`null` 档位值表示不发送该参数，便于表达关闭。没有思考阶梯时省略思考参数，不阻断生成。
4. `PromptBuilder.Build` 把注入时钟转换为固定 `+08:00`，系统提示词要求所有时间按东八区解释，`dueAt` 必须带 `+08:00`；用户只给日期、没有具体时刻时 `dueAt` 取该日 09:00；输入含重复词时 `recurrence` 填对应值。用户消息分“任务标题”和“任务细节”两段。系统提示词同时要求：同一任务的细分动作才用 `steps`，先后独立事情拆成多条任务并用 `prerequisiteIndexes` 指向前一条，禁止生成汇总父任务。
5. 生成请求先使用 `response_format=json_schema`；如果端点返回 HTTP 400 且错误明确指向该字段，则依次降级为 `json_object` 和不带 `response_format`。降级只修改格式参数，不改变模型、消息或用户参数层。
6. AI 结果逐条经 `TodoService.AddAsync` 入库；每条任务优先保存模型返回的 `details`，首条缺省时回退输入细节，步骤不重复携带细节。入库前 `AiDueAtPolicy` 把“只有日期、没有时刻”的截止时间统一为当日 09:00，`AiRecurrencePolicy` 按模型字段或本地重复词写入 `Recurrence`，`AiReminderPolicy` 在用户未说明提醒且有截止时间时写入准时提醒。全部任务创建后，生成器把 `prerequisiteIndexes` 中“小于当前下标、标题有效”的项映射为真实任务 Id，并调用 `TodoService.SetPrerequisitesAsync` 写入前置关系；越界、自引用和无效下标丢弃。已有同批任务不会因后续坏条目整体丢弃，但没有任何合法标题时改走本地降级。
7. 本地降级同样走 `TodoService`，保存标题、细节、时间、提醒与重复规则；时间校验、同步版本与变更广播不被绕过。

## 对外接口

- HTTP：OpenAI 兼容 `POST {baseUrl}/chat/completions`，完整契约见 [interfaces.md](../interfaces.md#openai-兼容模型接口)。
- 事件：`AiTaskGenerator.Notify` 在本地降级时发布原因文本；`MainWindow` 同时显示底部提示并写入[通知中心](通知中心.md)，通知提供“打开模型设置”动作；AI 成功时由 `AddViaAiAsync` 显示成功提示。
- 定时任务：无。

## 配置与依赖

- providers.json：当前厂商、默认模型、认证、静态参数、阶梯与档位；路径与迁移见 [system-resources.md](../system-resources.md)。
- API Key：仅以 AES-256-GCM 密文保存；解密主密钥来自 Windows Credential Manager，凭据不保存厂商 Key 明文。
- 网络：使用 `HttpClient` 直连 OpenAI 兼容端点，30 秒超时；只在端点明确拒绝 `response_format` 时执行最多两次格式降级，不跨厂商故障转移。
- 时钟：构造注入 `TimeProvider`；AI 提示词把同一时钟转换为东八区，本地降级解析仍使用系统本地时间。

## 已知限制与注意事项

- ✅ 用户定案（2026-11-27）：不引用 `Microsoft.Extensions.AI`，继续使用 `HttpClient` 直连 OpenAI 兼容端点；请求参数合并、密钥保护、备用模型和失败降级由现有链路维护
- AI 只支持一层步骤，不推断步骤时间。先后独立任务的前置关系由 `prerequisiteIndexes` 表达，只接受“小于当前下标且标题有效”的任务；不推断前置任务的时间顺序。汇总父任务目前只靠提示词禁止，生成器不做语义识别；模型不遵守时仍会按普通任务保存。
- 任务级重复规则只在模型填写 `recurrence` 或用户输入含重复词时设置，拆分出的多条任务共用同一回退来源。
- 提醒规则只读取用户输入的本地解析结果与归一后的截止时间；模型返回的 JSON 不参与提醒判定。没有截止时间的任务不设默认提醒，显式写了提醒词的仍保留。
- 每条生成任务优先保存模型返回的细节；只有首条未返回细节时才回退到输入细节。本地降级保存到单条任务。
- `response_format` 待改为配置驱动：在“AI 任务生成”页的每个厂商高级配置和每个模型配置中提供该字段，默认键名为 `response_format`，用户可自定义键名。部分厂商对其他认证头或思考参数的兼容性仍需真实环境联调。
- 格式降级只识别 HTTP 400 且错误文本明确指向 `response_format` / `json_schema` 的响应；厂商使用其他状态码或错误文案时仍会直接降级到本地解析。
- 凭据库读写需真实 Windows 环境；单测注入主密钥工厂，避免访问或污染用户凭据。
- 配置与模型列表的交互细节见 [AI模型配置.md](AI模型配置.md)，本页不重复定义。

## 变更记录

- 2026-12-13：新增 `AiReminderPolicy`：用户未说明提醒方式时，AI 生成结果有截止时间默认准时，无截止时间不提醒；显式提醒（准时、固定偏移、自定义偏移）仍优先，即使没有截止时间也保留。生成器在归一截止时间后写入提醒，并补 `AiReminderPolicyTests`。见 [decisions/2026-12-13-AI生成任务未说明提醒时默认准时](../../lore/decisions/2026-12-13-AI生成任务未说明提醒时默认准时.md)。
- 2026-12-06：提示词禁止生成“任务总结”“总任务”“汇总”“安排”等汇总父任务，`steps` 只用于同一任务的细分动作；先后独立事情改为多条任务，并通过结构化输出新增的 `prerequisiteIndexes` 指向前一条。生成器按数组下标映射真实任务 Id，只接受更早且标题有效的前置项，全部任务创建后调用 `SetPrerequisitesAsync` 写入前置关系。补提示词与顺序任务前置链测试。
- 2026-12-04：重写系统提示词的细节格式：只列输入中实际存在的【地点】【时间】【事件】等信息，缺少的项省略，不再输出注意事项和分析；“原文依据”原样引用用户输入。日期没有具体时刻时 `dueAt` 默认 09:00，并在生成器中用 `AiDueAtPolicy` 归一。结构化输出新增 `recurrence` 字段，生成器用 `AiRecurrencePolicy` 写入重复规则，模型缺失时回退本地重复词；补对应纯函数与集成测试。
- 2026-11-28：删除模型 Fallback 参数层；请求仍按厂商参数、模型参数、思考档位合并，AI 生成与失败降级行为不变。
- 2026-11-28：复核 `src/easyTodo.App/App.xaml.cs` 本次仅移除 ToolTipHint 初始化，AI 服务注册、请求与降级链不变。
- 2026-11-28：AI 提示词要求提炼标题并按地点、事件、注意事项整理细节及原文依据；生成器逐条保存模型返回的 `details`，首条缺省时回退输入细节。补提示词与真实请求写盘回归。
- 2026-11-28：AI 本地降级原因接入通知中心，并提供打开模型设置的操作入口。
- 2026-11-28：中央添加待办输入区把标题与任务细节分别发送给 AI；`CreateFromAiJsonAsync` 把细节写入首条生成任务，`LocalFallbackAsync` 保留细节、提醒和重复规则。补请求内容与本地降级回归。
- 2026-11-27：纸张过渡时长统一为 300ms；AI 请求和降级行为不变。
- 2026-11-27：应用启动、主窗和设置相关日志接入 Serilog；AI 请求与降级行为不变，日志不记录 API Key 或任务标题。
- 2026-11-27：确认不引用 `Microsoft.Extensions.AI`，保留现有 `HttpClient` 请求链与全部降级行为。

- 2026-11-26：修复 DeepSeek 拒绝 `response_format=json_schema` 导致 AI 拆解不可用；增加 `json_schema → json_object → 无 response_format` 兼容降级，并把真实 HTTP 错误原因接入主窗提示。系统提示词与注入时间固定为东八区；补充无思考阶梯、格式降级、错误提示与东八区回归测试。
- 2026-11-26：更新设置 UI 已接线的现状；生成链路改用 schema v2 的当前厂商/默认模型/密文 Key；请求参数统一走 `RequestBodyComposer`，补模型级静态参数与思考档位继承；增加真实请求、结构化写入与降级测试。
- 2026-11-22：建任务栏接入「AI 拆解」与首次隐私确认；本地降级识别重复词后写 `Recurrence`。
- 2026-11-19：落地提示词、请求合并、Key 加密与三级降级核心。
