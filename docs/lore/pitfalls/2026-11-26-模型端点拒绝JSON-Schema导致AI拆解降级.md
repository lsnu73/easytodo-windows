# 模型端点拒绝 JSON-Schema 导致 AI 拆解降级

- 首次出现：2026-11-26
- 影响范围：使用不支持 `response_format=json_schema` 的 OpenAI 兼容端点时，所有 AI 拆解请求都会失败并降级到本地解析
- 复现条件：厂商端点对 `response_format=json_schema` 返回 HTTP 400，且响应文本明确包含 `response_format` 或 `json_schema`

## 表象

配置厂商、API Key 和模型后，「AI 拆解」仍不能使用。请求返回：

```text
This response_format type is unavailable now
```

原实现只显示“AI 未可用”，没有保留端点返回的具体原因，因此容易误判为密钥、模型或网络配置错误。

## 根因

生成请求固定使用 `response_format=json_schema`，但 OpenAI 兼容端点并不都支持该字段。DeepSeek 当前端点拒绝 JSON Schema，接受 `response_format=json_object`。请求失败被捕获后只记录异常类型，端点错误文本没有进入用户可见反馈。

## 已采用的修复

生成链在 HTTP 400 且错误文本明确指向格式字段时，依次尝试 `json_object` 和移除 `response_format`；其他错误不重试。最终失败时提取响应中的 `error.message`，由 `AiTaskGenerator.Notify` 发布，主窗订阅后显示真实原因。

## 复发防护

`AiTaskGeneratorTests` 使用本地 TCP 服务覆盖三段路径：JSON Schema 被拒后降级为 JSON Object、JSON Object 被拒后移除格式字段、最终 HTTP 错误保留服务端消息。新增格式兼容逻辑必须继续只对明确指向 `response_format` 的 400 响应降级，不能把鉴权或普通参数错误重试。

## 相关功能代码

- 功能文档：[atlas/features/AI任务生成.md](../../atlas/features/AI任务生成.md)
- 触发位置：`src/easyTodo.App/Ai/AiTaskGenerator.cs:77`（格式降级）、`src/easyTodo.App/Ai/AiTaskGenerator.cs:112`（错误摘要）、`src/easyTodo.App/MainWindow.xaml.cs:228`（Notify 订阅）
