# 自动更新

- 最后校验：2026-12-13
- 状态：已上线

## 1. 业务需求

安装版用户在「关于」资料卷检查、下载并应用更新；应用启动后每天最多自动检查一次。更新源固定为构建时注入的 GitHub 仓库，不提供用户配置。GitHub Actions 在推送版本 Tag 后构建 Windows 安装包、便携包与增量包并发布到 Release；同时推送多个 Tag 时只构建语义版本最高者。

关于页不另起状态文字，由右侧按钮直接说明状态与下一步：

| 状态 | 按钮文字 | 可点击 |
|---|---|---|
| 空闲 | 检查更新 | 是 |
| 正在检查 | 正在检查更新 | 否 |
| 已是最新 | 当前已是最新版本（3 秒后回落） | 是 |
| 有新版本 | 更新 vX.Y.Z | 是 |
| 下载中 | 下载中 N% / 正在下载 | 否 |
| 已下载 | 点击安装 | 是，确认后重启 |
| 失败 | 检查失败，重试 | 是 |
| 非安装版 | 当前不是安装版 | 否 |

悬浮提示显示 `UpdateService.Status` 的详细说明与错误信息。

## 2. 入口与调用链

- 启动：`src/easyTodo.App/Program.cs:Main` 先执行 `VelopackWiring.Create().Run()`，再创建 WPF `App`，保证安装/更新/卸载钩子先于普通启动。
- 自动检查：`src/easyTodo.App/App.xaml.cs:OnStartup` 调 `UpdateService.CheckForUpdatesOnStartupAsync`；`UpdateCheckPolicy.ShouldCheck` 依据 `AutoCheckUpdates`、`LastUpdateCheckAt` 与 24 小时间隔决定。
- 手动入口：`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:BuildAboutBody` 在版本行右侧放操作按钮，文字由 `UpdateActionText.Describe` 生成；点击按 `ActionState` 分派（已下载→确认后 `ApplyAndRestart`；有新版本→`DownloadAsync`；其余→`CheckForUpdatesAsync`）。
- 检查：`src/easyTodo.App/Services/UpdateService.cs:CheckForUpdatesAsync` 经 `GetOrCreateManager` 取 `UpdateInfo` 并记录检查时间；置 `_checkedOnce` 后无更新时从「空闲」转「已是最新」。
- 并发：`UpdateService._gate`（`SemaphoreSlim(1,1)`）保证检查与下载互斥，`WaitAsync(0)` 失败即返回，`finally` 必须释放；`IsBusy` 期间按钮禁用。
- 下载与应用：`src/easyTodo.App/Services/UpdateService.cs:DownloadAsync` 通过进度回调更新按钮百分比；`ApplyAndRestart` 应用并重启；已下载未应用的更新在下次检查时重新识别。
- 状态推导：`src/easyTodo.App/Services/UpdateService.cs:ActionState` 按 `IsBusy`/`IsDownloaded`/`HasUpdate`/`HasFailed`/`IsNotInstalled`/`_checkedOnce` 顺序推导；`AvailableVersion` 供「更新 vX.Y.Z」文案。
- 发布：`.github/workflows/windows-release.yml` 的 `select-tag` 调 `scripts/select_latest_tag.py` 取最高语义版本 Tag，仅当前 Tag 等于最高 Tag 时构建；构建前校验源码 `<Version>` 与 Tag 一致。
- 版本脚本：`scripts/release-version.mjs` 更新 `src/easyTodo.App/easyTodo.App.csproj` 的 `<Version>`；`--commit` 提交并默认建 `vX.Y.Z` Tag；`--check` 校验一致性；`--major/-M`、`--minor/-m`、`--patch/-p` 累加，预发布版本不允许累加。
- 本地打包：`scripts/package-windows.mjs` 执行 `dotnet tool restore`、dotnet publish 与本地 `vpk pack`，产物写入 `.artifacts/releases/`，只生成完整包与便携包。

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Program.cs` | WPF 入口 | `Main` | 先执行 Velopack 启动钩子 |
| `src/easyTodo.App/Update/VelopackWiring.cs` | Velopack 启动配置 | `VelopackWiring` | 关闭启动时自动应用，统一由关于页操作 |
| `src/easyTodo.App/Services/UpdateService.cs` | 更新服务 | `CheckForUpdatesAsync`、`ActionState` | 检查/下载/应用、状态与进度、互斥 |
| `src/easyTodo.Core/Updates/UpdateActionText.cs` | 按钮文案纯函数 | `UpdateActionText.Describe` | 八态映射 |
| `src/easyTodo.Core/Updates/UpdateSourceResolver.cs` | 更新源校验 | `UpdateSourceResolver` | 只接受构建注入的 GitHub 仓库 |
| `src/easyTodo.Core/Updates/UpdateCheckPolicy.cs` | 自动检查策略 | `UpdateCheckPolicy.ShouldCheck` | 24 小时间隔 |
| `src/easyTodo.App/Services/SettingsStore.cs` | 设置持久化 | `AutoCheckUpdates` | 含 `LastUpdateCheckAt` |
| `src/easyTodo.App/Views/SettingsDocumentsOverlay.cs` | 关于页入口 | `BuildAboutBody` | 版本行按钮、3 秒回落定时器 |
| `.github/workflows/windows-release.yml` | 发布流程 | `select-tag` | Tag 选择、一致性校验、打包上传 |
| `scripts/release-version.mjs` | 版本脚本 | `release-version` | 版本更新、Tag、一致性检查 |
| `scripts/package-windows.mjs` | 本地打包 | `package-windows` | 发布并生成安装包 |
| `scripts/select_latest_tag.py` | Tag 选择 | `select_latest_tag` | 最高语义版本 |
| `tests/easyTodo.Core.Tests/Updates` | 策略测试 | — | 更新源与自动检查间隔 |

## 4. 数据流 / 关键流程

1. Actions 收到 Tag 推送，解析全部 Tag 选最高语义版本；仅最高 Tag 的运行进入构建。
2. 构建前跑 Core 纯函数测试、Tag 选择测试、版本脚本测试与版本一致性检查，然后发布 `win-x64` 自包含应用。
3. 存在旧 Release 时下载旧更新包作增量基包；`vpk pack` 生成完整包、增量包、安装包、便携包与 releases.win.json，安装包图标取 `src/easyTodo.App/Assets/app.ico`。
4. 安装版启动或用户点关于页按钮时，`UpdateService` 经 `GithubSource` 读取更新清单。
5. 用户点击：空闲或失败→检查；有新版本→下载并显示百分比；已下载→确认后关闭、安装并重启。

## 5. 对外接口

- GitHub Releases：通过 Velopack `GithubSource` 读取资产与更新清单，契约见 [interfaces.md](../../interfaces.md)。
- 更新源：构建时 `AssemblyMetadata("RepositoryUrl")` 注入，不读用户设置。
- 定时任务：无；自动检查由启动触发。

## 6. 配置与依赖

- NuGet：`Velopack` 1.2.161；CI 安装 `vpk` 1.2.161。
- 设置：%APPDATA%\easyTodo\config\settings.json 的 `AutoCheckUpdates`、`LastUpdateCheckAt`。
- 构建元数据：`RepositoryUrl` 由发布工作流写入程序集元数据。
- 第三方：GitHub Releases，见 [interfaces.md](../../interfaces.md)。

## 7. 已知限制与注意事项

- 安装包未代码签名，首次运行可能触发 SmartScreen。
- 开发运行版不是 Velopack 安装版，关于页显示「当前不是安装版」且不可点。
- Release 访问受网络影响；不提供可配置镜像源。
- 增量包依赖旧 Release 资产；旧资产被删除或损坏时回退完整包。
- 「当前已是最新版本」只在按钮上停留 3 秒，详细结果需悬浮查看。

## 8. 业务规则

- 空 —— 未发现专属硬约束；更新源与发布版本一致性由构建脚本强制。

## 9. 设计理由

- [自动更新使用Velopack与固定GitHub源](decisions/自动更新使用Velopack与固定GitHub源.md) —— 更新源固定在构建期注入，不向用户暴露配置。
- [更新互斥锁未释放导致下载按钮无反应](pitfalls/更新互斥锁未释放导致下载按钮无反应.md) —— 检查与下载共用一个网关，必须成对释放。

## 10. 已知坑点

- 空 —— 暂无专属坑点记录。
