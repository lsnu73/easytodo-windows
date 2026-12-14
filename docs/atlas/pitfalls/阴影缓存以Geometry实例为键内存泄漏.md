# 使用窗口拉伸一会儿内存涨到 1.3GB 不回落

- 影响范围：主窗全部纸张（SheetView 7 张 + DaySheet）；任何窗口/纸张尺寸变化都会触发
- 复现条件：拖拽窗口边缘连续改变尺寸（每次 SizeChanged 都中招），或反复切换台历/白板/手裁形态

## 表象

进程工作集持续攀升不回落；GC 后不释放（位图被静态字典强引用）。

## 根因

`ArtBrushes.PaperShadow` 的烘焙位图缓存键含 `Geometry?` **实例引用**：
`Dictionary<(double W, double H, string Variant, Geometry? Shape), BakedShadow>`。

`SheetView.RebuildPaperShape` / `DaySheet.RebuildPaperShape` 每次 SizeChanged 都 `PaperOutline(...)` 新建一个冻结 Geometry 实例 → 缓存键永远不重复（Geometry 不重写 Equals）→ 每个尺寸档烘焙一张 (纸面+blur pad) 尺寸的 `RenderTargetBitmap`（约 1–4MB）**永久驻留**。更糟的是原驱逐逻辑只清「同 variant 不同尺寸」条目，同尺寸不同 shape 实例的旧条目永远清不掉——Resize 一次泄漏一张，几十次拖拽即数百 MB。

## 已采用的修复

1. 缓存键改为 `(W, H, Variant + shapeKey)`——`shapeKey` 是调用方提供的**轮廓参数指纹**（SheetView：形态/种子/裁角；DaySheet：固定参数），与 Geometry 实例解耦。
2. 驱逐：同 variant+shapeKey 只保留当前尺寸。
3. 兜底上限改**总字节预算 64MB**（2026-11-19 二次修正，原为 40 张）：单张可达 ~12MB（画布展开态 blur pad 后 ~2100×1400×4B），按张数最坏可堆 ~470MB；超限从大到小清掉本次烘焙之外的旧条目（位图可随时重烘，宁可偶发重算不可积压）。

## 复发防护

- 经验：**缓存键绝不用 WPF Freezable/Visual 实例**（Geometry/Brush/Path）——它们每次重建都是新引用；改用「决定该对象的参数组合」做指纹键。
- 验证方法：启动 → 拖拽窗口尺寸 50 次 → 任务管理器内存应稳定在百 MB 内不持续上涨。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/纸堆主界面/README.md](../features/纸堆主界面/README.md)、[atlas/features/桌面组件.md](../features/桌面组件/README.md)
- 触发位置：`src/easyTodo.App/Infrastructure/ArtBrushes.cs:PaperShadow`（PaperShadow）、`src/easyTodo.App/Views/SheetView.xaml.cs:RebuildPaperShape`（RebuildPaperShape）
