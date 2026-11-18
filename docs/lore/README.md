# easyTodo · 项目地图（lore / 因果侧）

> 本目录回答「代码**为什么**这样写、为什么不能那样写、踩过什么坑」。「代码做了什么、在哪、怎么跑」见 [atlas/README.md](../atlas/README.md)（project-atlas-write 维护），两者职责不重叠。

## 一句话

easyTodo 是 Windows 桌面待办应用（WPF + .NET 10），视觉交互为「纸堆原型」。项目概述与术语见 [atlas/overview.md](../atlas/overview.md) / [atlas/glossary.md](../atlas/glossary.md)。

## 核心业务概念（三个）

1. **任务（TodoTask）**：唯一权威记录，墓碑软删除，一条记录滚动表达重复任务的所有实例。
2. **纸张（Sheet）**：七选一的分类视图投影——数据全部来自 TodoService，视图层不落库。
3. **同步（Sync）**：单主机星型 LWW，revision 单调游标，客户端永不互连。

## 阅读顺序

1. [invariants.md](invariants.md) — 动代码前先看哪些约束不能碰
2. [map.md](map.md) — 改 A 会牵连谁（隐性依赖）
3. `decisions/` — 为什么选 A 不选 B（被质疑时先查这里）
4. `pitfalls/` — 症状 → 根因 → 已修方案 → 复发防护

## 卡住了？

读完 map.md 仍定位不到 → 按 [atlas/README.md](../atlas/README.md) 的 task-router 查功能文档；仍无解 → 在 tech-debt 登记 `?` 等决策。
