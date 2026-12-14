# AI 生成任务的截止时间与重复规则归一

- 状态：已采纳
- 关联约束：无
- 关联坑点：[pitfalls/2026-12-04-AI生成任务丢失重复规则.md](../pitfalls/AI生成任务丢失重复规则.md)

## 背景

AI 拆解生成的待办有两个问题：输入“每周星期一早上9点锻炼”只生成单次任务，重复未设置为每周；输入“每月1号完成建设银行任务中心每月任务”只生成一次任务，重复未设置为每月。另有“只有日期、没有具体时刻”时截止时间落在零点或缺失的问题，用户要求默认早上 9 点。

模型输出不可完全依赖：结构化 Schema 未包含重复字段时模型不会返回；即使提示词要求，模型也可能遗漏。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A：只改系统提示词 | 改动最小 | 模型遗漏时没有兜底，重复规则仍会丢失 |
| B（最终采用）：提示词 + 代码归一 | 模型给出有效值时以模型为准；缺失时用本地重复词与日期兜底；日期无时刻统一 09:00 | 多任务输入共用同一份本地回退来源 |
| C：完全用本地解析覆盖模型 | 结果确定 | 一条输入拆出多条任务时会把重复规则误套到无关任务 |

## 结论与理由

采用 B：

- 结构化输出新增 `recurrence`，系统提示词要求按重复词填写 daily/weekly/monthly/yearly/workdays/holidays。
- `AiRecurrencePolicy` 优先采用模型有效值；模型没返回、返回空或无法识别时，回退 `NaturalTimeParser` 识别出的重复词。
- `AiDueAtPolicy` 在用户没有明确时刻时把截止时间统一为当日 09:00；模型没给日期而本地解析出日期时使用本地日期；两处都没有日期才保持 null。

未来若模型能稳定输出重复字段，并且用户需要同一条输入拆出的多条任务使用不同重复规则，应重新评估是否保留本地回退，或改为逐任务解析。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/AI任务生成.md](../README.md)
- 核心文件：`src/easyTodo.App/Ai/PromptBuilder.cs`（`recurrence` Schema）、`src/easyTodo.App/Ai/AiDueAtPolicy.cs`（`Normalize`）、`src/easyTodo.App/Ai/AiRecurrencePolicy.cs`（`Resolve`）、`src/easyTodo.App/Ai/AiTaskGenerator.cs`（写入重复规则）
