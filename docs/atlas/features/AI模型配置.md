# AI 模型配置

最后校验：2026-12-13
状态：✅ 已落地

- 关联 lore：[API Key 密文与凭据主密钥分离](../../lore/decisions/2026-11-26-API-Key密文与凭据主密钥分离.md)、[多厂商参数分层与思考档位继承](../../lore/decisions/2026-11-26-多厂商参数分层与思考档位继承.md)、[模型列表请求按连接配置失效](../../lore/decisions/2026-11-26-模型列表请求按连接配置失效.md)
- 关联坑点：[设置正文重建后滚动位置回到顶部](../../lore/pitfalls/2026-11-28-设置正文重建后滚动位置回到顶部.md)、[继承档位写入模型导致厂商切换失效](../../lore/pitfalls/2026-11-26-继承档位写入模型导致厂商切换失效.md)、[按档位数量生成ID删除后重复](../../lore/pitfalls/2026-11-26-按档位数量生成ID删除后重复.md)
- 关联功能：[AI任务生成.md](AI任务生成.md)、[设置资料卷.md](设置资料卷.md)

## 1. 业务需求

用户在设置资料卷的“AI 任务生成”页管理厂商、模型和思考强度，不离开待办页。配置支持内置厂商与自定义端点；API Key 在配置文件中只保存密文，解密主密钥保存在 Windows 凭据管理器。模型选择、逐档生效和生成请求使用同一份持久化配置；坏配置不导致应用崩溃，网络失败由 AI 生成链降级到本地解析。

成功标准：添加厂商后可获取或手工添加模型；厂商和模型均可配置自定义参数与思考档位；每个阶梯的第一个档位默认生效，当前厂商、模型和档位跨重启保留。思考档位不再提供“默认档位”选择列和“显示名称”列，档位 ID 同时作为存储标签。手改明文 `apiKey` 后，下次加载自动迁移为 `apiKeyCipher`；已保存 Key 显示星号，留空保存不会清除原密钥。表单失焦自动保存，页面不提供手动保存按钮。

## 2. 入口与调用链

- 设置入口：标题栏设置图标或 `Ctrl+Alt+S` → [设置资料卷](设置资料卷.md) → AI 卷。无厂商时只显示“＋ 添加模型厂商 ▾”，不自动创建草稿。
- 添加厂商：按钮位于厂商卡片列表下方。点击自绘下拉菜单选择内置模板或“自定义 / 本地” → `BuildAiBody`（`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:1680`）→ `NewProviderFromTemplate` / `NewProviderCommand` → `SaveProvider(false)` 持久化并展开新卡片。
- 厂商卡片：`BuildAiProviderCard`（`:1807`）负责展开、使用与两次点击删除。展开后才显示名称、Base URL、鉴权类型、API Key、测试连接、获取模型、添加模型和高级设置；添加模型保留在厂商编辑区内。
- 状态按钮：厂商“使用此模型 / 已生效”、模型“设为生效 / 已生效”、参数“取消 / 启用”都通过 `ApplyButtonState`（`:3379`）同步文字、边框、底色和前景色；已生效按钮禁用，不能重复点击。
- API Key 与连接测试：`BuildAiProviderEditor`（`:1895`）用 `HasSavedApiKey` / `AiApiKeyPlaceholder` 显示星号；`CanTestConnection` 控制按钮。点击后先保存当前配置并解密 Key，再由 `AiModelListClient.TestConnectionAsync` 请求 `{baseUrl}/models`。404 表示端点可达但不提供模型列表，401/403 表示鉴权失败，其他非 2xx 显示 HTTP 错误。
- 获取模型：`SettingsViewModel.FetchModelsAsync` 先保存连接配置和解密 Key → `AiModelListClient.FetchAsync` → `AvailableAiModels`。Base URL、鉴权、Key 或厂商变化会使上一代请求失效，旧响应不能覆盖当前列表。
- 模型操作：获取结果“添加” → `AddFetchedModel`；“添加模型 / 修改” → `OpenAiModelDetail`（`:533`）打开右侧模型资料卷；“设为生效” → `SelectModel`；“删除” → 二次点击后 `RemoveModel`。删除生效模型时改选同厂商下一模型；删除厂商时清理当前选择和级联状态。
- 模型资料卷：`BuildAiDetailBody`（`:2286`）编辑模型 ID、显示名称、自定义参数和思考阶梯。“← 返回 AI 设置”位于资料页头右侧。输入框失焦由 `BindAiModelBlurSave`（`:3190`）调用 `SaveModelDraft`；关闭资料或切厂商前先 `FlushSave`。
- 高级设置：`BuildAiProviderEditor` 用“横线 + ▸/▾ 高级设置 + 横线”作为整块点击分隔线；展开后显示“自定义参数”和“厂商默认思考强度”。
- 自定义参数：`BuildParamEditor`（`:2352`）四列为“参数名 / 参数值 / 状态 / 删除”，与思考表格统一行背景、按钮尺寸和添加按钮宽度；参数值接受合法 JSON，关闭状态不发送该参数。
- 思考档位：`BuildThinkingEditor`（`:2472`）四列为“档位 ID / 参数值 / 删除 / 生效”，无默认档位列、显示名称列和清除按钮。`effectiveActive = activeLevel ?? levels.FirstOrDefault()?.Id`，因此第一个档位默认显示“已生效”；删除当前生效档位后回退第一个档位。
- 档位归属：模型有独立阶梯时写模型 `ActiveLevelId`；没有独立阶梯时写厂商 `ActiveLevelId` 并继承厂商阶梯。`SettingsViewModel.ModelActiveLevelId` 保存当前模型的实际生效档位。
- 滚动位置：AI 卷正文包在 `VerticalScrollBarVisibility=Hidden` 的 `ScrollViewer` 内，窗口变矮时整页可上下滚动且不显示滚动条；新增参数/档位、切换启用或档位后刷新正文，通过 `SetBodyContent`（`:656`）保留滚动偏移；首次打开模型详情不继承旧位置。
- 键盘：设置层 `Esc` 先调用 `CloseTopLayer` 收起模型资料卷；仍由设置层吞掉，不穿透关闭背景待办纸。文本框聚焦时文字输入优先。

## 3. 涉及文件

| 文件 | 角色 | 备注 |
|---|---|---|
| `src/easyTodo.App/ViewModels/SettingsViewModel.cs` | 配置状态与命令 | 厂商/模型草稿、保存回滚、连接测试、模型列表代次、首个档位默认生效与 `ModelActiveLevelId` |
| `src/easyTodo.App/Views/SettingsDocumentsOverlay.cs` | AI 卷与模型资料卷 UI | 自绘厂商菜单、纸片按钮、四列参数与四列思考表格、二次删除、高级设置分隔线、隐藏滚动条的整页滚动与滚动恢复 |
| `src/easyTodo.App/Ai/ProviderModels.cs` | 配置模型与内置模板 | schema v2、厂商、认证、模型、阶梯与兼容别名 |
| `src/easyTodo.App/Ai/ProviderCatalog.cs` | 配置解析与收敛 | 旧字段兼容、默认值、非法项降级、迁移标记 |
| `src/easyTodo.App/Ai/AiConfigFileService.cs` | 文件与密钥桥接 | 原子保存、明文迁移、加解密、主密钥轮换 |
| `src/easyTodo.App/Ai/RequestBodyComposer.cs` | 请求参数合并 | 厂商/模型/档位分层与受保护键 |
| `src/easyTodo.App/Ai/AiModelListClient.cs` | 模型列表与连接测试 | OpenAI 兼容 `GET /models`，15 秒超时 |
| `tests/easyTodo.Ai.Tests/` | 核心测试 | 配置迁移、加密、目录收敛、参数合并、模型列表与生成降级 |
| `tests/easyTodo.App.Tests/AiSettingsCascadeTests.cs` | WPF 交互回归 | 空态、下拉、四列表格、二次删除、级联布局与窄屏 |
| `tests/easyTodo.App.Tests/SettingsAiConfigurationTests.cs` | 状态机回归 | 激活、删除、回滚、请求隔离、首个档位默认生效 |
| `tests/easyTodo.App.Tests/AiSettingsEditingTests.cs` | 编辑体验回归 | 新增参数/档位与状态切换的滚动偏移、模型和参数二次删除 |

## 4. 数据流 / 关键流程

1. **安全保存**：编辑 Key → 从厂商 `KeyringAccount` 取主密钥 → AES-256-GCM 加密 → 仅 `apiKeyCipher` 与账户名写入 providers.json → `.tmp` 原子替换。
2. **明文迁移**：加载识别顶层 `apiKey` 或 `auth.apiKey` → 内存副本加密并删除明文字段 → 原子回写 → 重新收敛加载；失败保留原文件并记录 warning。
3. **参数合并**：传输层先写 `model` / `messages` / `stream` / `response_format` → 厂商静态参数 → 模型同名参数整条替换 → 当前思考档位；用户层不得覆盖传输字段。
4. **档位继承**：`model.Ladder ?? provider.Ladder` 决定阶梯；模型有阶梯时档位属于模型，否则只读厂商 `ActiveLevelId`。每个阶梯的第一个档位是默认值与当前生效档位的回退值。
5. **失败收场**：保存失败恢复内存配置并重新加载；解密失败要求重录；获取模型失败显示状态文本；生成失败按本地解析降级，不阻断建任务。
6. **密钥回显**：输入框本身为空，已保存 Key 用不可输入的 `********` 覆盖层表示；输入新 Key 时隐藏覆盖层，失焦且为空时恢复。
7. **自动保存**：模型输入框失焦后写入当前模型，保留 `_editingModelId`；参数开关和删除立即保存，其他输入在失焦后保存。正文重建不改变当前滚动位置。

## 5. 对外接口

- 模型列表：OpenAI 兼容 `GET {baseUrl}/models`，契约见 [interfaces.md](../interfaces.md#openai-兼容模型接口)。
- 对话生成：OpenAI 兼容 `POST {baseUrl}/chat/completions`，业务转换见 [AI任务生成.md](AI任务生成.md)。
- 消息队列：空 —— 本功能不依赖消息队列。
- 定时任务：空 —— 配置仅在用户操作或应用加载时处理。

## 6. 配置与依赖

- 配置文件：应用数据目录下的 providers.json（`%APPDATA%\easyTodo\config\`），schema v2；旧字段由收敛层兼容。
- 凭据：Windows Credential Manager 只保存主密钥，不保存 API Key 明文；资源与清理见 [system-resources.md](../system-resources.md)。
- 第三方：用户选择的 OpenAI 兼容端点；不在代码中硬编码密钥，不假设所有厂商提供 `/models` 或思考参数。
- 环境变量：空 —— 端点与认证来自 providers.json。

## 7. 已知限制与注意事项

- `/models` 是可选能力；404、非 OpenAI 形状、空列表或网络错误都显示原因，用户仍可手工填写模型 ID。
- 内置模板不代表厂商永久支持；模型能力、限额和参数取值以厂商当前文档为准。
- 凭据读写依赖真实 Windows 凭据库；核心测试通过注入主密钥工厂覆盖迁移与加密。
- 配置文件可手改，但并发外部编辑与多进程写保护不在本功能范围。
- 旧 SettingsView/SettingsWindow 已删除；现行入口只有设置资料卷。
- “测试连接”只验证 `/models` 的网络与鉴权，不保证 `/chat/completions` 或具体模型可用。
- 修改请求代次、档位归属、凭据标志或正文刷新逻辑时，必须同步回归测试。

## 8. 变更记录（功能级）

- 2026-12-13：AI 卷正文统一包进隐藏滚动条的 `ScrollViewer`，窗口变矮时整页可滚动；刷新正文仍保留滚动偏移。
- 2026-12-04：厂商高级设置不再显示「全部模型高级设置」与每模型修改入口；模型继续从厂商编辑区的模型行进入模型资料卷编辑。
- 2026-11-28：删除模型 Fallback 配置、编辑入口、旧 `extra` 别名和请求合并逻辑；用户参数层只保留厂商参数、模型参数和思考档位三层。
- 2026-11-28：思考表改为四列，移除默认档位、显示名称和清除配置；第一个档位默认生效，删除生效档位后回退首个档位。添加厂商移到卡片列表下方，添加模型保留在厂商编辑区；状态按钮文字与颜色同步，删除统一二次点击，高级设置改可点击分隔线，模型返回按钮移到页头。自定义参数与思考表格统一，新增编辑操作保留滚动位置。
- 2026-11-28：模型资料卷显示实际生效档位；设置卷与 AI 级联动画接入关闭/极速/完全三档。
- 2026-11-26：增加 API Key 星号、连接测试、失焦自动保存、多厂商卡片、参数列表和右侧模型资料卷；修复凭据持久化、档位归属、请求代次与档位 ID 复用问题。
