# 启动时纸堆各纸空白（无封面标题/波浪线），点击换到中央后才逐渐显示

- 影响范围：主窗七张纸的纸堆态封面；每次启动必现
- 复现条件：启动应用直接观察纸堆——非中央纸整面空白，点谁谁有字

## 表象

启动后纸堆侧纸只有纸壳底色：无「EASYTODO · 纸页 0X」、无标题（已删除/近7天/未定时…）、无页数、无波浪线。点击某纸换到中央后，该纸及其让位的纸开始出现封面文案。

## 根因

WPF **依赖属性赋予与当前相同的值不触发 PropertyChanged 回调**。`SheetView` 的 PreviewPanel/FullPanel 在 XAML 里默认 Collapsed，模式切换全靠 `IsCenter` 的 `OnIsCenterChanged → UpdateMode()`。`MainWindow.ApplyLayout:304` 对非中央纸赋 `IsCenter = false`——与 DP 默认值相同，回调不触发，`UpdateMode` 从未执行，两个面板双双保持 Collapsed → 空白纸壳。中央纸赋 true（有变化）才触发，所以「点过的纸」都有封面，未点过的全空白——切换行为正常掩盖了初始化缺失。

## 已采用的修复

`SheetView` 构造函数末尾显式调用一次 `UpdateMode()`（初始态按 IsCenter=false 走纸堆态，PreviewPanel 可见；标题/页数随后由 `UpdateHeaders → ApplyTexts` 填充）。

## 复发防护

- 经验：**依赖属性的初始化逻辑不能只挂在 PropertyChanged 回调上**——控件构造时显式调用一次模式/外观初始化；「赋默认同值不触发回调」是 WPF 固有行为，新增带模式切换 DP 的控件照此办理。
- 回归验证：启动应用直接看纸堆，侧纸应有「EASYTODO · 纸页 0X / 标题 / 页数 / 波浪线」。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/纸堆主界面/README.md](../README.md)
- 触发位置：`src/easyTodo.App/Views/SheetView.xaml.cs:56`（ctor 补 UpdateMode）、`src/easyTodo.App/MainWindow.xaml.cs:304`（同值赋值点）
