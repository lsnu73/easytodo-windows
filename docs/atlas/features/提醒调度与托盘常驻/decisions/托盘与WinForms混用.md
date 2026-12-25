# 托盘图标用 WinForms NotifyIcon 而非第三方包

- 状态：已采纳
- 关联坑点：[pitfalls/2026-11-18-WinForms混用与Toolkit包编译怪癖.md](../pitfalls/WinForms混用与Toolkit包编译怪癖.md)

## 背景

P0 验收要求托盘常驻（关主窗 ≠ 退出）。WPF 没有内置托盘 API，候选：Hardcodet.NotifyIcon.Wpf（第三方）、WinForms NotifyIcon（WindowsDesktop SDK 自带）、Shell_NotifyIcon P/Invoke 手写。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：WinForms NotifyIcon + `<UseWindowsForms>` | 零新依赖（SDK 自带）、API 成熟稳定 | 引入 WinForms 隐式 using 二义性（已用 csproj Using 补丁根治，见坑点） |
| B：Hardcodet.NotifyIcon.Wpf | 纯 WPF、XAML 友好 | 多一个第三方依赖；与"禁 UI 大包"纪律精神相悖 |
| C：P/Invoke Shell_NotifyIcon | 零依赖零混用 | ~100 行手写消息泵，维护成本高 |

## 结论与理由

采用 A。混用代价（隐式 using 被改写）一次性的用 csproj 补丁消化，后续新文件受 map.md 该条目提醒。**未来重估条件**：若托盘需要气球通知上下文菜单之外的复杂交互（如嵌入预览面板），评估 B；若项目放弃 WinForms（如 MAUI 迁移），重写 C。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/提醒调度与托盘常驻.md](../提醒调度与托盘常驻.md)
- 核心文件：`src/easyTodo.App/Services/TrayIconService.cs`
