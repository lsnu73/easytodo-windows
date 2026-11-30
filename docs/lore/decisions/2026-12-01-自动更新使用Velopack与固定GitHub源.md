# 自动更新使用 Velopack 与固定 GitHub 源

- 日期：2026-12-01
- 状态：已采纳
- 关联约束：暂无
- 关联坑点：暂无

## 背景

easyTodo 是 Windows WPF 桌面应用，此前只有空更新服务骨架，没有安装器、增量包或发布流程。需求要求在应用内检查、下载并重启更新，同时由 GitHub Actions 自动构建 Windows 安装包；用户明确不需要在设置中配置更新源。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| Velopack + GitHub Releases（最终采用） | 安装包、增量包、更新清单和客户端 API 一体；支持 WPF；可固定仓库地址 | 依赖 GitHub 网络；安装包需要单独配置签名 |
| MSIX + App Installer | Windows 原生打包与更新 | 签名与包身份约束更强；应用内更新界面控制较少 |
| WiX Burn + 自研更新器 | 安装流程可控 | 检查、下载、校验、回滚和重启都要自行实现 |
| GitHub Releases + 自研更新器 | 发布源简单 | 增量、校验、失败恢复和安装替换维护成本高 |

## 结论与理由

采用 Velopack，并在构建时把 GitHub 仓库地址写入 `AssemblyMetadata("RepositoryUrl")`。客户端只读取该元数据，不提供用户更新源设置，避免普通用户误填地址导致更新失败，也减少一份需要长期维护的配置。

GitHub Actions 在 Tag 推送时运行，但多个 Tag 同时存在时只构建语义版本最高的 Tag。这样一次推送多个 Tag 不会重复构建旧版本，安装包版本也与 Release 标签保持一致。

未来出现以下情况时应重新评估：GitHub Release 在国内网络长期不可用并需要镜像源；需要企业签名分发；或应用需要稳定版/测试版多通道更新。

## 相关功能代码

- 功能文档：[atlas/features/自动更新.md](../../atlas/features/自动更新.md)
- 核心文件：`src/easyTodo.App/Services/UpdateService.cs:214`（`GetOrCreateManager`）
- 发布入口：`.github/workflows/windows-release.yml:16`（`select-tag`）
