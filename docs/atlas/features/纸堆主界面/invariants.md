# 不可违反的硬约束

<!-- 落点：功能专属约束 → features/<功能>/invariants.md；跨功能约束 → 顶层 invariants.md。INV 编号全局唯一、只增不复用，下沉到功能目录时不重排。 -->

> 一条约束写成一行带唯一编号的断言，必须附「违反代价」与「在哪里被强制」。
> 没有代码强制点的，条目末尾标「⚠️ 此条暂无代码强制，属口头约定」。

- **INV-010** 容器级「空白点击」兜底（纸面级联关闭等）必须挂隧道事件 `PreviewMouseLeftButtonDown` 并按点击源过滤交互子元素；子控件打开新纸/新 UI 的处理器必须 `e.Handled=true`，隧道兜底自身不得设 Handled。
  - 违反代价：纸身 ScrollViewer/ButtonBase/TextBoxBase 吞掉冒泡 MouseLeftButtonDown，兜底只剩头部生效（四轮修复才定位）；或子控件刚开的纸被父级兜底在同一帧收回（已实际发生，见 [pitfalls/2026-11-19-纸身ScrollViewer吞冒泡事件级联只在头部生效.md](../../../lore/pitfalls/2026-11-19-纸身ScrollViewer吞冒泡事件级联只在头部生效.md)）。
  - 强制点：`src/easyTodo.App/MainWindow.xaml.cs` 构造函数三处隧道注册（:210/:222/:238）+ `ClickRoutesItself`（:976）来源过滤；新增交互子元素类型须同步其识别规则。
  - ⚠️ 事件挂法无编译期强制，属约定；通用做法见 [atlas/playbook/WPF容器级点击兜底用隧道事件与来源过滤.md](../../playbook/WPF容器级点击兜底用隧道事件与来源过滤.md)。
  - 代码索引：见 [atlas/features/纸堆主界面/README.md](./README.md)
