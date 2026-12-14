# 开机自启动使用当前用户 Run 键

- 状态：已采纳
- 关联约束：无
- 关联坑点：无

## 背景

应用需要支持用户登录 Windows 后自动启动。当前安装方式为当前用户安装，应用不需要管理员权限；托盘常驻与提醒调度都依赖进程在登录后运行。需要选择一种可撤销、对用户透明、不引入额外部署复杂度的自启动方式。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `easyTodo` 值 | 不需要管理员权限；设置开关可直接增删；会出现在 Windows「启动应用」列表中 | 用户可在系统中单独禁用；无法以提升权限启动 |
| B：在启动文件夹放快捷方式 | 同样不需要管理员权限 | 需要管理快捷方式文件与目标路径，更新后路径处理更繁琐 |
| C：注册计划任务 | 可配置触发条件与提升权限 | 需要额外权限与计划任务管理，当前没有提升启动需求 |
| D：注册 Windows 服务 | 可在登录前启动 | 与桌面应用交互模型不符，需要服务与用户进程通信 |

## 结论与理由

采用方案 A。开机自启动只是让用户在登录后看到托盘应用，不需要提升权限或开机前启动；当前用户 Run 键最简单，设置页开关可直接写入或删除，应用启动时按 `AutoStartEnabled` 对账一次，程序路径变化后仍指向当前安装位置。Windows「启动应用」中的禁用状态由系统管理，应用不强行覆盖。

未来出现以下情况时重新评估：应用需要以管理员权限启动；需要为所有用户安装并在登录前运行；或 Windows 对 Run 键自启动增加新的限制。届时优先改用计划任务或安装器提供的启动项能力。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/设置资料卷.md](../README.md)、[atlas/system-resources.md](../../../system-resources.md)
- 核心文件：`src/easyTodo.App/Services/AutoStartService.cs`（`Apply`）、`src/easyTodo.App/App.xaml.cs`（启动对账）、`src/easyTodo.App/ViewModels/SettingsViewModel.cs`（`SaveAutoStart`）
