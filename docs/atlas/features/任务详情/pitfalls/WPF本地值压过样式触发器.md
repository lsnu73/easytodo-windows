# 元素上的本地属性值静默压过 DataTrigger，已完成节点仍显示虚线

- 影响范围：时间线图道圆圈（`DetailSheet.xaml` 的 `NodeDot`）；所有「触发器改写依赖属性 + 元素上又写了同属性本地值」的 XAML
- 复现条件：同一依赖属性同时存在①元素本地值（XML 属性或代码赋值）②Style/DataTrigger 的 Setter，且期望触发器覆盖本地值

## 表象

时间线里已完成的节点仍显示灰色虚线圆环；`DataTrigger StatusTone=done` 里 `StrokeDashArray={x:Null}` 看似生效（描边颜色/粗细都变了），唯独虚线没有消失。数据与 `StatusTone` 均正确，属纯渲染问题。

## 根因

WPF 依赖属性优先级：**本地值 > Style Trigger/Setter > Style Setter > 模板值**。当时 `StrokeDashArray="3 4"` 写在 `<Ellipse>` 元素上，属于本地值；DataTrigger 的 `{x:Null}` 只是 Style 层的 Setter，优先级更低，因此永远无法覆盖它。颜色/粗细能变，是因为它们只在 Style 里设置，没有本地值竞争。

## 已采用的修复

- 把 `StrokeDashArray` 从 `<Ellipse>` 元素属性移到 `Ellipse.Style` 的默认 `<Setter>`，DataTrigger 才能用 `{x:Null}` 覆盖为实线。
- 同一轮还发现行级 `IndentMargin` 会推动圆圈列、使按边绘制的连线与圆心错位——最终版式弃用行缩进，圆圈位置只由 `DotMargin`（主干/副车道）决定。

## 复发防护

- [atlas 编码约定](../../../architecture.md)新增一条：Style/DataTrigger 会改写的依赖属性禁止再在元素上写本地值。
- `DetailSheet.xaml` 在 `NodeDot` 样式旁留了守卫注释，提醒不要把 `StrokeDashArray` 挪回元素属性。
- 以后遇到「触发器部分生效」时，先检查该属性是否存在本地值，而不是怀疑绑定或数据。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/任务详情.md](../README.md)
- 触发位置：`src/easyTodo.App/Views/DetailSheet.xaml:NodeDot`（NodeDot）、`src/easyTodo.App/Views/DetailSheet.xaml.cs:RebuildRail`（RebuildRail）
