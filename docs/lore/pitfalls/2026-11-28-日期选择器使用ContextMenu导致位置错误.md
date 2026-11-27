# 添加代办的日期选择器显示在屏幕左上角

- 首次出现：2026-11-28
- 影响范围：添加代办输入区的时间字段
- 复现条件：时间选择器挂在按钮的 `ContextMenu` 中，点击时间区域打开菜单。

## 表象

日期选择框没有显示在时间字段下方，而是出现在屏幕左上角；任务详情中的同类时间弹层位置正常。

## 根因

添加代办输入区使用了 `Button.ContextMenu`。`ContextMenu` 的默认定位不等同于字段弹层，按钮位于 `WrapPanel` 内时没有提供可靠的锚点与偏移，菜单落到了屏幕坐标原点。任务详情使用的是 `Popup`，显式绑定 `PlacementTarget` 并设置 `Placement=Bottom`。

## 已采用的修复

时间选择器改为 `Popup`，绑定 `TimeValueText`，设置 `Placement=Bottom` 与 `VerticalOffset=6`，使弹层稳定显示在时间字段下方。按钮只负责打开 Popup，不再承载 ContextMenu。

## 复发防护

`TaskComposerTests` 与 `TaskComposerIntegrationTests` 断言时间字段没有文本输入框，并检查 `TimePickerPopup.Placement` 为 `Bottom`、`VerticalOffset` 为 6。新增类似字段弹层时不得改用未指定锚点的 ContextMenu。

## 相关功能代码

- 功能文档：[atlas/features/添加代办.md](../../atlas/features/添加代办.md)
- 触发位置：`src/easyTodo.App/Views/TaskComposerOverlay.xaml:116`
