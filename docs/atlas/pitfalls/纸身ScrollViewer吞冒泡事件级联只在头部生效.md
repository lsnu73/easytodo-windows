# 级联关闭只有点纸张头部生效，点纸身毫无反应

- 影响范围：纸堆主界面全部级联关闭兜底（中央纸 / 当日纸 / 时间线纸 / 画布背纸）
- 复现条件：纸面级联兜底挂在冒泡 `MouseLeftButtonDown` 上 + 点击落在纸身（ScrollViewer 区域）而非头部

## 表象

- 「未定时 → 时间线 → 任务详情」三纸态：点未定时纸身，时间线与详情不收回；点时间线纸身，详情不收回；**只有点纸张标题栏才触发级联**。
- 断点实测：`sv.MouseLeftButtonDown` 的注册行只在程序启动时命中一次，之后任何点击都不进处理器；`OnItemClick`（任务行）与头部兜底正常命中。
- 同一批修复还出现过第二症状：点任务行打开详情后，详情在同一帧被收回——子处理器开纸后未 `e.Handled`，事件继续路由到父级「空白点击收详情」兜底。

## 根因

1. **纸身是 ScrollViewer**（列表/时间线页身），它在内部把 `MouseLeftButtonDown` 标记为已处理（焦点/滚动语义），冒泡路由到此为止——挂在纸张控件上的冒泡处理器永远收不到纸身点击。头部在 ScrollViewer 之外，所以「只有头部好使」。ButtonBase/TextBoxBase 同样吞冒泡鼠标事件。
2. **e.Handled 缺失的冒泡陷阱**：子控件处理器打开新纸后不设 `e.Handled`，同一路由继续走到父级兜底，把刚开的纸当「空白点击」收回。

## 已采用的修复

- 三处级联兜底全部改挂**隧道事件** `PreviewMouseLeftButtonDown`（隧道从根向下，先于任何子控件吞事件到达纸张）：`src/easyTodo.App/MainWindow.xaml.cs`（当日纸）、（中央纸）、`/`（时间线/画布背纸 → `OnChainPaperFocusClick `）。
- 新增 `ClickRoutesItself`（`src/easyTodo.App/MainWindow.xaml.cs`）来源过滤：沿可视树从 `e.OriginalSource` 向上走，命中 ButtonBase/TextBoxBase/ScrollBar/ListBoxItem、Tag 为任务 VM/DateTime/画布卡片 VM/Guid/(Guid,Guid)、DataContext 为时间线节点/任务 VM、或画布卡片/连线层时跳过级联，交给控件自身路由——保住「点任务行开详情」「点日期格换纸」「点节点抽详情」。
- 开纸/切换类子处理器补 `e.Handled=true`：OnItemClick、OnToggleClick、OnCalDayClick、DetailSheet.OnStepClick/OnTimelineNodeClick、ChainCanvasSheet 卡片/连线事件。
- 隧道兜底处理器自身**不设** `e.Handled`（否则子控件收不到点击）。

## 复发防护

- 约束 INV-010（[invariants.md](../invariants.md)）：容器级空白点击兜底必须隧道 + 来源过滤。
- atlas `architecture.md` 编码约定同步一条；通用做法沉淀为 [atlas/playbook/WPF容器级点击兜底用隧道事件与来源过滤.md](../playbook/WPF容器级点击兜底用隧道事件与来源过滤.md)。
- 新增交互子元素类型时须同步 `ClickRoutesItself` 的识别规则，否则其点击会被级联误收。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/纸堆主界面/README.md](../features/纸堆主界面/README.md)、[atlas/features/日历视图.md](../features/日历视图/README.md)、[atlas/features/任务详情.md](../features/任务详情/README.md)
- 触发位置：`src/easyTodo.App/MainWindow.xaml.cs//`（注册）、`src/easyTodo.App/MainWindow.xaml.cs:OnChainPaperFocusClick`（OnChainPaperFocusClick）、`src/easyTodo.App/MainWindow.xaml.cs:ClickRoutesItself`（ClickRoutesItself）
- 语义定案：[decisions/2026-11-19-级联关闭与空日期不抽纸.md](../decisions/级联关闭与空日期不抽纸.md)
