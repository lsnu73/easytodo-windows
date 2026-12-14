# 同步重建后对未 Loaded 元素做 TransformToVisual 直接崩溃（记下飞纸条退出）
- 影响范围：任何「数据广播同步重建控件树 → 紧接着对新树元素做坐标计算/动画」的链路——记下越界飞纸条（任务7）首当其冲；同类写路径（完成/删除/编辑）后的坐标类动画都在射程内
- 复现条件：今天纸记一条「明天××」→ VisibleOnCurrentPaper=false → TaskAddedOutOfRange → FlyStripToSheet；软件直接退出（无全局处理器时）或异常被吞、动画流产（有全局处理器时）

## 表象

1. 无全局异常处理器时：点「记下」后进程直接退出（用户实测「程序会退出」）。
2. 加了全局处理器（App CRASH 落盘 + Handled 保活）后：软件不退了，但**飞纸条动画不播**——异常在 `FlyStripToSheet` 里抛出被吞，纸条还没建就流产。

widget.log 实锤（2026-11-21，用户采集）：

```
fly-strip: target=Tomorrow sheet=True sheetLoaded=True anim=True boxNull=False boxLoaded=False
CRASH(UI) InvalidOperationException: 指定的 Visual 和此 Visual 不共享共同的上级，因此这两个 Visual 之间没有有效的转换。
```

## 根因

`TodoService.PersistAsync` → `WeakReferenceMessenger.Send(TasksChangedMessage)` 是**同步**广播：VM Refresh → `ListRefreshed` → 主窗 `Dispatcher.Invoke(RefreshAllSheets)` 在 `AddAsync` 的调用栈内就完成了列表页身重建。重建把建任务栏整个换成新实例（`_addInputBox` 重新赋值），而新元素要等一轮 dispatcher（Loaded 优先级）才真正挂入呈现源。`AddFromInputAsync` 尾部再触发 `FlyStripToSheet` 时，`_addInputBox.TransformToVisual(this)` 走可视树上溯找不到共同祖先——`boxLoaded=False` 就是证据。两处协同把人带偏：目标纸 `sheetLoaded=True` 让人以为「都在树里」，唯独刚重建的输入框不在。

## 已采用的修复

`src/easyTodo.App/MainWindow.xaml.cs`：

1. `FlyStripToSheet`只出撤销纸条并判断动画开关，然后 `Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FlyStripRun(...))`——Loaded 优先级排在 Loaded 事件之后、Render 之后，届时新输入框已完成 Loaded、布局已渲染，坐标可信。
2. 动画本体拆成 `FlyStripRun`，入口判 `sheet.IsLoaded && _addInputBox.IsLoaded`，整段坐标计算+挂动画包 try/catch：失败只丢动画（记 widget.log），撤销纸条已先行出示。

## 复发防护

- architecture 编码约定新增条目（2026-11-21）：对刚被同步重建、尚未完成 Loaded 的元素禁做坐标计算；坐标动画延迟 `DispatcherPriority.Loaded` 并判 `IsLoaded`。
- 判别口诀：**「广播 → 重建 → 立刻用新元素算坐标」三连，中间必须隔一轮 dispatcher**；`TransformToVisual` 抛「不共享共同的上级」时先查参与元素的 `IsLoaded`，别只查目标元素。
- 排查路径：App 全局异常日志（CRASH(UI) 堆栈直指行号）+ 关键链路 WidgetLog 面包屑（本次定位仅用了一轮用户实测，无需断点）。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/纸堆主界面/README.md](../README.md)（记下越界飞纸条调用链）
- 触发位置：`src/easyTodo.App/MainWindow.xaml.cs:FlyStripToSheet`（FlyStripToSheet 延迟派发）、`src/easyTodo.App/MainWindow.xaml.cs:FlyStripRun`（FlyStripRun）；根因链 `src/easyTodo.Core/TodoService.cs` PersistAsync 同步广播
