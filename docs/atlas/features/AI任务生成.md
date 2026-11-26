# AI 任务生成

最后校验：2026-11-26
状态：✅ 已落地（设置配置、建任务入口与真实请求均已接线）

- 关联功能：[AI模型配置.md](AI模型配置.md)（厂商、模型、Key 与思考强度的现行入口）、[设置资料卷.md](设置资料卷.md)
- 关联 lore：[API Key 密文与凭据主密钥分离](../../lore/decisions/2026-11-26-API-Key密文与凭据主密钥分离.md)、[多厂商参数分层与思考档位继承](../../lore/decisions/2026-11-26-多厂商参数分层与思考档位继承.md)

## 业务需求

用户在建任务输入框中用自然语言描述任务，点击「AI 拆解」后由当前生效厂商生成一条或多条任务及一层步骤。未配置、密钥不可用、模型缺失、网络/协议失败或 AI 内容不合格时，不阻断操作，自动用本地中文时间规则创建任务，并尽可能保留重复词。成功结果与本地降级结果都经统一 `TodoService` 写路径入库。

AI 厂商、模型和思考强度只在设置资料卷配置；待办页不承担模型管理。请求体合并是设置意图与真实请求之间的唯一转换层，用户自定义参数不能覆盖传输独占字段。

## 入口与调用链

```
建任务输入框「AI 拆解」（MainWindow.xaml.cs:1712 / AddViaAiAsync:1736）
  → 空输入拦截；首次使用确认隐私（AppSettings.AiPrivacyConfirmed，:1742）
  → AiTaskGenerator.GenerateAsync（Ai/AiTaskGenerator.cs:37）
      ├─ AiConfigFileService.ActiveProvider → TryGetApiKey
      ├─ DefaultModel；PromptBuilder.Build（系统/用户提示 + 注入时钟）
      ├─ BuildTransportBody（:82）→ RequestBodyComposer.ComposeRequest（:54）
      ├─ POST {baseUrl}/chat/completions（30 秒超时，:56-:64）
      ├─ choices[0].message.content
      ├─ CreateFromAiJsonAsync（:103）：去 ```json 围栏 → tasks 数组
      │     title 必填 / dueAt 可解析 / steps 仅一层
      │     → TodoService.AddAsync（步骤 TaskKind.Step）
      └─ 任一步失败 → LocalFallbackAsync（:148）
            → Notify 消息 → NaturalTimeParser.Parse
            → TodoService.AddAsync；有重复词再 UpdateAsync 写 Recurrence
  → 返回 FallbackLevel.Ai / Local / Bare，供主窗撤销反馈
```

关键分支：无厂商、无 Key、无模型都直接本地降级；AI 返回 `tasks` 但无合法 title 时也降级。模型返回的截止时间缺失或非法时创建无截止任务，不擅自推断。步骤不携带截止时间，并固定为 `TaskKind.Step`。

## 涉及文件

| 文件 | 说明 |
|---|---|
| `src/easyTodo.App/MainWindow.xaml.cs` | 「AI 拆解」入口、隐私确认、生成结果与撤销反馈 |
| `src/easyTodo.App/Ai/AiTaskGenerator.cs` | 真实请求、AI JSON 校验/转换、本地降级与重复词写回 |
| `src/easyTodo.App/Ai/PromptBuilder.cs` | 系统提示词、用户时间上下文、结构化输出 Schema |
| `src/easyTodo.App/Ai/AiConfigFileService.cs` | 当前厂商/默认模型解析、Key 解密、配置持久化 |
| `src/easyTodo.App/Ai/RequestBodyComposer.cs` | 传输层保护、厂商/模型/档位/Fallback 合并 |
| `src/easyTodo.App/Ai/ProviderModels.cs` | schema v2 配置模型与兼容别名 |
| `src/easyTodo.App/Ai/ApiKeyCipher.cs`、`src/easyTodo.App/Ai/CredentialStore.cs` | API Key 密文与 Windows 凭据主密钥 |
| `src/easyTodo.App/App.xaml.cs` | AI 配置服务、模型列表客户端与生成器 DI 注册 |
| `tests/easyTodo.Ai.Tests/AiTaskGeneratorTests.cs` | 生效配置、认证、参数合并、AI 写入与各级降级 |
| `tests/easyTodo.Ai.Tests/RequestBodyComposerTests.cs` | 合并顺序、保护键、路径与档位继承 |
| `tests/easyTodo.Ai.Tests/AiConfigFileServiceTests.cs` | 明文迁移、密文保存、解密失败与凭据标志 |

## 数据流 / 关键流程

1. 生成器只读 `AiConfigFileService` 的当前内存配置；设置页保存成功后立即可用，不另存第二份模型选择。
2. `BuildTransportBody` 固定模型 ID、messages、非流式与 JSON Schema；`ComposeRequest` 再合入用户参数层，`messages` / `model` / `stream` / `tools` / `tool_choice` / `input` / `response_format` / `n` 不可覆盖。
3. 思考档位按「模型独立阶梯优先，否则继承厂商阶梯与厂商当前档位」解析；`null` 档位值表示不发送该参数，便于表达关闭。
4. AI 结果逐条经 `TodoService.AddAsync` 入库；已有同批任务不会因后续坏条目整体丢弃，但没有任何合法标题时改走本地降级。
5. 本地降级同样走 `TodoService`，所以时间校验、提醒推导、同步版本与变更广播不被绕过。

## 对外接口

- HTTP：OpenAI 兼容 `POST {baseUrl}/chat/completions`，完整契约见 [interfaces.md](../interfaces.md#openai-兼容模型接口)。
- 事件：`AiTaskGenerator.Notify` 在本地降级时发布原因文本；当前主窗生成结果自行展示，Notify 没有独立订阅方。
- 定时任务：无。

## 配置与依赖

- providers.json：当前厂商、默认模型、认证、静态参数、阶梯与档位；路径与迁移见 [system-resources.md](../system-resources.md)。
- API Key：仅以 AES-256-GCM 密文保存；解密主密钥来自 Windows Credential Manager，凭据不保存厂商 Key 明文。
- 网络：使用 `HttpClient` 直连 OpenAI 兼容端点，30 秒超时，无自动重试或跨厂商故障转移。
- 时钟：构造注入 `TimeProvider`，提示词和本地解析使用同一本地时间。

## 已知限制与注意事项

- ? 尚未引入 `Microsoft.Extensions.AI` 的 `IChatClient` 抽象；当前直连是为了完整控制「传输层 + 用户参数层」的合并顺序。后续若引入，必须证明保护键、档位继承、Fallback 与降级行为等价。
- AI 只支持一层步骤，不推断步骤时间、前置关系或重复规则；这些字段由用户后续编辑。
- 部分厂商拒绝 `response_format`、自定义认证头或统一思考参数；设置可调整参数，但兼容性仍需真实厂商联调。
- Notify 当前无订阅方，实际反馈依赖 `MainWindow.AddViaAiAsync` 的返回级别；新增调用方时应显式处理 `Notify`，不能假设已弹 Toast。
- 凭据库读写需真实 Windows 环境；单测注入主密钥工厂，避免访问或污染用户凭据。
- 配置与模型列表的交互细节见 [AI模型配置.md](AI模型配置.md)，本页不重复定义。

## 变更记录

- 2026-11-26：更新设置 UI 已接线的现状；生成链路改用 schema v2 的当前厂商/默认模型/密文 Key；请求参数统一走 `RequestBodyComposer`，补模型级静态参数、Fallback 与思考档位继承；增加真实请求、结构化写入与降级测试。
- 2026-11-22：建任务栏接入「AI 拆解」与首次隐私确认；本地降级识别重复词后写 `Recurrence`。
- 2026-11-19：落地提示词、请求合并、Key 加密与三级降级核心。
