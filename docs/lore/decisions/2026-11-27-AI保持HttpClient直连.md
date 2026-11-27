# AI 请求保持 HttpClient 直连，不引入 Microsoft.Extensions.AI

- 日期：2026-11-27
- 状态：已采纳
- 关联约束：INV-014、INV-015
- 关联坑点：无

## 背景

项目已使用 `HttpClient` 实现 OpenAI 兼容请求、认证、参数合并、备用模型和失败降级。用户明确决定不引用第三方 AI 抽象依赖。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：保留现有 HttpClient 请求链 | 行为已联调；完全控制请求参数与错误处理；无新增依赖 | 不同厂商适配仍由项目维护 |
| B 引入 Microsoft.Extensions.AI | 统一 IChatClient 接口 | 需要迁移并验证密钥保护、参数继承、备用模型和降级行为等价 |

## 结论与理由

采用 A。当前多家厂商均通过 OpenAI 兼容端点接入，现有 `RequestBodyComposer` 已承担厂商/模型/档位/Fallback 分层合并。引入抽象不会自动替代这些项目逻辑，却会增加依赖和回归面。

**重新评估条件**：若需要接入协议差异很大的厂商，或希望统一管理流式响应、工具调用和跨厂商测试，再评估引入；必须证明 INV-014/INV-015 与现有降级链等价。

## 相关功能代码

- 功能文档：[atlas/features/AI任务生成.md](../../atlas/features/AI任务生成.md)、[atlas/features/AI模型配置.md](../../atlas/features/AI模型配置.md)
- 核心文件：`src/easyTodo.App/Ai/AiTaskGenerator.cs:25`（HttpClient）、`src/easyTodo.App/Ai/RequestBodyComposer.cs`（参数合并）
