# 图道车道改线路驱动：迁移 NextTodo rail.ts，边重新驱动绘制

- 状态：已采纳
- 关联约束：无（视觉版式，不涉及业务规则；INV-001/INV-013 写路径不变）
- 关联坑点：无（复用既有坑点结论：未 Loaded 元素 TransformToVisual、WPF 本地值压过样式触发器均未触碰）
- 关联决策：[2026-11-21-分步时间线图道版式.md](分步时间线图道版式.md)（其重新评估条件「需要并行展示的多条副车道」被本决策触发，绘制模型翻案）

## 背景

车道驱动版式（同日四次重做）实测暴露可读性缺陷：用户给出图1（画布 DAG，开会 →{完成,测试,睡觉}，参考图1 三条扇出箭头）与图2（时间线渲染）。现行规则「每层首个走主干、其余副车道段内竖连」把第 2/3/4 行画成首尾相连的串行链，看起来像 1→2→3→4 顺序执行的链表——同级分支的并列关系完全不可见。根因：车道驱动按**行序**决定主干/副车道，副车道节点之间画的是「上一个副车道节点 → 下一个副车道节点」的竖线，视觉上就是顺序链。

用户找到 NextTodo（开源待办软件，MIT）的 apps/web/src/domain/rail.ts 要求迁移。该方案正是 git-graph 参考图（1→{4,3,2}→5）的绘制模型：**每条依赖边画一条完整路径**（起点圆心 → 弯入车道 → 沿车道竖直下行 → 弯入终点圆心），扇出边（一任务多后置）合成一条线从起点直落到最后一个后置行、中途逐个弯出——主干贯穿 + 逐个分叉弯，兄弟关系一目了然。

值得注意的是：四次重做弃边驱动的两个理由（多条边交叉时弧线扇开；缩进改变圆圈列、连线与圆心错位）恰好被 rail.ts 的**车道分配算法**解决——逐行贪心把任务落在「结束于此行的最左车道」并释放车道，弯只在「任务列 ≠ 线车道列」时出现且被限制在圆点上下半行缓冲区内；4 种共享策略取交叉最少者，宁可多开车道也不让弯横穿别的线（其 rail.test.ts 用例 5 钉死）。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：迁移 rail.ts 线路驱动——Core 移植 place/crossings/join，ViewModel 出列号与边车道，视图逐边画完整路径；超限回退现行车道驱动 | 分支并列关系可读（用户痛点直接解决）；算法下沉 Core 可单测（9 用例镜像其 rail.test.ts）；两条时间线（树形/平铺 DAG）共用同一布局 | 图道不再按行序近似（树形分支的「主干贯穿感」由边数据决定，边数据缺失时退化）；rail 宽度随车道数加宽（最多 3 条）挤压标题区 |
| B：保持车道驱动，只加多车道避让（每分支一条副车道） | 改动小 | 副车道仍是「段内竖连」的串行形态，链表误读不解决；多车道避让等于重造 rail.ts 的交叉优化 |
| C：换节点缩进/颜色等纯视觉方案区分层级 | 零算法改动 | 顺序链的连线语义不变，用户实测已证明视觉层级无法对抗连线形态 |

## 结论与理由

方案 A。关键口径：

- **边重新驱动绘制**（翻案四次决策的「图道不再按边绘制」）：`TimelineEdges`（树边 + 同级前置边 / DAG 前置边）从纯数据面变为布局与绘制的输入。树边父→子 + 同级前置边一起进布局——树结构由边表达而非行序推断。
- **算法下沉 Core**（`RailLayout.Layout`，仿 LayerTopologicalOrder 下沉防口径漂移的先例）：行序 id 列表 + 边列表 + maxLanes → `{Lanes, Col, Lane, Crossings}` 或 null。只输出列号索引，几何常量（行高 76/列距 36/圆心 x=18+列×36）留在视图层。忠实移植 rail.ts：place 逐行贪心（任务落「结束于此行的最左车道」并释放；该行开始的线非汇入优先、终点行近者优先，第一条非汇入线继承任务列直落）、4 种 lineOf 共享策略（扇出共享/扇入共享两两组合）、crossings 交叉计分选优、超限剪枝返回 null。反序边（UpdatedAt 兜底序下可能出现「前置在后」）防御性跳过。
- **统一入口 ApplyRailLayout**：树形 BuildStepTimeline 与平铺 DAG BuildDagTimeline 两条 builder 先给回退近似列（树 `lane‖i>0`、DAG 层内 `within>0`，仅 0/1 列），布局成功后用 with 覆盖 RailColumn——回退画法与新画法共用同一数据通道，RailColumn 彻底取代 OnLane 布尔。
- **车道上限 3 + rail 宽度自适应**（用户选定）：行模板列宽绑定 VM RailGridWidth（GridLength，ApplyRailLayout 按车道数算 `18 + (lanes-1)×36 + 18`，失败复位 70）；`RailCanvas.Width` 由视图同步调（画线容器自身）。**列定义在行模板内每行一份**，外层叠放 Grid 无列定义——不能经父级直调（越界实锤见 [../pitfalls/2026-11-22-图道列宽在行模板内父Grid取列定义越界.md](../features/任务详情/pitfalls/图道列宽在行模板内父Grid取列定义越界.md)）。超限/无边回退现行车道驱动画法（尾梢保留；新模式按 NextTodo 不画尾梢）。
- **几何按行高 76 等比适配** rail.ts 原式（行高 64）：缓冲 32→38、直行 12→14、控制点 20/24→24/28；出弯/入弯只在「任务列 ≠ 车道列」时出现。
- **颜色改按源节点状态**（原按上端节点逐段）：done/free=青绿 #1D6B5C、wait=灰 #B9C2BD，对应 NextTodo live（源 ready=主色）；灰线先画、青绿后画置顶——共享车道重叠段活动线可见（NextTodo sort by live）。
- **范围**：树形与 DAG 平铺两条时间线都换（用户确认——经典分步树有一模一样的链表误读问题）；画布背纸/全局画布的分层布局是另一套，不动。
- 重新评估条件：车道上限 3 不够用（嵌套深图频繁回退）、或需要完整多车道交叉避让时，放宽 maxLanes 或引入全局最优布局。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/任务详情.md](../features/任务详情/任务详情.md)、[atlas/features/分步任务与父子关系.md](../features/分步任务与父子关系/分步任务与父子关系.md)
- 核心文件：`src/easyTodo.Core/Relations/RailLayout.cs`（算法 + 9 单测 `tests/easyTodo.Core.Tests/RailLayoutTests.cs` 镜像 rail.test.ts）、`src/easyTodo.App/ViewModels/DetailViewModel.cs:ApplyRailLayout`（ApplyRailLayout）、`src/easyTodo.App/Views/DetailSheet.xaml.cs:RebuildRail`（RebuildRail / DrawRailPaths / DrawRailLaneFallback）
- 参考实现：NextTodo apps/web/src/domain/rail.ts（MIT），视觉规格 `docs/ui.md#轨道`
