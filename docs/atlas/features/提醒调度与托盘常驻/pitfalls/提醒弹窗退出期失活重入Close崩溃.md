# 提醒弹窗退出期崩溃：关闭中收到失活消息重入 Close

- 影响范围：ReminderPopupWindow；任何「Deactivated → Close()」式自动收窗
- 复现条件：提醒弹窗开着时退出应用（主窗 shutdown 逐个关窗）

## 表象

- 退出时进程抛未处理 `InvalidOperationException: 在窗口关闭期间，无法…Show/ShowDialog/Close…`，栈顶 `Window.VerifyNotClosing` ← `InternalClose` ← `ReminderPopupWindow.OnDeactivated`。
- 平时失焦收窗正常，只在退出路径炸，易被当成「偶发闪退」。

## 根因

1. WPF 关窗过程中仍会派发 `WM_ACTIVATE`（失活）消息；`Deactivated` 处理器无条件 `Close()` → 窗口已 `_isClosing` → `VerifyNotClosing` 抛异常。
2. 叠加重复订阅：XAML `Deactivated="OnDeactivated"` 之外 ctor 又 `Deactivated += (_, _) => Close()`，同一次失活两个处理器先后 Close，放大重入面。

## 已采用的修复

- `ReminderPopupWindow`（`src/easyTodo.App/Views/ReminderPopupWindow.xaml.cs`）：加 `_closing` 字段，`Closing` 事件置位；`OnDeactivated` 仅 `if (!_closing) Close();`；删除 ctor 的重复 lambda 订阅（失活收窗只留 XAML 一处）。

## 复发防护

- 「失焦/失活自动 Close」的窗口一律带关闭中守卫；事件订阅只留一处（XAML 或 ctor，不双挂）。
- 同类自动收窗（弹层/浮窗）新增时照此办理；退出路径的崩溃先看栈里有没有 `VerifyNotClosing` + 事件处理器重入。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/提醒调度与托盘常驻.md](../提醒调度与托盘常驻.md)
- 触发位置：`src/easyTodo.App/Views/ReminderPopupWindow.xaml.cs`（OnDeactivated / ctor）
