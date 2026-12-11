# 画布视图

<!-- 生成约束：所有二级标题原样保留，禁止重命名、合并、删除或调序；某节不适用时保留标题，正文写「空」并一句话说明原因。 -->

- 最后校验：2026-12-12
- 状态：已上线

<!-- 本文件是 features/画布视图/ 的正文。同目录 invariants.md、decisions/、pitfalls/、map.md 放该功能专属的规则、理由、坑与隐性依赖；被多个功能共用的条目在顶层 invariants.md、decisions/、pitfalls/。 -->

## 1. 业务需求

- 载体：自由画布 = 白板（v1.3 铝框 + 点阵板面；2026-11-19 移除底部笔槽；2026-11-21 卡片改白底圆角 DAG 版式）。
- 卡片：DAG 节点（白底圆角 + 阴影，可执行 = 薄荷绿底），可拖动摆位；点卡片直接开作文纸任务详情（不开时间线 / 画布背纸，2026-11-22 用户口径）。
- 连线两类：
  - 前置边：浅灰箭头，铜点拖出，一任务可收多条（「给一个待办添加多个前置待办」）；2026-11-21 起连线手势写这类。
  - 树边：马克笔蓝，历史画布链 ParentTaskId 只读展示。
- 建连校验：右缘铜点拖出连线设前置，校验自引用 / 重复 / 环，失败弹纸条提示；2026-11-22 起后置时间早于或同时于前置时弹 `TimeConflictDialog` 裁决——取消连线（默认）/ 强制执行。
- 断连：点连线断开，树边解父子、前置边删该条前置。
- 放置面板：空格或按钮唤出；输入即过滤现有任务（最近放置 5 条置顶、其余未完成按统一排序、已完成折叠成一行）；回车或「新建」按输入标题走时间解析新建。
- 分步家族：放置族内任一成员时，其分步家族整族跟着上画布。家族 = 父子树 ∪ 画布前置链（传递前置 + 传递后置）；2026-11-22 用户口径「分步任务 = 画布前置链」——连线改前置后分步任务多为前置链、没有父子边，只走树会漏光前置 / 后置。
- 重置与持久化：重置布局连同视口缩放 / 平移一起复位；布局持久化到本地，不进同步。

## 2. 入口与调用链

```
纸堆主窗 SheetCanvas（空格键 → ShowCanvasPicker，MainWindow.xaml.cs:3307）
  └─ MainWindow.BuildCanvasBody（:2507，代码构建：工具条 + 白板画板 + 卡片层 + 连线层）
        ├─ 手势统一入口：_canvasBoard.PreviewMouseDown/Up 按 ChangedButton 分发左/中键 + MouseMove
        │       + LostMouseCapture 取消所有手势；板级优先级 连线 > Alt/中键平移 > 空白框选
        ├─ 放置：PlaceWithStepFamily（:3390，拾取/新建/回车三路共用）——锚点落 PlacePoint（CanvasVisibleWorldRect 中心 + 抖动 + clamp），
        │       CanvasViewModel.StepFamilyIds（:148，父子树 ∪ 前置链双向 BFS）收整族，未上画布成员按 3 列网格排在锚点下方
        │       （clamp 可视世界矩形，已上画布成员原地不动）→ PlaceMany 一次 Refresh；新建任务走 CreateAsync（NaturalTimeParser，
        │       落点在 await 前先取——数据广播会同步重建画布页身）；诊断日志 [family]/[place] 写 Serilog Debug
        ├─ 放置面板候选（FillPickerList :3420，全局画布与画布背纸共用）：
        │       候选 = _canvas.PickableTasks()（:117）；输入即按标题包含过滤（TaskSearchOrder.MatchesTitle），
        │       输入法组合期间不重过滤（MakePickerNewRow :3543，INV-025 同款守卫）;
        │       最近放置 5 条置顶（RememberRecentPlaced :3482，分组「最近放置」可折叠、默认展开），
        │       其余未完成按 TaskSearchOrder.Sort 排序，已完成折叠为「已完成 N ▸」一行（默认收起）；
        │       分组展开状态存 PickerListState（会话内保留）；无候选时提示「所有任务都已在画布上」/「没有匹配的待办」
        ├─ 卡片外观：BuildCanvasCard（:2765）白底圆角12 + 阴影 + 薄荷绿可执行态（2026-11-21 改版，去便利贴磁贴/倾角）
        ├─ 拖动：OnCanvasCardDragStart/Move/End——grab 偏移取实时 _cardPositions，>3px 才动；
        │       leader clamp 可视世界矩形、选中组按同一 dx/dy 随动；松手 UpsertMany(leader+选中)；
        │       ≤3px 点击 → OpenDetail(fieldsOnly:true)（:2928，直接开作文纸详情，不路由时间线/画布背纸——2026-11-22 用户口径；
        │       诊断日志 [canvas-click] 写 Serilog Debug）
        ├─ 平移：Alt/中键 StartCanvasPan，增量用宿主屏幕坐标直接加 TranslateTransform；EndCanvasPan→FlushCanvasView
        ├─ 框选：空白左键 _marquee + CaptureMouse → FinishCanvasMarquee（:3131）相交选中 + 红描边 + 纸条
        ├─ 连线：DrawLinks（:2713，树边蓝/前置边浅灰两套样式）；铜点 OnCanvasPortDown → 临时 Path + board 捕获 → FinishCanvasConnect（:3247）
        │       先清 _connectingFrom/临时线再 ReleaseMouseCapture（LostMouseCapture 同步触发会清手势状态）→ ConnectAsync（:275，
        │       写前置边；后置时间早于前置 → ConfirmConnectTimeOrder :346 弹 TimeConflictDialog，取消不落边不弹纸条）
        ├─ 断开：连线 Path 点击 → OnCanvasLinkClick（:3288）→ DisconnectAsync(from, to, kind)（:323）——树边 SetParentAsync(null) / 前置边移除该条前置 → 纸条「已断开连线（任务不受影响）」
        ├─ 移除：✕ OnCanvasCardRemove（:3208）/ Delete TryDeleteCanvasSelection（:3175）→ RemoveCardsAsync（批量，任务保留，父子/前置连线双向清理）→ RebuildCanvas（:2616）
        │       └─ RebuildCanvas 内 UpdateHeaders 同步页眉「N 张」（画布-only 变更不触发 TasksChangedMessage）
        ├─ 重置：resetBtn → CanvasViewModel.ResetLayout（:259）先 SetView(1,0,0) 再排布 → Save；主窗同步变换 + 停防抖
        └─ 数据源：TodoService（卡片标题/状态/父子/前置全来自服务；连线手势写 PrerequisiteIds）
```

每个页身重建都会清空 picker/连线/拖动临时状态（`BuildCanvasBody` 开头），避免切页后残留幽灵面板或临时线。

卡片状态行（2026-11-21 前置口径）：无阻塞（直接前置 ∪ 父祖先链全完成）→ "可执行 · 解锁 N 项"（N = 树子 ∪ 直接后置去重数——它挡着谁就数谁，薄荷绿卡）；被挡 → "↳ 等 N 项"；已完成 → "✓ 已完成"。被前置挡住的任务（含 Kind=Step）从今日/明天/近7天/未定时纸隐藏，完成前置后自动出现（见 [任务服务与视图](../任务服务与视图.md) IsFront 门控）。

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/MainWindow.xaml.cs` | 画布页身构建、手势状态机、放置面板、连线/断开/移除/重置、展开折叠 | `BuildCanvasBody`、`BuildCanvasCard`、`DrawLinks`、`PlacePoint`、`PlaceWithStepFamily`、`FillPickerList`、`FinishCanvasConnect`、`RebuildCanvas`、`CaptureFoldGhost`/`PlayFoldGhost`/`ReleaseFoldGhost` | 画布-only 变更不触发 `TasksChangedMessage`，页眉计数须在 `RebuildCanvas` 内同步；手势坐标空间分世界坐标与宿主屏幕坐标两套 |
| `src/easyTodo.App/ViewModels/CanvasViewModel.cs` | 卡片/连线投影与写路径、放置家族、移除与重置 | `ConnectAsync`、`ConfirmConnectTimeOrder`、`DisconnectAsync`、`PickableTasks`、`PlaceMany`、`StepFamilyIds`、`CreateAsync`、`RemoveCardsAsync`、`ResetLayout` | 全局画布与画布背纸共用；连线写前置边，勿改回 `SetParentAsync`；`TasksChangedMessage` 可能在后台线程广播，刷新 `Cards` 前必须切回 UI 线程 |
| `src/easyTodo.App/Services/CanvasLayoutStore.cs` | `canvas-layout.json` 持久化（仅全局画布） | `Save`、`UpsertMany`、`SetView`、`PersistView` | 收敛加载 + 墓碑清卡，不进同步；Save 必须内存与磁盘同一步更新（INV-011） |
| `src/easyTodo.App/Views/ChainCanvasSheet.xaml(.cs)` | 画布背纸控件：白板外壳、子树投影、自动布局、事件转发 | `SetData`、`ComputeAutoLayout`、`PlaceTask`、`ContainsTask`、`HostPicker`、`ClearPicker`、`IsBoardSource` | 控件只发事件、不持服务；摆位仅会话级；尺寸变化经 `PaperShadowUpdater` 延迟 120ms 刷新阴影 |
| `src/easyTodo.App/Infrastructure/TaskSearchOrder.cs` | 放置面板与标题搜索框共用的候选口径 | `MatchesTitle`、`Sort` | 改匹配/排序只改这里 |
| `src/easyTodo.App/Infrastructure/ArtBrushes.cs` | DAG 版式卡片与连线画刷 | `CanvasCardBorder`、`CanvasCardFreeFill`、`CanvasCardFreeBorder`、`CanvasPrereqStroke` | 树边用 `MarkerStroke`、前置边用 `CanvasPrereqStroke` |

## 4. 数据流 / 关键流程

1. **放置（拾取/新建/回车三路共用）**：`ShowCanvasPicker` → `FillPickerList` 装配候选（`PickableTasks` + `TaskSearchOrder` 过滤排序）→ 选中 → `PlaceWithStepFamily`：`StepFamilyIds`（父子树 ∪ 前置链双向 BFS）收整族 → 锚点 `PlacePoint`（可视世界矩形中心 + 视口反变换）→ 未上画布成员按 3 列网格排在锚点下方并 clamp → `PlaceMany` 一次 Refresh → `RememberRecentPlaced` 记入最近放置。
2. **连线**：铜点 `OnCanvasPortDown` → 临时 Path + board `CaptureMouse` → 拖到目标卡松手 → `FinishCanvasConnect`（先清 `_connectingFrom`/临时线再 `ReleaseMouseCapture`）→ `CanvasViewModel.ConnectAsync` 增量追加前置边 → 时间顺序冲突时 `ConfirmConnectTimeOrder` 弹 `TimeConflictDialog`（取消为默认，取消不落边也不弹「连线无效」）→ 服务层 `SetPrerequisitesAsync` 整体校验落库。
3. **断开/移除/重置**：点连线 → `OnCanvasLinkClick` → `DisconnectAsync(from, to, kind)` 按 `CanvasEdgeKind` 路由（树边解父子、前置边删该条前置）；✕ 或 Delete → `RemoveCardsAsync` 批量移除并双向清理父子/前置连线（任务保留）→ `RebuildCanvas` + `UpdateHeaders`；重置钮 → `ResetLayout`（先 `SetView(1,0,0)` 再排布）→ `Save`，主窗同步变换并停防抖计时器。
4. **展开/折叠**：展开钮 → `ToggleCanvasExpand`/`ToggleChainExpand` → `StartUnfold`（改窗口尺寸 + Clip 矩形单段敞开，缩放恒 1）/ `StartFold`（`CaptureFoldGhost` 截展开态快照压进 FlyLayer → 同帧 `RestoreFolded` 落回基础尺寸 → `PlayFoldGhost` 等比收拢 + 后 45% 淡出 → `ReleaseFoldGhost`）→ `Finish*FoldAsync` 等 `FoldSettleMs` 后清折叠标志并 `ApplyLayout` 补间进槽位。

## 5. 对外接口

- 画布背纸控件事件（控件只发事件、不持服务）：`NodeClicked`、`PlaceRequested`、`ConnectRequested`、`DisconnectRequested`、`LeftRequested`、`SwitchRequested`、`CloseRequested`、`ExpandRequested`。
- `CanvasViewModel` 写路径：`ConnectAsync` / `DisconnectAsync`（按 `CanvasEdgeKind` 路由）、`PlaceMany`、`CreateAsync`（只建不摆）、`RemoveCardsAsync`、`ResetLayout`；读路径：`PickableTasks`、`StepFamilyIds`、`CardState`。
- 数据源：全部任务读写经 `TodoService`（卡片标题/状态/父子/前置来自服务，连线写 `PrerequisiteIds`）。
- HTTP / 定时任务：无 —— 布局落本地 `canvas-layout.json`，不进同步。

## 6. 配置与依赖

- 配置：`canvas-layout.json`（卡片世界坐标 + 视口 `Zoom`/`PanX`/`PanY`；收敛加载 + 墓碑清卡；仅全局画布，本地不同步）。
- 第三方：无 —— 画布为纯本地 WPF 画板，无外部服务依赖。
- 数据表：无 —— 卡片与连线数据来自任务存储，布局存上述 JSON。

## 7. 已知限制与注意事项

- ⚠️ 放置弹窗挂视口层 `_canvasBoardHost`（2026-11-19 修复：原挂世界坐标层被平移/缩放拖出屏幕外）——新增画布内浮层一律挂视口层，除非刻意跟随世界坐标。
- ⚠️ 拖拽 leader clamp 在可视世界矩形（`CanvasVisibleWorldRect`）：贴边卡片向边外拖会停在板边（刻意约束，非不跟手）；组移不逐卡 clamp 以保持队形。
- ⚠️ 画布-only 变更（移除/放置/重置/连线）不触发 `TasksChangedMessage`，页眉「N 张」必须在 `RebuildCanvas` 内调 `UpdateHeaders` 同步，否则计数残留。
- ⚠️ 放置面板候选不虚拟化：展开「已完成」或输入为空时一次生成全部候选行（StackPanel + ScrollViewer），当前任务量下可接受；任务数量再上一个数量级时应改用虚拟化列表，而不是继续加过滤条件。
- ⚠️ 折叠快照保持展开态长宽比，等比收拢落不进基础纸的方正比例（窗口 ≈1.5:1 vs 纸 ≈0.97:1），靠尾段 45% 淡出交接给小纸——是一次短交叉淡出而非像素级贴合；k 取 min(宽比, 高比) 保证快照始终收在小纸轮廓内。
- ⚠️ 折叠首帧为每张纸新建一张窗口尺寸的 Pbgra32 位图（1200×800 ≈ 3.8MB），随幽灵移除一起释放；不用 `VisualBrush` 是为了避免逐帧重新渲染整棵纸面视觉树。
- ? 连线方向恒为「起点右缘 → 终点左缘」，两卡重叠时路径可能穿过卡片（HTML 原型同样问题）。
- ? 连线重复拖同一条 → 纸条「连线无效：这条连线已存在」（不重复写边）。
- ? 详情纸 DAG rail 只画同级前置边（兄弟集合内），跨树/跨层前置边只在画布可视——rail 是树局部视图，画布是全局 DAG 视图。
- ? 「同一任务在画布只出现一次」由 `IsPlaced` 保证；重复放置时定位并高亮已有卡片未做（静默忽略）。
- ? 卡片宽度固定 158px，长标题自动换行；不支持手动调整卡片尺寸。
- ? 画布背纸卡片摆位仅会话级，不写 `canvas-layout.json`（子树投影与全局画布是两套坐标语义，刻意不复用）；手动放置的 `_extraIds` 同为会话级；切换根任务/重启后回到自动布局。
- ? 展开态会话级按设计保留（切页/关详情/换根即复位）；折叠收尾余量内的展开钮点击已排队（`_pendingCanvasToggle`/`_pendingChainToggle`，动画收尾自动执行）。
- 分步任务 `StepGraphView` 仍为占位；当前不计划新增图形视图入口，能力由画布和画布背纸承载。
- 性能取舍：卡片无实时投影，拖拽中用黄铜描边替代加深阴影（实时 `DropShadowEffect` 会拖慢纸张动画）。
- 便利贴倾角/磁贴为 RenderTransform 与独立装饰元素：不影响 `Canvas.Left/Top`、port 偏移与连线公式（v1.3 刻意保持命中数学不变）。

## 8. 业务规则

> 只放链接 + 一句话结论；违反代价与强制点写在 invariants 原文件。

- [INV-007](../../../lore/invariants.md#inv-007) —— 父子必须成树：单父、禁自引用、禁环，改父必过校验（顶层共用）
- [INV-011](./invariants.md#inv-011) —— 布局存储写盘必须同一步更新内存投影，禁止只写盘（本功能专属）
- [INV-013](../../../lore/invariants.md#inv-013) —— 前置边可连任意两未删除任务，仍禁自引用/重复/缺失/墓碑/环（顶层共用）
- [INV-019](../../../lore/invariants.md#inv-019) —— 画布展开折叠时长只读 `PaperMotion`，禁写死（顶层共用）
- [INV-025](../../../lore/invariants.md#inv-025) —— 输入法组合期间禁改 `TextBox.Text`，组合结束再过滤（顶层共用）

## 9. 设计理由

> 只放链接 + 一句话结论；背景、候选方案、结论与重估条件写在 decisions 原文件。

- [2026-11-18-双详情纸与画布背纸](../../../lore/decisions/2026-11-18-双详情纸与画布背纸.md) —— 背纸是时间线的另一种展示；双纸路由只在 `SyncDetailSheets` 赋值
- [2026-11-18-画布展开用改尺寸而非缩放](../../../lore/decisions/2026-11-18-画布展开用改尺寸而非缩放.md) —— 展开为多出画板面积；展开用 Clip、折叠用快照
- [2026-11-18-纸壳三态手裁台历白板](../../../lore/decisions/2026-11-18-纸壳三态手裁台历白板.md) —— 画布用白板外壳，倾角走 RenderTransform 不改命中
- [2026-11-19-画布展开时收铜牌保撤销纸条](../../../lore/decisions/2026-11-19-画布展开时收铜牌保撤销纸条.md) —— 展开时收起铜牌与底部提示，撤销纸条必须常显
- [2026-11-21-画布连线改前置DAG](../../../lore/decisions/2026-11-21-画布连线改前置DAG.md) —— 连线手势写前置边、树边只读，画布是跨树 DAG 编辑面
- [2026-11-22-分步时间顺序原则与冲突弹窗](../../../lore/decisions/2026-11-22-分步时间顺序原则与冲突弹窗.md) —— 后置须晚于前置，冲突弹窗裁决，取消为默认
- [2026-11-22-画布放置带出分步家族与点击直开详情](../../../lore/decisions/2026-11-22-画布放置带出分步家族与点击直开详情.md) —— 家族 = 父子树 ∪ 前置链闭包；点卡片直开作文纸详情
- [2026-11-27-纸张过渡统一300ms标准时长](../../../lore/decisions/2026-11-27-纸张过渡统一300ms标准时长.md) —— 所有纸张过渡共用 300ms 常量，折叠时长从 `PaperMotion` 派生
- [2026-12-09-搜索与放置面板的候选收敛](../../../lore/decisions/2026-12-09-搜索与放置面板的候选收敛.md) —— 搜索与放置共用 `TaskSearchOrder`，已完成只折叠不静默丢

## 10. 已知坑点

> 只放链接 + 一句话结论；表象、根因、修复与复发防护写在 pitfalls 原文件。

- [折叠收尾视觉凹陷](./pitfalls/折叠收尾视觉凹陷.md) —— 改尺寸必须同帧归一缩放，否则收尾凹陷再弹回
- [布局存储只写盘不改内存](./pitfalls/布局存储只写盘不改内存.md) —— Save 只写盘致 Refresh 读旧卡，✕/重置后残留
- [折叠非均匀缩放压扁文字](./pitfalls/折叠非均匀缩放压扁文字.md) —— 非均匀 ScaleX/ScaleY 压扁文字，禁承载内容形变
- [画布手势坐标与捕获四根因](./pitfalls/画布手势坐标与捕获四根因.md) —— 摆位用世界坐标、平移用宿主坐标，按住手势须捕获
- [画布重置只排卡片不复位视口](./pitfalls/画布重置只排卡片不复位视口.md) —— 重置须同时复位视口并停防抖，否则卡片仍屏外
- [释放捕获同步触发LostCapture清空连线起点](./pitfalls/释放捕获同步触发LostCapture清空连线起点.md) —— 须先清状态再释放捕获，否则起点为 null
- [高频交互事件同步写盘卡顿](./pitfalls/高频交互事件同步写盘卡顿.md) —— 平移/缩放每帧写盘卡顿，须 300ms 防抖落盘
- [折叠裁切致内容静止后瞬移](./pitfalls/折叠裁切致内容静止后瞬移.md) —— Clip 不触发布局，折叠须用等比快照带内容一起动
- [2026-11-22-编辑器旧缓冲区保存覆盖在途编辑](../../../lore/pitfalls/2026-11-22-编辑器旧缓冲区保存覆盖在途编辑.md) —— 并行会话的旧缓冲区整文件保存会静默回退在途改动
- [后台任务广播刷新界面集合需切回UI线程](../纸堆主界面/pitfalls/后台任务广播刷新界面集合需切回UI线程.md) —— 详情纸防抖保存/同步回拉在后台线程广播，`CanvasViewModel` 改 `Cards` 前须切回 UI 线程

## 子树画布（画布背纸）

时间线纸背面垫一张画布背纸（`ChainCanvasPaper`），只投影当前详情根任务的整棵子树，是时间线的另一种展示形式：

```
入口：DetailSheet「⇄ 画布」钮 / 背纸露边点击 → MainWindow.SwapChainSheets
数据：MainWindow.SyncDetailSheets / RefreshAllSheets → ChainCanvasSheet.SetData（ChainCanvasSheet.xaml.cs:70）
  └─ DFS 收集子树 → DAG 模式节点集 = 前置连通闭包整族（ConnectedComponent，2026-11-22 与详情时间线同口径：
        已完成的前置不隐藏）→ ComputeAutoLayout 自动布局（:218；树形：深度分列/叶子排行，x=16+深度×220、叶 y 步进 96、
        父=子均值；DAG 平铺：就绪分层 x=16+层序×220）→ 手动放置的任务（会话级 _extraIds，2026-11-22）并入节点集
交互（控件只发事件，不持服务）：
  ├─ 卡片拖动：会话级 _dragPos；位移 ≤ 阈值视为点击 → NodeClicked → 节点详情纸
  ├─ 「＋ 放置任务」钮（PlaceBtn，头部）→ PlaceRequested → MainWindow.ShowChainPlacePicker（:3600，面板装配与全局画布同款：
  │       FillPickerList 候选装配/MakePickerSectionHeader/MakePickerItem/MakePickerNewRow 共用）→ 候选=_vm.AllTasks 过滤 ContainsTask（:116）→ 选中 PlaceTask（:120）
  │       落当前视口中心、位置记入 _dragPos 不被自动布局重排 → SetData 并入节点集参与拖拽/连线；
  │       新建走 CanvasViewModel.CreateAsync（只建任务，不落全局画布摆位）
  ├─ 右缘铜点拖线 → ConnectRequested → MainWindow → CanvasViewModel.ConnectAsync（写前置边，同全局画布校验）
  ├─ 点连线 → DisconnectRequested(from, to, kind) → MainWindow → CanvasViewModel.DisconnectAsync（树边解父子 / 前置边删前置）
  ├─ 左侧导航 → LeftRequested → MainWindow.CloseDetail（保留当日纸；无当日纸时回中央纸）
  └─ SwitchRequested / CloseRequested → 交换前后纸 / 关详情
聚焦：前纸（时间线或画布背纸）空白点击 → OnChainPaperFocusClick（:961）收节点详情纸（隧道事件 + 来源过滤，背纸露边点击跳过交给交换逻辑）
```

放置面板收口：选中/Esc/换根任务与关详情（`SyncDetailSheets` 根变化分支 `CloseChainPicker`）/前后交换（`OnBackPaperEdgeClick` 与 `OnChainPaperFocusClick` 对 `_chainPickerOpen` 让路）都会收面板；`SetData` 换根时 `ClearPicker`（:133）兜底清 `PickerHost`。背纸露出的头部点击在面板开着时不做前后交换；展开态下 `PickerHost` 计入 `IsBoardSource`（:570）（面板内点击不折叠）。

与全局画布的区别：无重置布局/持久化——卡片摆位仅会话级（自动布局 + 手动拖拽 + 手动放置的 `_extraIds`），根任务变化即清 `_dragPos`/`_extraIds` 重排；背纸连线渲染树边 + 前置边（`SubtreeEdges`，:391）。窄窗口下当前前纸为画布时继续显示 `ChainCanvasPaper`，不再因收窄窗口跳回时间线；`ApplyMob` 隐藏说明文字并缩短按钮文案。**DAG 平铺投影（2026-11-21）**：根任务无树子任务但参与前置边（画布 DAG）时，`SetData` 节点集扩展为与详情时间线 `BuildDagTimeline` 同口径——有后置 → 下游视图（自身 + 传递后置），汇点 → 上游视图（前置闭包）；`ComputeAutoLayout` 分支为分层布局（`LayerTopologicalOrder` 就绪分层，层内 y 步进 96、x = 16 + 层序 × 220）。经典树形投影不受影响。

## 放置面板（候选过滤与分组）

全局画布与画布背纸共用一套候选装配（`FillPickerList`，MainWindow.xaml.cs:3420）与分组工厂（`MakePickerSectionHeader :3500` / `MakePickerRow :3514`）：

- 候选来源：全局画布取 `CanvasViewModel.PickableTasks()`（:117）；画布背纸取全部任务中排除已在背纸上的成员（`ChainCanvasSheet.ContainsTask`，:116）。
- 过滤：输入框文本按标题包含匹配（`TaskSearchOrder.MatchesTitle`）；输入法组合期间不重过滤，组合结束再过滤一次（INV-025 同款守卫）。
- 分组：最近放置 5 条置顶，`RememberRecentPlaced`（:3482）在每次拾取后把该任务移到最前；分组标题「▾ 最近放置（N）」「▸ 已完成（N）」，三角在标签左侧，整行可点开合。
- 排序：其余未完成与已完成各自按 `TaskSearchOrder.Sort`（未完成优先 → 截止时间近 → 最近更新）；已完成默认收起。
- 状态：展开状态存 `PickerListState`（`_canvasPickerList` / `_chainPickerList`），面板重开保留；无可选任务时提示「所有任务都已在画布上」，无匹配时提示「没有匹配的待办」。
- 不改动：拾取仍走 `PlaceWithStepFamily`（全局画布）或 `ChainCanvasSheet.PlaceTask`（背纸），分步家族与落点规则不变。

## 展开态（纸张展开/折叠动画）

全局画布页与画布背纸各有一个展开钮（工具条「⤢ 展开画布」/ 背纸头部「⤢ 展开」），点击后纸面改为窗口大小、盖住其余纸（z60），再点折叠回原尺寸：

```
全局：BuildCanvasBody 工具条展开钮（MainWindow.xaml.cs:2507）→ ToggleCanvasExpand（:1006）
背纸：ChainCanvasSheet.ExpandBtn → ExpandRequested → ToggleChainExpand（:1038）
展开：StartUnfold（:1098）——纸面 Width/Height 立即改窗口大小、缩放恒 1，中心对齐；
      Clip=RectangleGeometry 从旧视觉矩形 RectAnimation 单段扩到整纸（FoldAnim :1213）
折叠：StartFold（:1143）——CaptureFoldGhost（:1156）把展开态纸面连内容渲染成 RenderTargetBitmap 压进 FlyLayer（z68、不命中），
      同帧 RestoreFolded（:1259）恢复 Width/Height + Clip=null + 缩放归 1（内容重排被快照盖住），
      PlayFoldGhost（:1180）快照以 FoldDurMs 等比收拢（k=min(基础宽/窗宽, 基础高/窗高)，中心不变）+ 后 45% 淡出，
      完成即 ReleaseFoldGhost（:1204）移除；AnimationsEnabled=false 时不截快照，直接落回折叠尺寸
布局：ApplyLayout（:549）展开分支刷新 Clip 基础矩形（活动动画覆盖基础值）；折叠期（_canvasFolding/_chainFolding）不干预该纸位姿
收尾：FinishCanvasFoldAsync(:1231)/FinishChainFoldAsync(:1245) 等 FoldSettleMs（FoldDurMs + 30ms，MainWindow.xaml.cs:124/:126）后清折叠标志 + RestoreFolded→ApplyLayout
      把小纸从窗口中心补间进槽位（PlaceSheet / PlaceDetail 均读 PaperMotion.CurrentDuration）
复位：切页（ViewSwitched）/ 关详情（HideDetailSilently:812）/ 换根任务（SyncDetailSheets:865）重置展开标志并 ReleaseFoldGhost
Esc：展开态优先折叠（OnPreviewKeyDown:4718），再走弹层/详情/当日纸优先级
防误触：背纸展开时画板内点击（卡片/连线/空白网格）不折叠——ChainCanvasSheet.IsBoardSource(:570) 判别命中来源
```

时长真源：`FoldDurMs` 读 `PaperMotion.CurrentDuration`（完全档 300ms / 极速档 150ms / 关闭档 0），`FoldSettleMs = FoldDurMs + 30`；改时长只动 `PaperMotion`，两处常量必须同源。

展开是**真实改尺寸**而非缩放 zoom：全局画布页身是 star 布局、背纸是 ScrollViewer，纸面变大即画板可用面积变大，卡片保持 158px 不放大。

两个方向的动画机制不同（2026-11-22 折叠改快照幽灵）：**展开用 Clip 矩形单段动画**（纸面已是最终尺寸，Clip 从旧视觉矩形敞开，缩放恒 1）；**折叠用展开态纸面快照**——Clip 收拢只裁切窗口，纸面内容（文字/按钮/卡片）在动画期间按展开态布局静止，收尾才瞬移到折叠态坐标（用户实测反馈），快照把整张展开态画面连内容一起等比收拢，尾段淡出交接给已就位的折叠态小纸。等比（ScaleX=ScaleY 同值）不违反旧坑点「非均匀缩放压扁文字」；快照保留透明通道（Pbgra32），纸缘外的桌面不被矩形遮住。
