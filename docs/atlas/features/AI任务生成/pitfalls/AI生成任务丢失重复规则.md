# AI 生成任务丢失重复规则

- 影响范围：AI 拆解生成的所有任务；含“每天/每周/每月/每年/工作日/节假日”等重复词的输入
- 复现条件：输入含重复词，厂商返回的 `tasks` 中没有重复字段，或生成器未读取该字段

## 表象

输入“每周星期一早上9点锻炼”，只生成一个 12 月 7 日的待办，重复规则没有设置为每周。输入“每月1号完成建设银行任务中心每月任务”，只生成一个 1 月 1 日的待办，重复规则没有设置为每月。

## 根因

结构化输出 Schema 只有 `title / details / dueAt / steps`，没有重复字段；系统提示词也没有要求识别重复词；`CreateFromAiJsonAsync` 只写入标题、细节和截止时间，从不设置 `Recurrence`。AI 路径因此与本地降级路径不一致：本地降级会解析重复词并写回，AI 成功路径反而丢失。

## 已采用的修复

- Schema 新增 `recurrence`，提示词要求按重复词填写对应值（`src/easyTodo.App/Ai/PromptBuilder.cs`）。
- 新增 `AiRecurrencePolicy.Resolve`：模型值有效时优先，缺失或无法识别时回退本地重复词（`src/easyTodo.App/Ai/AiRecurrencePolicy.cs`）。
- `CreateFromAiJsonAsync` 在入库后写入 `Recurrence`（`src/easyTodo.App/Ai/AiTaskGenerator.cs`）。
- 同批补 `AiDueAtPolicy`：有日期无时刻的截止时间统一为 09:00。

## 复发防护

- 纯函数测试 `tests/easyTodo.Ai.Tests/AiRecurrencePolicyTests.cs` 覆盖模型值映射、缺失/非法值回退与显式 none。
- 集成测试 `Ai_response_without_recurrence_uses_local_word_and_default_nine` 覆盖“模型未返回重复字段”的真实请求链路。
- 规则：AI 管线新增字段必须同时更新结构化 Schema、系统提示词、`CreateFromAiJsonAsync` 与对应测试；模型字段缺失时必须有本地回退，不能只依赖提示词。
- 回归输入：「每周星期一早上9点锻炼」应生成每周重复；「每月1号完成建设银行任务中心每月任务」应生成每月重复且截止时间为 09:00。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/AI任务生成.md](../AI任务生成.md)
- 触发位置：`src/easyTodo.App/Ai/PromptBuilder.cs`、`src/easyTodo.App/Ai/AiTaskGenerator.cs`、`src/easyTodo.App/Ai/AiRecurrencePolicy.cs`
