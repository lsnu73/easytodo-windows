# 后台任务广播刷新界面集合触发跨线程异常

- 影响范围：详情纸步骤集合、列表与画布页身刷新；详情纸防抖保存或同步回拉期间触发
- 复现条件：在详情纸修改标题/备注/时间，500ms 防抖保存由 `Task.Run` 在后台线程执行；保存成功后 `TodoService` 在后台线程广播 `TasksChangedMessage`

## 表象

任务完成后弹出未观察任务异常，堆栈为：

```text
System.InvalidOperationException: 调用线程无法访问此对象，因为另一个线程拥有该对象。
 at System.Windows.Threading.Dispatcher.VerifyAccess()
 at System.Windows.FrameworkElement.get_DataContext()
 at easyTodo.App.Views.DetailSheet.get_Vm()
 at easyTodo.App.Views.DetailSheet.OnVmPropertyChanged(...)
 at easyTodo.App.ViewModels.DetailViewModel.set_Steps(...)
 at easyTodo.App.ViewModels.DetailViewModel.RefreshCollections()
 at easyTodo.App.ViewModels.DetailViewModel.<.ctor>b__5_0(... TasksChangedMessage ...)
 at easyTodo.Core.TodoService.PersistAsync(...)
```

## 根因

`TasksChangedMessage` 广播是同步的，发送线程就是刷新线程。列表、详情、画布的 ViewModel 在收件时直接修改 `ObservableCollection` 与绑定属性；当发送方位于后台线程（详情纸 `ScheduleSave` 的 `Task.Run`、同步回拉后的缓存刷新）时，集合变更事件会走到 WPF 元素（`DetailSheet` 读取 `DataContext`），在非 UI 线程触碰 `FrameworkElement` 即抛跨线程访问异常。同步回拉路径此前同样可能触发，只是详情纸防抖保存更容易稳定复现。

## 已采用的修复

- `TaskListViewModel`、`DetailViewModel`、`CanvasViewModel` 的 `TasksChangedMessage` 处理器统一先判断 `Application.Current?.Dispatcher`：已在 UI 线程或没有 Dispatcher（测试环境）时直接执行，否则 `BeginInvoke` 回 UI 线程再刷新；Dispatcher 已关闭时跳过。
- 桌面组件窗口原有 `Dispatcher.Invoke` 保持不变。
- 未观察的异常由全局异常处理补充写入通知中心（见 `docs/atlas/pitfalls/Kestrel绑定失败被未观察任务吞掉.md` 的同类防护）。

## 复发防护

- 新增 `TasksChangedMessage` 消费方时，必须假定发送方在任意线程：先切回 UI 线程，再修改集合或绑定属性；禁止直接在处理器里 `Clear/Add` 或写 UI 元素。
- 回归用例：`TaskListViewModelTests.Today_groups_past_due_active_task_into_overdue_collection` 覆盖列表刷新；详情纸与画布的跨线程刷新由 WPF 回归测试覆盖。
- 相关约束已写入 [atlas/architecture.md](../../../architecture.md) 的编码约定：后台任务广播的 UI 消费方必须 marshal 到 UI 线程。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/纸堆主界面/README.md](../README.md)、[atlas/features/画布视图/README.md](../../画布视图/README.md)
- 触发位置：`src/easyTodo.App/ViewModels/DetailViewModel.cs`（广播处理器）、`src/easyTodo.App/ViewModels/TaskListViewModel.cs`、`src/easyTodo.App/ViewModels/CanvasViewModel.cs`
