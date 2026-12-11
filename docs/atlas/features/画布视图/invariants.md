# 不可违反的硬约束

<!-- 落点：功能专属约束 → features/<功能>/invariants.md；跨功能约束 → 顶层 invariants.md。INV 编号全局唯一、只增不复用，下沉到功能目录时不重排。 -->

> 一条约束写成一行带唯一编号的断言，必须附「违反代价」与「在哪里被强制」。
> 没有代码强制点的，条目末尾标「⚠️ 此条暂无代码强制，属口头约定」。

- **INV-011** 「内存缓存 + 落盘」型存储的写路径必须**同一步更新内存投影与磁盘**（如 `CanvasLayoutStore.Save` 先 `_cards = cards.ToList()` 再写盘）；禁止只写盘不改内存。
  - 违反代价：UI 的 Refresh/投影读内存缓存，磁盘已新而内存仍旧 → ✕ 移除/重置后卡片残留、「有时删得掉有时删不掉」（已实际发生，见 [pitfalls/布局存储只写盘不改内存.md](./pitfalls/布局存储只写盘不改内存.md)）。
  - 强制点：`src/easyTodo.App/Services/CanvasLayoutStore.cs:61`（Save）、`:89`（UpsertMany）；新增同类存储（内存投影+文件）照此办理。
  - 代码索引：见 [atlas/features/画布视图/README.md](./README.md)
