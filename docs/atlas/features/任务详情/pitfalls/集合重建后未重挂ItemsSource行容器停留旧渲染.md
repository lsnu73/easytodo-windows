# 集合重建后未重挂 ItemsSource，行容器停留旧渲染（时间线完成态不更新）
- 影响范围：DetailSheet 时间线/步骤列表（凡「VM 重建集合 + 视图命令式挂 ItemsSource」组合都适用）
- 复现条件：①`ApplyMode`（开纸/DataContext 切换）用代码给 `TimelineList.ItemsSource` 赋值一次；②广播 → `RefreshCollections` 把 `TimelineNodes` 换成新集合实例；③视图只重画了派生物（rail 连线）没重挂 ItemsSource。

## 表象

在时间线纸张里点圆圈完成一个待办：任务详情字段、待办列表都立刻刷新，唯独时间线里该待办的圆圈/状态行停在「可执行」，不显示已完成——但 rail 连线的颜色是按**新**节点状态重画的（灰/青绿对了），行却是旧的。

## 根因

`DetailSheet.ApplyMode` 在开纸时命令式挂一次 `TimelineList.ItemsSource = Vm.TimelineNodes`；`OnVmPropertyChanged` 收到 `TimelineNodes`/`Steps` 属性变更后只调 `ApplyButtons + RebuildRail`——`RebuildRail` 读的是 `Vm.TimelineNodes`（新数据，所以连线颜色对），而行模板渲染的是 ItemsControl 里**旧集合**的旧 record（IsDone/StatusTone 全旧）。VM 侧 `RefreshCollections` 每次广播都 new 一个新集合实例，属性通知从未缺位，缺的是「把新集合接到 ItemsSource」这一步。

## 已采用的修复

`DetailSheet.OnVmPropertyChanged`（`src/easyTodo.App/Views/DetailSheet.xaml.cs`）在 `TimelineNodes`/`Steps` 变更分支里补挂 `TimelineList.ItemsSource = Vm.TimelineNodes` + `StepsList.ItemsSource = Vm.Steps`（并同步 `StepsListPanel` 可见性），随后照旧 `RebuildRail()`（Loaded 优先级延迟取容器，重挂后容器会在 Render 轮重新生成，Loaded 回调取到新行）。

## 复发防护

- **规则**：视图命令式挂 ItemsSource（而非 XAML Binding）时，VM 集合属性变更处理器里必须重挂或改用 `{Binding}`；新增「集合重建 + 命令式挂载」组合时检查这一点（map.md「任务变更广播链」易错点已记录）。
- **测试盲区提示**：这是纯视图层断链，Core 单测覆盖不到；实测口径「A 纸改、B 纸立刻变」的跨纸刷新场景要人工过一遍时间线/步骤列表。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/任务详情.md](../README.md)（行为规则「跨纸实时渲染」行）
- 触发位置：`src/easyTodo.App/Views/DetailSheet.xaml.cs:OnVmPropertyChanged`（OnVmPropertyChanged）/ `src/easyTodo.App/Views/DetailSheet.xaml.cs:ApplyMode`（ApplyMode）
