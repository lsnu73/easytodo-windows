# WPF 布局动画完成后残留致滚动偏移

- 影响范围：通知中心与后续 WPF 布局测试；实际界面中也可能出现滚动位置被重置
- 复现条件：完成信封高度或 `Canvas.Top` 动画后，动画仍以 `HoldEnd` 保留；随后创建或操作另一个 `ScrollViewer`

## 表象

通知取信/装回测试单独运行通过，但与 AI 设置滚动测试同进程连续运行时，后者的 `VerticalOffset` 从预期值变为 `0`。单独重跑 AI 测试又通过，表现为顺序相关的回归。

## 根因

WPF `DoubleAnimation` 默认 `FillBehavior.HoldEnd`。信封高度、位置和标题字号动画完成后，时钟仍持有属性并继续参与布局；卡片移出视觉树时，未读条的无限呼吸动画也没有显式停止。后续 `ScrollViewer` 的 `ScrollToEnd` 被残留布局时钟打断。

## 已采用的修复

- `NotificationEnvelope.AnimateDouble` 先把目标值写入基础属性，再使用 `FillBehavior.Stop`；带延迟的披露动画改为关键帧，在等待段保留当前值。
- `NotificationEnvelope.StopAnimations` 清除高度、位置、透明度、字号和变换动画；列表重建与控件卸载时调用。
- 信纸装回增加与动画时长一致的调度兜底，避免完成回调不触发时状态停在 `busy`。

## 复发防护

- `NotificationTests.Letter_window_animates_open_and_close` 覆盖独立信纸的完整抽出/装回。
- 同进程连续运行信纸动画测试与 `AiSettingsEditingTests.Adding_items_and_toggling_params_preserves_ai_page_scroll_offset`，确认后者滚动偏移保持。
- `dotnet test easyTodo.sln` 全量通过。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/通知中心.md](../README.md)
- 触发位置：`src/easyTodo.App/Views/NotificationEnvelope.cs`（`AnimateDouble`）、`src/easyTodo.App/Views/NotificationEnvelope.cs`（`StopAnimations`）、`src/easyTodo.App/Views/NotificationLetterWindow.cs`（`ClearAnimations`）
