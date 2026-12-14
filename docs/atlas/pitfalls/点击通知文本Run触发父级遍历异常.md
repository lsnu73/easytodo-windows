# 点击通知文本时 Run 不是 Visual，父级遍历抛异常

- 影响范围：通知中心的关闭判定、通知卡片按钮查找、纸面点击路由与任务编辑器点击判定；点击文本（`Run`）时触发
- 复现条件：通知中心打开时点击通知标题/摘要中的文本，事件 `OriginalSource` 是 `Run`（`ContentElement`），处理器沿父级向上遍历

## 表象

```
System.InvalidOperationException: “System.Windows.Documents.Run”不是 Visual 或 Visual3D。
 at System.Windows.Media.VisualTreeHelper.GetParent(DependencyObject reference)
 at easyTodo.App.MainWindow.IsDescendantOf(...)
 at easyTodo.App.MainWindow.OnGlobalPreviewMouseDownForNotification(...)
```

## 根因

WPF 的 `OriginalSource` 不保证是 `Visual`：`TextBlock.Inlines` 里的 `Run` 是 `ContentElement`。`VisualTreeHelper.GetParent` 只接受 `Visual`/`Visual3D`，对 `Run` 直接抛 `InvalidOperationException`。旧代码在多处（通知关闭判定、信封按钮查找、纸面点击路由、任务编辑器）默认 `OriginalSource` 一定是 `Visual`。

## 已采用的修复

新增 `MainWindow.ParentSafely`：节点是 `Visual`/`Visual3D` 时走 `VisualTreeHelper.GetParent`，否则走 `LogicalTreeHelper.GetParent`，并对 `InvalidOperationException` 兜底返回 `null`。通知关闭判定、`IsInWindowSubtree`、`ClickRoutesItself`、`NotificationEnvelope.FindButton` 与 `TaskComposerOverlay.IsDescendantOf` 全部改用该规则。

## 复发防护

- 任何接收 `OriginalSource`、`HitTestResult.VisualHit` 或事件 `Source` 的父级遍历，都必须先判断是否为 `Visual`/`Visual3D`，不得直接调用 `VisualTreeHelper.GetParent`。
- 回归入口：通知中心打开时点击信封标题、逾期摘要（含 `Underline`/`Run`）、信封按钮与空白区域；不得再弹系统错误通知。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/通知中心.md](../features/通知中心/README.md)、[atlas/features/纸堆主界面/README.md](../features/纸堆主界面/README.md)
- 触发位置：`src/easyTodo.App/MainWindow.xaml.cs`（`OnGlobalPreviewMouseDownForNotification`）、（`ParentSafely`）、`src/easyTodo.App/Views/NotificationEnvelope.cs`（`FindButton`）
