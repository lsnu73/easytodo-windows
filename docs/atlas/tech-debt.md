# 技术债与未决问题

最后校验：2026-12-01

| # | 问题 | 标记 | 影响 | 状态 |
|---|---|---|---|---|
| TD-1 | TimeProvider 注入尚未在 UI 层强制 | ? | 单测时钟可控性 | ✅ 已接线：App 注册 TimeProvider 单例，TaskListViewModel/CanvasViewModel/DetailViewModel/MainWindow/ReminderScheduler/AiTaskGenerator/DesktopWidgetWindow 全部注入（诊断日志行仍用系统时钟） |
| TD-2 | .NET 10 `dotnet new sln` 默认 slnx，已改用经典 sln | ? | 构建工具 | 无碍 |
| TD-3 | 单实例保护未实现：应用可双开 | ? | 数据一致性 | ✅ 已实现：`Local\easyTodo-single-instance` 命名互斥体（App.OnStartup），双开提示并退出 |
| TD-4 | 分步任务与画布链共用 `ParentTaskId`，步骤被列表前置过滤隐藏 | ? | 业务流程语义 | ✅ 已拆分：`TaskKind`（Link/Step）字段，IsFront 只挡 Link；决策见 lore `decisions/2026-11-19-ParentTaskId拆分TaskKind.md` |
| TD-5 | 画布框选/缩放/平移/Delete 未做 | ? | 画布操作完整性 | ✅ 已落地：框选批量移动、滚轮缩放、Alt+左键平移、Delete 键移除，视口落 canvas-layout.json |
| TD-6 | 音效为程序合成近似 WAV，静音状态仅会话级 | ? | 体验一致性 | ✅ 已关闭（2026-11-27）：内部交互保持静音；只有待办提醒实际显示时播放系统提示音，空队列和重复提醒不发声 |
| TD-7 | 手写体使用 KaiTi 回退，未打包 Ma Shan Zheng 字体 | ? | 视觉 1:1 | ✅ 已关闭（2026-11-27）：用户决定不使用手写体，界面改 Microsoft YaHei UI 等常规字体 |
| TD-8 | 人工视觉验收仍依赖用户重启实例；WPF STA 已覆盖关键布局与交互，但不是全量视觉回归 | ? | 回归成本 | 接受：Core/AI/Sync/App 自动化测试与真实界面冒烟结合 |
| TD-9 | 【已踩坑，已修复】启动卡死双坑 → lore pitfalls（INV-003/INV-004） | 已修复 | — | 关闭 |
| TD-10 | SettingsWindow/SettingsView 完整设置窗已由资料卷内联编辑取代 | P3 | 死代码维护成本 + 与新表单漂移 | ✅ 已关闭（2026-11-27）：四个旧 XAML/代码文件已删除，SettingsViewModel 继续供资料卷使用 |
| TD-11 | Windows 安装包未配置代码签名证书 | ? | 首次运行 SmartScreen 提示与发布信任 | 待配置：Velopack 安装包与增量包已生成，GitHub Actions 尚未接入签名证书 |

（开发中遇到的一切不确定/行不通/需决策，登记于此 + 对应功能文档「已知限制」，不阻塞推进）
