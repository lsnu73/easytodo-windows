# 环境搭建与运行

最后校验：2026-12-09

## 环境

- Windows 10/11，.NET SDK 10（本机已装 10.0.404）
- Node.js 18+（仅发布版本脚本与脚本测试使用）
- IDE：Rider / VS 2022（需支持 net10.0-windows）

## 构建

```bash
cd easyTodo
dotnet build easyTodo.sln
```

## 运行

```bash
dotnet run --project src/easyTodo.App
```

主窗为纸堆界面；关闭主窗 ≠ 退出（托盘常驻，P0 完成后生效）。

## 测试

```bash
dotnet test easyTodo.sln
```

- `tests/easyTodo.Core.Tests`：解析器 / 冲突裁决 / 存储收敛 / 提醒 / 重复 / 关系校验（纯函数）
- `tests/easyTodo.Ai.Tests`：AI 配置迁移 / 加密 / 合并 / 模型列表 / 生成与降级
- `tests/easyTodo.Sync.Tests`：进程内 Kestrel 同步集成测试
- `tests/easyTodo.App.Tests`：xunit + WPF STA，使用真实 Window/资料卷验证布局、键盘与 AI 设置交互
- `scripts/tests`：Python unittest 验证发布 Tag 的语义版本解析与最高 Tag 选择；Node `node:test` 验证版本脚本

```bash
python -m unittest discover -s scripts/tests -v
node --test scripts/tests/release-version.test.mjs scripts/tests/package-windows.test.mjs
```

正在运行 easyTodo.App 时，Debug 输出可能被进程占用；可用独立输出目录执行测试，不结束用户实例：

```bash
dotnet test easyTodo.sln -c Debug -p:OutputPath=bin/TestDebug/ -p:UseAppHost=false
```

## 发布 Windows 安装包

发布前用脚本统一更新软件版本与 Tag：

```bash
# 只改 App 项目版本，不提交、不打 Tag
node scripts/release-version.mjs 1.2.3

# 改版本、创建 chore(release): v1.2.3 提交并打 Tag（--commit 默认包含 Tag）
node scripts/release-version.mjs 1.2.3 --commit

# 在当前版本上累加：大版本 / 中版本 / 小版本
node scripts/release-version.mjs --major --commit
node scripts/release-version.mjs --minor --commit
node scripts/release-version.mjs --patch --commit

# 校验源码版本与发布版本/Tag 是否一致
node scripts/release-version.mjs --check v1.2.3

# 查看完整用法
node scripts/release-version.mjs --help
```

脚本更新 `src/easyTodo.App/easyTodo.App.csproj` 的 `<Version>`，要求工作区干净后才创建发布提交与 Tag；同时扫描 `src/` 下其他包含 `<Version>` 的项目文件，发现未登记文件时停止，避免新增项目漏改。预发布版本使用 `1.2.3-beta.1` 形式；不支持构建元数据后缀；`--major/--minor/--patch` 只接受不带预发布标识的 `x.y.z`。`--commit` 默认提交并创建 Tag；`--tag` 可省略，单独使用会报错。脚本不推送远端；确认无误后执行 `git push` 与 `git push origin v1.2.3`。

只生成本地安装包、不创建提交与 Tag：

```bash
node scripts/package-windows.mjs
# 需要覆盖更新源地址时
node scripts/package-windows.mjs --repository-url https://github.com/owner/repo
```

命令读取当前源码 `<Version>`，依次执行 `dotnet tool restore`、`dotnet publish`（`win-x64` 自包含）与本地 `vpk pack`，产物在 `.artifacts/releases/`。默认从 `git remote origin` 推导 `RepositoryUrl`；没有远端时留空并提示，本地包的更新检查不可用。本地命令只生成完整包与便携包，不下载旧 Release，因此不生成增量包；代码签名与增量包由发布工作流处理。

推送版本 Tag 后，`.github/workflows/windows-release.yml` 会自动执行：

1. 读取仓库全部 Tag，选择语义版本最高的 Tag；
2. 只有当前触发 Tag 是最高 Tag 时才构建；
3. 运行 Tag 选择、版本脚本与 Core 纯函数测试；
4. 校验 Tag 对应版本与源码 `<Version>` 一致，不一致时停止构建；
5. 发布 `win-x64` 自包含应用；
6. 使用本地工具清单中的 `vpk pack` 生成安装包、便携包、完整包、增量包和更新清单；
7. 上传到当前 Tag 的 GitHub Release。

工作流仍兼容 `v1.2.3`、`1.2.3`、`v1.2` 和 `10` 等 Tag 形式，分别规范化为 `1.2.3`、`1.2.3`、`1.2.0` 和 `10.0.0`；版本脚本只接受完整的 `x.y.z` 或 `x.y.z-预发布标识`。当前未配置代码签名证书，安装包首次运行可能出现 SmartScreen 提示。

## 数据文件

全部在 %APPDATA%\easyTodo\：data\tasks.json、data\canvas-layout.json、data\reminder-state.json、data\sync-server-state.json、data\sync-devices.json、data\sync-state.json，config\providers.json、config\holidays.json、config\holidays-cache.json、config\settings.json，以及 logs\easyTodo-*.log。删除该目录只重置文件数据，不会删除 Windows 凭据管理器中的 AI 主密钥；完整资源与换机/清理说明见 [system-resources.md](system-resources.md)。

## 排障

- 编译报 `net10.0-windows` 不支持 → 升级 SDK 到 10.x
- XAML 设计器报错但编译通过 → 忽略设计器，以 `dotnet build` 为准
- 其他 `?` 问题见 [tech-debt.md](tech-debt.md)
