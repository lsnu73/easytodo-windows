# 环境搭建与运行

最后校验：2026-11-18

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
- `tests/easyTodo.Ai.Tests`：AI 合并引擎 / 收敛器 / 提示词装配

## 数据文件

全部在 `%APPDATA%\easyTodo\`：`data\tasks.json`（任务全量）、`data\canvas-layout.json`、`config\providers.json`、`config\holidays.json`、`config\settings.json`。删除目录即重置。

## 排障

- 编译报 `net10.0-windows` 不支持 → 升级 SDK 到 10.x
- XAML 设计器报错但编译通过 → 忽略设计器，以 `dotnet build` 为准
- 其他 `?` 问题见 [tech-debt.md](tech-debt.md)
