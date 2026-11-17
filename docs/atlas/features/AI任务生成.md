# AI 任务生成

最后校验：2026-11-18
状态：✅ P2 已落地（开发文档 §8；设置页 UI 与真实请求联调未做，见已知限制）

## 业务需求

新增大模型厂商 = 只改 providers.json（数据驱动）；请求体合并纯函数（设置页预览与真实请求同源）；密文落盘（主密钥进凭据管理器）；坏配置永不崩溃；生成失败三级降级。

## 入口与调用链

```
建任务输入（UI 接入点待接 AiTaskGenerator.GenerateAsync，? 当前走本地解析）
  → PromptBuilder.Build（系统提示词 + 时间上下文）
  → AiTaskGenerator.GenerateAsync
        ├─ AiConfigFileService.Load → ProviderCatalog.Load（收敛）
        ├─ TryGetApiKey（CredentialStore 主密钥 → ApiKeyCipher 解密；失败标记重录）
        ├─ HttpClient POST {baseUrl}/chat/completions
        │     body = 受保护键(model/messages/stream/response_format) + RequestBodyComposer.ComposeUserLayer
        ├─ CreateFromAiJsonAsync（title 必填 / dueAt ISO8601 / steps 一层）
        └─ 失败 → LocalFallbackAsync（NaturalTimeParser）→ 无时间裸任务
```

## 涉及文件

| 文件 | 说明 |
|---|---|
| src/easyTodo.App/Ai/ProviderModels.cs | providers.json 模型（阶梯/档位/逃生口） |
| src/easyTodo.App/Ai/RequestBodyComposer.cs | 合并引擎纯函数（受保护键三来源拦截 + 点号路径 + 深合并） |
| src/easyTodo.App/Ai/ProviderCatalog.cs | 收敛器纯函数（8.5 规则表逐条） |
| src/easyTodo.App/Ai/ApiKeyCipher.cs | AES-256-GCM：base64(nonce12+密文+tag16) |
| src/easyTodo.App/Ai/CredentialStore.cs | 凭据管理器 easytodo/crypto-key（CredWrite/CredRead P/Invoke） |
| src/easyTodo.App/Ai/AiConfigFileService.cs | 文件服务：加载/明文迁移回写/解密（解密失败≠解析失败） |
| src/easyTodo.App/Ai/PromptBuilder.cs | 系统提示词 + 结构化输出 Schema |
| src/easyTodo.App/Ai/AiTaskGenerator.cs | 生成管线 + 降级链 |
| tests/easyTodo.Ai.Tests/RequestBodyComposerTests.cs | 12 用例（8.7-1~5） |
| tests/easyTodo.Ai.Tests/ProviderCatalogTests.cs | 13 用例（8.7-6~8） |
| tests/easyTodo.Ai.Tests/ApiKeyCipherTests.cs | 5 用例（8.7-9~10 密文部分） |

## 已知限制

- ? 传输层用 HttpClient 直连 OpenAI 兼容端点，未引入 Microsoft.Extensions.AI 的 IChatClient 抽象——为了完整控制"受保护键 + 用户参数层"的组装顺序；后续若引入需保证两者等价（待用户决策回写文档）
- ? 设置页 UI（参数预览 / 录入 Key / 阶梯开关 / 主密钥轮换按钮）未做——核心纯函数已就绪，预览页可直接调 ComposeUserLayer
- ? AiTaskGenerator 未接入纸堆 UI 建任务入口（当前建任务只走本地解析）；接入后需加"首次使用 AI 前隐私确认"（8.6 隐私规则）
- ? 凭据管理器读写（CredWrite/CredRead）无单测（需要真实凭据库环境）；密文部分已单测
- ? providers.json 的 auth type "x-api-key:<头名>" 解析已支持，无实际厂商联调
- ? 降级链 UI 提示经 Notify 事件，当前无订阅方（静默降级）
