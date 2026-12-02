# 环境搭建与运行

最后校验：2026-12-01

## 环境

- Windows 10/11，.NET SDK 10（本机已装 10.0.404）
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
- `scripts/tests`：Python unittest，验证发布 Tag 的语义版本解析与最高 Tag 选择

```bash
python -m unittest discover -s scripts/tests -v
```

正在运行 easyTodo.App 时，Debug 输出可能被进程占用；可用独立输出目录执行测试，不结束用户实例：

```bash
dotnet test easyTodo.sln -c Debug -p:OutputPath=bin/TestDebug/ -p:UseAppHost=false
```

## 发布 Windows 安装包

推送版本 Tag 后，`.github/workflows/windows-release.yml` 会自动执行：

1. 读取仓库全部 Tag，选择语义版本最高的 Tag；
2. 只有当前触发 Tag 是最高 Tag 时才构建；
3. 运行 Core 与 Tag 选择纯函数测试；
4. 发布 `win-x64` 自包含应用；
5. 使用 `vpk pack` 生成安装包、便携包、完整包、增量包和更新清单；
6. 上传到当前 Tag 的 GitHub Release。

Tag 支持 `v1.2.3`、`1.2.3`、`v1.2` 和 `10` 等形式，分别规范化为 `1.2.3`、`1.2.3`、`1.2.0` 和 `10.0.0`。当前未配置代码签名证书，安装包首次运行可能出现 SmartScreen 提示。

## 数据文件

全部在 %APPDATA%\easyTodo\：data\tasks.json、data\canvas-layout.json、data\reminder-state.json、data\sync-server-state.json、data\sync-devices.json、data\sync-state.json，config\providers.json、config\holidays.json、config\holidays-cache.json、config\settings.json，以及 logs\easyTodo-*.log。删除该目录只重置文件数据，不会删除 Windows 凭据管理器中的 AI 主密钥；完整资源与换机/清理说明见 [system-resources.md](system-resources.md)。

## 排障

- 编译报 `net10.0-windows` 不支持 → 升级 SDK 到 10.x
- XAML 设计器报错但编译通过 → 忽略设计器，以 `dotnet build` 为准
- 其他 `?` 问题见 [tech-debt.md](tech-debt.md)
