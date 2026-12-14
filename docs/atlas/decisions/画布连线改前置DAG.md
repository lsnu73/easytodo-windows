# 画布连线改前置 DAG：连线手势写 PrerequisiteIds，前置校验放宽为任意两任务

- 状态：已采纳
- 关联约束：INV-013（修订）、INV-007（树约束不变）、INV-001（写路径经 TodoService）
- 关联坑点：无
- 关联决策：[2026-11-21-分步前置要求DAG与单父树分离.md](../features/分步任务与父子关系/decisions/分步前置要求DAG与单父树分离.md)（其「重新评估条件」被本决策触发）

## 背景

初版前置 DAG（easytodo.md 任务3）只有详情纸右键一个入口，画布连线仍写 ParentTaskId（单父树）。用户实测画布时提出「画布中不能给一个待办添加多个前置待办」并附参考图：全顶层任务 1→{4,3,2}→5 的 DAG，节点 5 收三条箭头显示「等 3 项」、4/3/2 各等 1 项、1 绿色可执行。这正是初版决策预留的重新评估条件（「用户要求画布拖线建前置 / 前置边进画布可视化时，重新审视兄弟-only 与画布不显示前置边两条限制」）。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：连线手势改写前置边（增量追加），树边只读展示历史画布链；前置校验放宽为任意两未删除任务 | 用户口径直接落地（一任务收多条前置）；画布成为跨树 DAG 编辑面；历史画布链不丢渲染；删除集清理/同步/闭包完成全部兼容 | 画布不再新建父子链（列表隐藏语义只对存量树边生效）；详情 rail 不画跨树前置边（只在画布可视） |
| B：连线按任务 Kind 区分语义（Step→前置 / Link→父子） | 保留两种创建入口 | 同一手势两种语义，用户不可预期；Kind=Link 卡片收不到前置，参考图场景（全顶层 Link 任务）依然失败 |
| C：保持连线=父子，画布另加「设前置」按钮/菜单 | 语义不变 | 多一次交互；与参考图「拖线即前置」直觉相悖；等 N 项 DAG 依然无法在画布表达 |

## 结论与理由

方案 A。关键口径：

- **连线手势 = 建前置边**：`CanvasViewModel.ConnectAsync` 增量追加（读目标现有 PrerequisiteIds + Append + `TodoService.SetPrerequisitesAsync` 整体校验写入）；重复拖同一条 → 纸条「这条连线已存在」；断开按边类型路由（树边解父子、前置边删该条前置）。
- **前置校验放宽**：删 TargetNotStep / TargetParentMissing / PrerequisiteNotStep / CrossParent 四条限制（枚举成员一并删除），保留自引用/重复/缺失/墓碑/环。理由：画布摆放的任务多为顶层（无父）且 Kind=Link，初版三条限制使参考图场景全部非法；跨树前置正是画布相对详情 rail 的价值（rail 是树局部视图，画布是全局 DAG 视图）。
- **「等 N 项」口径校准为直接前置 ∪ 父祖先链**：初版用传递闭包，参考图深链 1→{4,3,2}→5（全前置边）下 5 的闭包含 1 → 等 4 项，与图「等 3 项」矛盾；初版截图核对用例（4:{5,3,2}+父1 等 4）在两种口径下相等，无法区分——参考图是唯一能钉死口径的依据，故改直接口径，并新增 Deep_chain_counts_direct_prerequisites_not_closure 用例钉死。「连同前置一起完成」的完成集合仍用传递闭包（完成必须覆盖整个上游，两者口径不同、各司其职）。
- **卡片 DAG 版式**：白底圆角 12 + 阴影 + 可执行态薄荷绿（参考图），去便利贴磁贴/倾角；状态行「↳ 等 N 项」/「可执行 · 解锁 N 项」。连线分色：前置边浅灰（CanvasPrereqStroke）、树边保持马克笔蓝——两种边断开语义不同，视觉必须可辨。
- **画布移除清理镜像**：RemoveCardsAsync 原有父子连线双向清理镜像到前置边（只清两端都在画布上的边，画布外关系不动）。
- **列表前置门控（同日二次追加）**：用户实测反馈「今日待办纸里每个任务还是独立的，不是分步任务」——连线改前置后列表门控消失（旧画布链时代连线=父子会隐藏被连任务）。`TaskListViewModel.IsFront` 增加 `HasBlockingPrerequisites` 门控：直接前置未完成的任务从今天/明天/近7天/未定时纸隐藏（含 Kind=Step），完成前置后自动出现，计入既有 chainhide 尾提示（其文案「完成前置任务后自动出现」本就为此口径）；预览角标同步；当日纸/日历（TasksDueOn）当时刻意保持全量不门控，**该部分已于 2026-11-27 被 [当日纸按当前步骤过滤](当日纸按当前步骤过滤.md) 取代**。画布卡片「解锁 N 项」同步改树子 ∪ 直接后置去重数（原只数树子，画布 DAG 下恒 0）。
- **详情时间线平铺 DAG 视图（同日三次追加）**：用户实测「点击分步任务不显示时间线列表了」——连线改前置后画布 DAG 任务无树关系，`OpenDetail` 路由全落 TaskFields。路由扩展 + `DetailViewModel.BuildDagTimeline`：有后置=下游视图（自身+传递后置），汇点=上游视图（前置闭包，自身殿后），`DagLayerOrder` 前置就绪分层（环兜底收敛）；车道取近似（每层首个走主干）——git-graph 图道是树形绘制模型，平铺 DAG 的汇聚/分叉以层近似表达；经典分步树走原 BuildStepTimeline 零变化。
- **背纸 DAG 平铺投影（同日四次追加）**：用户实测「切换到画布只显示分步任务的第一个待办」——背纸 SetData 树形 DFS 只剩根卡。扩展为与详情时间线 BuildDagTimeline 同口径（有后置=下游视图 / 汇点=上游视图）；分层排序与反向闭包下沉 Core（`PrerequisiteGraph.LayerTopologicalOrder` / `TransitiveDependents`）供两处共用，防口径漂移。
- 跨父前置的边界：`TopologicalOrderChildren` 的层就绪判定对兄弟集合外的前置视为满足（不参与兄弟排序，只门控完成）；详情 rail 的 TimelineEdges 只登记同级前置边——跨树边不进 rail，避免连线跨层纠缠，画布承担其可视化；顶层画布 DAG 的详情时间线由 BuildDagTimeline 平铺承载（见上）。

## 修订缘由

- 当日纸/日历不再保持全量展示，改为按当前步骤过滤；见 [当日纸按当前步骤过滤](当日纸按当前步骤过滤.md)。本决策其余前置 DAG 口径不变。

## 相关功能代码

- 功能文档：[atlas/features/画布视图/README.md](../features/画布视图/README.md)、[atlas/features/分步任务与父子关系.md](../features/分步任务与父子关系/README.md)
- 核心文件：`src/easyTodo.App/ViewModels/CanvasViewModel.cs`（ConnectAsync 写前置边）、`src/easyTodo.Core/Relations/PrerequisiteGraph.cs`（放宽后校验）、（直接前置口径计数）、`src/easyTodo.App/MainWindow.xaml.cs`（两类边渲染）

