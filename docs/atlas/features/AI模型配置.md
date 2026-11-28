# AI 模型配置

最后校验：2026-11-28
状态：✅ 已落地

- 关联 lore：[API Key 密文与凭据主密钥分离](../../lore/decisions/2026-11-26-API-Key密文与凭据主密钥分离.md)、[多厂商参数分层与思考档位继承](../../lore/decisions/2026-11-26-多厂商参数分层与思考档位继承.md)、[模型列表请求按连接配置失效](../../lore/decisions/2026-11-26-模型列表请求按连接配置失效.md)
- 关联坑点：[凭据持久化标志与账户归属校验](../../lore/pitfalls/2026-11-26-凭据持久化标志与账户归属校验.md)、[继承档位写入模型导致厂商切换失效](../../lore/pitfalls/2026-11-26-继承档位写入模型导致厂商切换失效.md)、[旧模型请求覆盖新厂商状态](../../lore/pitfalls/2026-11-26-旧模型请求覆盖新厂商状态.md)、[按档位数量生成ID删除后重复](../../lore/pitfalls/2026-11-26-按档位数量生成ID删除后重复.md)、[模型端点拒绝JSON-Schema导致AI拆解降级](../../lore/pitfalls/2026-11-26-模型端点拒绝JSON-Schema导致AI拆解降级.md)
- 关联功能：[AI任务生成.md](AI任务生成.md)、[设置资料卷.md](设置资料卷.md)

## 1. 业务需求

用户在设置资料卷的「AI 任务生成」页管理模型厂商、模型与思考强度，不离开待办页。配置支持内置厂商与自定义端点；API Key 在配置文件中只保存密文，解密主密钥保存在 Windows 凭据管理器。模型选择、逐档生效和生成请求使用同一份持久化配置，坏配置不导致应用崩溃，网络失败由 AI 任务生成链降级到本地解析。

成功标准：添加厂商后可获取或手工添加模型；模型和厂商均可配置自定义参数、思考档位与默认档位；当前生效厂商、模型和档位跨重启保留；手改配置文件中的明文 `apiKey` 后，下次加载自动迁移为 `apiKeyCipher`。已保存的 API Key 在输入框中显示星号，留空保存不会清除原密钥；只有输入过密钥或存在已保存密钥时才能测试连接。模型与厂商表单在输入框失焦后自动保存，页面不提供手动保存按钮。

## 2. 入口与调用链

- 设置入口：标题栏「设置」或 `Ctrl+Alt+S` → [设置资料卷](设置资料卷.md) → 切到 AI 卷。该卷初始只有「＋ 添加模型厂商 ▾」；无厂商时不自动创建草稿。
- 添加厂商：点击下拉按钮选择内置模板或「自定义 / 本地」→ `BuildAiBody`（`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:1035`）调用 `PrepareAiProviderSwitch` → `SettingsViewModel.NewProviderFromTemplate` 或 `NewProviderCommand` → `SaveProvider(false)` 持久化并展开卡片。
- 厂商卡片：`BuildAiProviderCard`（`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:1098`）负责展开、使用与两次点击删除。展开后才显示名称、Base URL、Bearer / X-Api-Key / 无鉴权、API Key、获取模型、添加模型和高级配置；未保存草稿不会显示为「已生效」。
- API Key 与连接测试：`BuildAiProviderEditor`（`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:1182`）用 `HasSavedApiKey` / `AiApiKeyPlaceholder` 显示已保存密钥的星号；`CanTestConnection` 控制「测试连接」按钮。点击后先保存当前厂商配置并解密 Key，再由 `AiModelListClient.TestConnectionAsync`（`src/easyTodo.App/Ai/AiModelListClient.cs:20`）请求 `{baseUrl}/models`。404 视为端点可达但不提供模型列表，401/403 报告鉴权失败，其他非 2xx 报告 HTTP 错误。
- 获取模型：`BuildAiProviderEditor` 的「获取模型列表」→ `SettingsViewModel.FetchModelsAsync`（`src/easyTodo.App/ViewModels/SettingsViewModel.cs:771`）先保存当前连接配置和解密 Key → `AiModelListClient.FetchAsync`（`src/easyTodo.App/Ai/AiModelListClient.cs:64`）请求 `{baseUrl}/models` → 结果进入 `AvailableAiModels`，逐项添加或显示错误。Base URL、鉴权、Key 或厂商变化会使上一代请求失效，旧响应不能覆盖当前列表。
- 模型操作：获取结果「添加」→ `AddFetchedModel`；「添加模型 / 修改」→ `OpenAiModelDetail`（`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:525`）进入右侧模型资料卷；「设为生效」→ `SelectModel`；「删除」→ `RemoveModel`。删除生效模型时改选同厂商下一模型；删除厂商时同步清理当前选择和级联状态。
- 模型资料卷：`BuildAiDetailBody`（`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:1544`）编辑模型 ID、显示名称、自定义参数、Fallback、思考路径、默认档位和档位表。输入框失焦后由 `BindAiModelBlurSave` 自动调用 `SaveModelDraft`（`src/easyTodo.App/ViewModels/SettingsViewModel.cs:562`）并持久化；某档「生效」也走同一保存链。关闭资料卷或切厂商前先 `FlushSave` 落盘防抖编辑。
- 逐档生效：`BuildThinkingEditor`（`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:1737`）以「档位 ID / 显示名称 / 参数值 / 删除 / 生效」五列表格编辑；删除需两次点击。模型有独立阶梯时写模型 `ActiveLevelId`；没有独立阶梯时写厂商 `ActiveLevelId` 并继承厂商阶梯。`SettingsViewModel.ModelActiveLevelId` 保存当前编辑模型的实际生效档位，按钮显示「已生效」或「生效」。
- 生成消费：中央添加代办输入区「AI 拆解」→ [AI 任务生成](AI任务生成.md) 的 `MainWindow.AddViaAiAsync` → `AiTaskGenerator.GenerateAsync` 读取 `AiConfigFileService.ActiveProvider` / `DefaultModel`，解密 Key 后用 `RequestBodyComposer` 组装请求。
- 键盘：设置卷打开时 `Esc` 先调用 `SettingsDocumentsOverlay.CloseTopLayer` 收起模型资料卷；仍由设置层吞掉，不穿透关闭背景待办纸。焦点在输入框时正常文字输入优先。

## 3. 涉及文件

| 文件 | 角色 | 备注 |
|---|---|---|
| `src/easyTodo.App/ViewModels/SettingsViewModel.cs` | 配置状态与命令 | 厂商/模型草稿、保存回滚、API Key 星号状态、连接测试、获取模型代次隔离、档位归属与 `ModelActiveLevelId` |
| `src/easyTodo.App/Views/SettingsDocumentsOverlay.cs` | AI 卷与模型资料卷 UI | 厂商卡片、Key 星号、连接测试、五档位表、参数列表、失焦自动保存、右侧叠页动画与 Esc 顶层关闭 |
| `src/easyTodo.App/Ai/ProviderModels.cs` | 配置模型与内置模板 | schema v2、`Vendors`、认证、模型、阶梯与兼容别名 |
| `src/easyTodo.App/Ai/ProviderCatalog.cs` | 配置解析与收敛 | 旧字段兼容、默认值、非法项降级、迁移标记 |
| `src/easyTodo.App/Ai/AiConfigFileService.cs` | 文件与密钥桥接 | 原子保存、明文迁移、加密/解密、轮换主密钥 |
| `src/easyTodo.App/Ai/ApiKeyCipher.cs` | API Key 认证加密 | AES-256-GCM，随机 nonce，篡改检测 |
| `src/easyTodo.App/Ai/CredentialStore.cs` | 主密钥保管 | 默认/命名凭据账户、归属校验、本机持久化 |
| `src/easyTodo.App/Ai/AiModelListClient.cs` | 模型列表与连接测试客户端 | OpenAI 兼容 `GET /models`，15 秒超时；连接测试复用同一端点并区分鉴权失败与 404 |
| `src/easyTodo.App/Ai/RequestBodyComposer.cs` | 请求参数合并 | 厂商/模型/档位/Fallback 分层与受保护键 |
| `src/easyTodo.App/App.xaml.cs` | DI 注册 | `AiConfigFileService`、`AiModelListClient`、`AiTaskGenerator` 单例 |
| `tests/easyTodo.Ai.Tests/` | 核心测试 | 配置迁移、加密、目录收敛、合并、模型列表与生成降级 |
| `tests/easyTodo.App.Tests/AiSettingsCascadeTests.cs` | WPF 交互回归 | 空态、下拉、五列表格、两次删除、级联布局与窄屏 |
| `tests/easyTodo.App.Tests/SettingsAiConfigurationTests.cs` | 状态机回归 | 激活、删除、回滚、请求隔离、档位 ID 复用 |

## 4. 数据流 / 关键流程

1. **安全保存**：编辑 Key → 从厂商 `KeyringAccount`（默认 `easytodo/crypto-key`）取 32 字节主密钥 → AES-256-GCM 加密 → 仅 `apiKeyCipher` 与账户名写入 providers.json → `.tmp` 原子替换。
2. **明文迁移**：加载识别顶层 `apiKey` 或 `auth.apiKey` → 在内存副本中逐项加密并删除明文字段 → 原子回写 → 重新收敛加载；迁移失败保留原文件并给出 warning。
3. **参数合并**：传输层先写 `model` / `messages` / `stream` / `response_format` → 厂商静态参数 → 模型同名静态参数整条替换 → 当前思考档位（`null` 表示不发送该键）→ 模型 Fallback 深合并；所有用户层都不得覆盖传输字段。
4. **档位继承**：`model.Ladder ?? provider.Ladder` 决定阶梯；有模型阶梯时档位属于模型，否则只读厂商 `ActiveLevelId`。清除模型阶梯同时清空模型残留 `ActiveLevelId`。
5. **失败收场**：保存失败恢复内存配置并重新加载；解密失败标记 `KeyUnavailable` 要求重录；获取模型失败显示状态文本；生成请求失败按既有本地解析降级，不阻断建任务。
6. **密钥回显**：加载厂商后只把 `ApiKeyCipher` 是否存在写入 `HasSavedApiKey`，输入框本身仍为空；页面用不可输入的 `********` 覆盖层表示已保存。输入新 Key 时覆盖层隐藏，失焦且输入为空时恢复星号。
7. **自动保存**：模型输入框失焦后把当前草稿写入正在编辑的模型；保存时保留 `_editingModelId`，避免重复失焦把同一模型误判为新增。参数开关和删除立即保存，其他输入在失焦后保存。

## 5. 对外接口

- 模型列表：OpenAI 兼容 `GET {baseUrl}/models`，契约见 [interfaces.md](../interfaces.md#openai-兼容模型接口)。
- 对话生成：OpenAI 兼容 `POST {baseUrl}/chat/completions`，契约见 [interfaces.md](../interfaces.md#openai-兼容模型接口)；业务结果转换见 [AI任务生成.md](AI任务生成.md)。
- 消息队列：空 —— 本功能不依赖消息队列。
- 定时任务：空 —— 配置仅在用户操作或应用加载时处理。

## 6. 配置与依赖

- 配置文件：%APPDATA%\easyTodo\config\providers.json，schema v2；旧 `providers` / `activeProviderId` 等字段由收敛层兼容。
- 凭据：Windows Credential Manager 只保存主密钥，不保存厂商 API Key 明文；资源与清理方式见 [system-resources.md](../system-resources.md)。
- 第三方：用户选择的 OpenAI 兼容端点；不在代码中硬编码密钥，不假设所有厂商都提供 `/models` 或思考参数。
- 环境变量：空 —— 端点与认证来自 providers.json。

## 7. 已知限制与注意事项

- `/models` 是可选兼容能力：404、非 OpenAI 形状、空列表或网络错误都会显示原因，用户仍可手工填写真实模型 ID。
- 内置模板只提供端点与部分思考路径，不代表厂商永久支持；模型能力、限额及参数取值需以厂商当前文档为准。
- 凭据读写依赖真实 Windows 凭据库，核心测试通过注入主密钥工厂覆盖迁移/加密，未在单元测试中污染用户凭据。
- 配置文件可手改，但并发外部编辑与多进程写保护不在本功能范围；应用自身已有单实例保护。
- 旧 SettingsView/SettingsWindow 已删除；现行配置入口只有设置资料卷。
- 已修复状态问题的根因与复发防护见文首 lore 坑点；改请求代次、档位归属或凭据标志时必须同步回归测试。
- 「测试连接」只验证 `/models` 的网络与鉴权，不保证 `/chat/completions` 或具体模型可用；生成兼容性仍由 AI 任务生成的格式降级链处理。

## 8. 变更记录（功能级）

- 2026-11-28：模型资料卷显示当前实际生效的思考档位；切换档位后按钮文案与 `ModelActiveLevelId` 同步更新，保存与继承规则不变。
- 2026-11-28：设置卷与 AI 模型级联动画接入关闭/极速/完全三档；AI 配置、加密、参数合并和模型列表行为不变。
- 2026-11-27：设置卷与 AI 模型级联过渡时长统一为 300ms；配置、加密和模型列表行为不变。
- 2026-11-27：应用启动与设置保存日志接入 Serilog；配置、加密、参数合并和模型列表行为不变。
- 2026-11-27：确认 AI 请求不引入 `Microsoft.Extensions.AI`，继续使用 `HttpClient` 直连；配置、加密、参数合并和模型列表行为不变。
- 2026-11-26：补充 API Key 星号回显、连接测试按钮与状态、模型/厂商表单失焦自动保存；自定义参数改四列表格并支持开关；静态说明改为 Tooltip，按钮内显示帮助标记；模型资料卷改右缘轻叠、独立显隐动画，打开时仅 AI 主纸左移，其他设置资料位置不变。
- 2026-11-26：重写为多厂商配置驱动；新增 11 个内置/自定义模板、加密迁移、模型列表获取、厂商卡片、右侧模型资料卷、五列思考档位表与逐档生效；修复凭据持久化/归属、档位继承、请求并发隔离和档位 ID 复用；补充 AI 核心与 WPF STA 回归。
