# 技术债与未决问题

最后校验：2026-11-18

| # | 问题 | 标记 | 影响 | 状态 |
|---|---|---|---|---|
| ?1 | TimeProvider 注入尚未强制（约定了但骨架期未接线） | ? | 单测时钟可控性 | 待接线 |
| ?2 | .NET 10 `dotnet new sln` 默认 slnx，已改用经典 sln，若工具链更新需留意 | ? | 构建工具 | 无碍 |

（开发中遇到的一切不确定/行不通/需决策，登记于此 + 对应功能文档「已知限制」，不阻塞推进）
| ?17 | 【已踩坑，已修复】`AddTodoSyncServer/Client` 内 `AddSingleton(optionsFactory)` 覆盖注册 SyncOptions 且工厂自引用（`sp=>sp.GetRequiredService<SyncOptions>()`）→ DI 无限递归，应用启动卡死、无窗口无日志（dotnet-stack 抓栈定位）；教训：扩展方法内部不要注册调用方传入的工厂所指向的类型 | 已修复（扩展只 AddHostedService 工厂） |

