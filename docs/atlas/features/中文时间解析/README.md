# 中文时间解析

- 最后校验：2026-12-13
- 状态：已上线

## 1. 业务需求

- 使用角色：用中文口语记待办的用户。
- 使用场景：中央添加待办输入区输入「明天下午3点开会 提前5分钟」，实时识别时间词、提醒词、重复词。
- 解决的问题：让用户不必点日期选择器；若词既进字段又留在标题里，标题会重复且时间字段与预期不符。
- 成功标准：时间进入任务字段、词从标题剔除；输入区上方显示解析结果，输入框内命中词分色高亮。

## 2. 入口与调用链

- 入口：`NaturalTimeParser.Parse(文本, now)`（纯函数）→ `TimeRules` 规则表（相对日 / 下周X / 周末 / 周X / 绝对日期 / 时刻 / 重复词 / 提醒词）。
- 调用链：`NaturalTimeParser.Parse` → `NaturalTimeResult`（`Time`/`HasExplicitTime`/`MatchedText`/`Status`/`CleanedText`/`Reminder`/`Recurrence`/`Tokens`）→ 视图按状态填充或打开日期选择器。
- 关键分支：有明确时刻 → 直接写截止时间；只有日期（`HasExplicitTime=false`）→ 添加前打开日期选择器补全时分；`PastTime` → UI 确认「是否设为下周同时刻」，不静默丢弃。
- 关键数据转换点：`ReminderHint.ToRule` / `RecurrenceHint.ToRule`（`src/easyTodo.Core/TimeParsing/NaturalTimeResult.cs`）统一映射到任务字段——中央输入区、画布 `CreateAsync`、AI 本地降级共用，禁止再各写 switch。
- 高亮链：`NaturalTextSegments.Build(原文, Tokens)`（`src/easyTodo.Core/TimeParsing/NaturalTokenSpan.cs`，纯函数）消解「每周」+「周三」重叠，输出命中段与普通文本段；`PlainText` 得到去掉命中词的标题。

- 代码锚点：`src/easyTodo.Core/TimeParsing/NaturalTimeParser.cs:NaturalTimeParser.Parse`、`src/easyTodo.Core/TimeParsing/TimeRules.cs:TimeRules`、`src/easyTodo.Core/TimeParsing/NaturalTimeResult.cs:NaturalTimeResult`、`src/easyTodo.Core/TimeParsing/NaturalTokenSpan.cs:NaturalTokenSpan`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.Core/TimeParsing/NaturalTimeParser.cs` | 解析主纯函数 | `NaturalTimeParser.Parse` | 新增 dateOnlyTime 重载；记录原始下标输出 `Tokens` |
| `src/easyTodo.Core/TimeParsing/TimeRules.cs` | 规则表 | `TimeRules` | 正则 + 语义动作 |
| `src/easyTodo.Core/TimeParsing/NaturalTimeResult.cs` | 结果模型 | `NaturalTimeResult`、`ReminderHint`、`RecurrenceHint` | 含 `HasExplicitTime`、`Tokens` 与映射 |
| `src/easyTodo.Core/TimeParsing/NaturalTokenSpan.cs` | 命中词位置 | `NaturalTokenSpan`、`NaturalTokenKind`、NaturalTextSegments | 相邻同类合并、重叠消解 |
| `tests/easyTodo.Core.Tests/NaturalTimeParserTests.cs` | 回归 | `NaturalTimeParserTests` | 135 条用例 |
| `tests/easyTodo.Core.Tests/NaturalTokenSpanTests.cs` | 回归 | NaturalTokenSpanTests | 位置、合并、分离、重叠与纯文本标题 |

## 4. 数据流 / 关键流程

1. 输入文本与当前时刻进入 `Parse`，规则表按优先级命中相对日、周几、绝对日期、时刻、重复词、提醒词。
2. 命中结果汇总成 `NaturalTimeResult`：`CleanedText` 是去掉命中词的标题，`Time` 是解析出的时间，`Tokens` 记录每个命中词在**原始输入**中的起止与类别。
3. 视图据 `Status` 决定填充、确认还是回退日期选择器；据 `HasExplicitTime` 决定是否补全时分。
4. `NaturalTextSegments.Build` 按「起点更早、长度更长」优先消解重叠，保证同一段文字只落一个高亮框。

`Status` 取值（6.3 产品规则）：`Parsed` 正常填充；`PastTime` 弹确认；`NotRecognized` 不填充并回退手动选择；`Ambiguous` 为预留值，规则引擎当前未使用。

边界口径：裸「8点」取今天起下一个到来的 8:00；「中午」单独出现即 12:00；绝对日期已过 → 明年；「下周X」按「本周一 + 7 天 + X」，「这周末」与「周末」等价。

## 5. 对外接口

- 纯函数接口：`NaturalTimeParser.Parse`、`NaturalTextSegments.Build`、`ReminderHint.ToRule`、`RecurrenceHint.ToRule`。
- 事件 / 定时 / 网络：无。

## 6. 配置与依赖

- 空 —— 纯规则引擎，不读配置、不访问网络、无三方依赖。

## 7. 已知限制与注意事项

- 用例覆盖已实现规则；遇到遗漏词语时补规则并加用例。
- 「早上/上午/晚上」单独出现保持现状，不识别也不剥离；仅「中午」有固定语义。
- `Tokens` 只记录解析命中的词，不覆盖未识别的口语表达，因此高亮与预览芯片一致、不会多画。
- `PastTime` 状态的 UI 确认交互落在纸堆主界面，见 [纸堆主界面](../纸堆主界面/README.md)。

## 8. 业务规则

- 空 —— 本功能暂无专属硬约束。

## 9. 设计理由

- 空 —— 本功能暂无专属决策记录（自研规则引擎的路线选择记录在项目开发文档 17.1）。

## 10. 已知坑点

- [输入框高亮层被模板背景遮挡且字符矩形为零宽](../../pitfalls/输入框高亮层被模板背景遮挡且字符矩形为零宽.md) —— 高亮靠 `Tokens` 位置绘制，模板背景与零宽字符矩形会让高亮整个消失。
