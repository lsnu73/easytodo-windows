# 图道一条线都画不出来：外层叠放 Grid 没有列定义，取父级 ColumnDefinitions[0] 越界炸掉画线回调

- 影响范围：详情纸时间线图道绘制，线路驱动版式下整层轨道线与圆圈连线消失
- 复现条件：时间线进入 DAG 平铺视图（多车道），视图层按父级列定义算轨道线坐标

## 表象

线路驱动迁移后圆圈正确分列（`RailColumn` / `DotMargin` 绑定生效），但**轨道线一条都没画**——无崩溃、无纸条，静默丢整层图形。`widget.log` 里有 `CRASH(UI)`：`ArgumentOutOfRangeException: 索引超出了集合的边界`。

## 根因

两处叠加，第一因是 XAML 结构误读，第二因是异常被保活吞掉：

1. **XAML 结构误读**：`GraphCard` 的外层 Grid 是「RailCanvas + ItemsControl 叠放」结构，**没有 `<Grid.ColumnDefinitions>`**；70px 列宽定义在**每一行自己的模板 Grid** 里（每行一份）。`((Grid)RailCanvas.Parent).ColumnDefinitions[0]` 取到的是外层 Grid 的空集合 → 越界。
2. **异常被全局 handler 保活吞掉**：`DispatcherUnhandledException → Handled=true` 只落盘 widget.log——Loaded 回调在画第一笔前炸掉，UI 照常显示，只丢图形不报错。

附带事实：`ColumnDefinition` 不是 FrameworkElement，`x:Name` **不生成代码字段**（WPF NameScope 只登记 FrameworkElement/FrameworkContentElement）——就算父级真有列定义也不能 x:Name 直调。

## 已采用的修复

列宽改走**绑定**：VM 新增 DetailViewModel.RailGridWidth（`ApplyRailLayout` 按车道数算 `18 + (lanes-1)×36 + 18`，失败复位 70），行模板 `<ColumnDefinition Width="{Binding DataContext.RailGridWidth, RelativeSource=...AncestorType=ItemsControl}" />` 每行各自生效；视图层只调 `RailCanvas.Width`，不再碰任何列定义。

## 复发防护

- 改 WPF 模板相关布局前，先确认目标元素**真实父级链**（列定义在 ItemTemplate 内 = 每行一份，不存在「全局一份列定义」可代码直调）。
- 「UI 正常但某层图形静默缺失」优先查 widget.log 的 `CRASH(UI)`——保活 handler 意味着视觉残缺可能就是异常现场。
- 每行模板内的属性要联动变更时，绑定 VM 属性是唯一正道（列定义/RowDefinition 等 DP 支持绑定，只是不支持 x:Name 字段）。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[../README.md](../README.md)
- 核心文件：`src/easyTodo.App/ViewModels/DetailViewModel.cs:RailGridWidth`、`src/easyTodo.App/ViewModels/DetailViewModel.cs:ApplyRailLayout`、`src/easyTodo.App/Views/DetailSheet.xaml:RailCanvas`
