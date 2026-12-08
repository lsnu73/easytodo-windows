# TextBlock 纯文本摘要被误判为高亮标题

- 首次出现：2026-12-08
- 影响范围：通知信封展开/压缩时的摘要字号动画；所有非逾期类型通知
- 复现条件：给 `NotificationEnvelope` 的摘要 `TextBlock` 设置 `Text` 后，用 `Inlines.Count > 0` 判断它是否是“带高亮 Run 的待办标题”，再展开任意普通通知

## 表象

`Envelopes_use_distinct_colors_for_notification_kinds` 断言普通通知摘要字号为 13，实际拿到 23；展开普通通知后摘要被放大成待办标题的字号。

## 根因

WPF 的 `TextBlock.Text` setter 内部会创建一个 `Run` 放入 `Inlines`。因此即使代码只设置了纯文本 `Text`，`_summary.Inlines.Count > 0` 也始终为真。`SetExpanded` 用这个条件决定是否播放标题字号动画，结果所有摘要都被当成高亮标题。

## 已采用的修复

`NotificationEnvelope.SetExpanded` 改为按通知类型判断：`Notification is { } current && UsesTaskTitleHighlight(current.Kind)` 才播放字号动画；纯文本摘要不再依赖 `Inlines` 状态。`StopAnimations` 同时清除摘要的 `FontSize` 动画，避免重建后残留。

## 复发防护

`tests/easyTodo.App.Tests/NotificationTests.cs` 中的 `Envelopes_use_distinct_colors_for_notification_kinds` 断言普通摘要保持 13、待办标题展开为 23；`Envelope_head_time...` 断言逾期标题使用 `TaskTitleHighlightBrush` 与标题字号。新增通知类型时，如果需要标题高亮，必须把它加入 `UsesTaskTitleHighlight`，不要用 `Inlines.Count` 推断。

## 相关功能代码

- 功能文档：[atlas/features/通知中心.md](../../atlas/features/通知中心.md)
- 触发位置：`src/easyTodo.App/Views/NotificationEnvelope.cs` 的 `SetNotification` / `SetExpanded` / `StopAnimations`
