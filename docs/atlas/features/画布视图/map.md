# 隐性依赖与模块拓扑

<!-- 落点：与某个功能相关的链条 → features/<功能>/map.md；未归属任何功能的链条 → 顶层 map.md。 -->

> 只记「改了 A 会牵连谁」的认知型依赖。技术栈、目录职责、分层图不写在这里，见 `architecture.md`。
> 缺信息留空或标 `?`，禁止编造。

## 模块

### 画布展开态复位点

- 职责：`_canvasExpanded/_chainExpanded`（+ 对应 `_folding` 守卫）决定画布页/背纸是否占满窗口；标志为 true 时 ApplyLayout 走展开分支
- 关键依赖：复位点共四处——切页（`ViewSwitched` 处理器）、关详情/切页静默隐藏（`HideDetailSilently`）、换根任务（`SyncDetailSheets` 根变化分支）、折叠动画完成（`Finish*FoldAsync`）；新增任何「离开当前画布语境」的路径都必须同步复位；前三处同时清掉在飞的折叠快照幽灵（`ReleaseFoldGhost`）
- 易错点：漏复位会留下盖住全窗的幽灵纸（z60 高于详情纸），漏清快照则留下"纸已收、快照还在收拢"的悬空画面（快照在 FlyLayer z68，压住一切纸）；折叠期（`_folding`）ApplyLayout 跳过该纸，别在守卫期内手工改它的位姿/尺寸——但快照方案下真纸在折叠首帧就已落回基础尺寸，守卫期内它不动是预期而非 bug；背纸展开时画板内点击经 `IsBoardSource` 排除，改背纸版面结构时要同步该判别；折叠收尾的尺寸恢复与缩放归一必须同帧，见 [pitfalls/折叠收尾视觉凹陷.md](./pitfalls/折叠收尾视觉凹陷.md)；折叠时长 `FoldDurMs` 与收尾余量 `FoldSettleMs` 必须成对改（余量 < 时长 → 动画未播完就落位），见 [pitfalls/折叠裁切致内容静止后瞬移.md](./pitfalls/折叠裁切致内容静止后瞬移.md)
- 决策依据：见 [decisions/2026-11-18-画布展开用改尺寸而非缩放.md](../../../lore/decisions/2026-11-18-画布展开用改尺寸而非缩放.md)
- 代码索引：见 [atlas/features/画布视图/README.md](./README.md)

### 画布双层坐标（视口变换 × 卡片世界坐标）

- 职责：canvas-layout.json 同时持久化两层坐标——卡片世界坐标 + 视口 Zoom/PanX/PanY；屏幕位置 = 世界 × 缩放 + 平移
- 关键依赖：`CanvasViewModel.ResetLayout`（SetView 复位视口）↔ 主窗 resetBtn（同步 `_canvasScale/_canvasView` + 停防抖计时器）↔ `PlacePoint`（放置落点视口反变换）↔ `PersistCanvasView`（300ms 防抖落盘，Tick 只注册一次）↔ `CanvasLayoutStore.Save`（内存 `_cards` 与磁盘同一步更新，Refresh 投影读内存）
- 易错点：只重排卡片不复位视口 = 「重置无效」；拿屏幕坐标当世界坐标放置 = 新卡飞出屏幕；重置后不停防抖计时器，待触发 Tick 把旧视口写回；新增画布内浮层挂视口层 `_canvasBoardHost`，除非刻意跟随世界坐标；**Save 只写盘不改内存 = ✕/重置后卡片残留**；见 [pitfalls/画布重置只排卡片不复位视口.md](./pitfalls/画布重置只排卡片不复位视口.md)、[pitfalls/布局存储只写盘不改内存.md](./pitfalls/布局存储只写盘不改内存.md)
- 易错点（手势坐标空间）：卡片摆位/存储用世界坐标（`GetPosition(_canvasBoard)`）；**视口平移增量、拖拽阈值用宿主屏幕坐标（`GetPosition(_canvasBoardHost)`）**——混用即反馈环漂移或按下瞬移；拖拽 grab 偏移取实时 `_cardPositions`；组移统一 dx/dy 只 clamp leader；所有按住手势 CaptureMouse + LostMouseCapture 统一清理；**收尾先清自身状态再 ReleaseMouseCapture**（释放同步触发兜底清状态，先释放致连线起点被清、松手不成立），见 [pitfalls/画布手势坐标与捕获四根因.md](./pitfalls/画布手势坐标与捕获四根因.md)、[pitfalls/释放捕获同步触发LostCapture清空连线起点.md](./pitfalls/释放捕获同步触发LostCapture清空连线起点.md)
- 易错点（页眉计数）：画布-only 变更（移除/放置/重置/连线）不触发 TasksChangedMessage，`RebuildCanvas` 内必须调 `UpdateHeaders` 同步「N 张」，否则计数残留
- 易错点（连线语义，2026-11-21 起）：连线手势写**前置边**（`CanvasViewModel.ConnectAsync` 增量追加 → SetPrerequisitesAsync 整体校验），树边只读展示历史画布链；两类边分色渲染、断开按 `CanvasEdgeKind` 路由——**改连线行为勿再动 SetParentAsync**（那会回到单父树、多条前置必被替换）；卡片状态行「↳ 等 N 项」与详情 rail 同口径消费 IncompletePrerequisiteCount
- 决策依据：见 [decisions/2026-11-21-画布连线改前置DAG.md](../../../lore/decisions/2026-11-21-画布连线改前置DAG.md)
- 代码索引：见 [atlas/features/画布视图/README.md](./README.md)
