# 日历视图

- 最后校验：2026-11-28
- 状态：已上线

## 1. 业务需求

- 使用角色：按天看安排的用户。
- 使用场景：切到日历纸，看台历式月视图；点某个日期，在右侧抽出一张「当日纸」列出当日待办。
- 解决的问题：把当日任务直接列在日历下方会挤压月格；点空日期就抽纸会平白多一层纸要收。
- 成功标准：月格有周末红、今日描边圈、任务点、假/班角标；点日期抽当日纸与详情级联；点空日期只提示不抽纸。

## 2. 入口与调用链

- 入口：纸堆主窗 `SheetCalendar`（ViewKey=calendar）→ `MainWindow.BuildCalendarBody`（代码构建月格；月份导航与日格分两行，日格随可用高度拉伸）。
- 月份导航：`_calMonthOffset` + `RoundNavButton`；wifi 手动刷新钮挂在台历红头右上角（`BuildWifiRefreshButton` → `SheetCalendar.HeadRightHost`）。
- 刷新链：点 wifi → `HolidayCalendar.ManualRefreshAsync(当年)`（一天一次额度）→ 成功失效日历缓存重建 / 已刷新过时 SnackBar 提示 / 失败红色感叹号；拉取中三段弧循环点亮（受 `AnimationsEnabled` 约束）。
- 预热链：`MainWindow.EnsureCalendarHolidaysAsync` 按有效期判断拉取，数据首次就位 → 失效日历缓存 + 重建一次（_holidayBadgeYears 每年至多一次）。
- 日格数据：`TaskListViewModel.TasksDueOn(date)`——任务按截止日归属，活动任务按 `IsFront` 前置门控，父子 Step 组折叠为当前步骤，未来日格不含已完成，重复任务未来日期虚拟展开。
- 抽纸链：`MainWindow.OnCalDayClick` → 已选日期 toggle 收回 / 空日期 SnackBar 不抽纸 / 其他日期换纸并收旧详情 → `TaskListViewModel.OpenDay`；末尾 `e.Handled=true` 防冒泡到中央纸兜底二次触发。
- 当日纸链：`DayDate` 变更 → `MainWindow.SyncDaySheet` → `FillDayPaper` → `DaySheet.SetHeader` + `BuildItemRow`（与列表纸同一构建器）。
- 关键分支：级联关闭兜底走隧道事件 + `ClickRoutesItself` 来源过滤；日历格 `Tag=DateTime` 被跳过，日期点击仍走 `OnCalDayClick`。
- 关键数据转换点：`HolidayCalendar.GetKind` 判定假/班，角标 `IsHitTestVisible=false` 不改变点击来源。

- 代码锚点：`src/easyTodo.App/MainWindow.xaml.cs:BuildCalendarBody`、`src/easyTodo.App/Views/DaySheet.xaml:SetHeader`、`src/easyTodo.App/Views/SheetView.xaml:SetCalendarMode`、`src/easyTodo.App/ViewModels/TaskListViewModel.cs:TasksDueOn`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/MainWindow.xaml.cs` | 月格与抽纸 | `BuildCalendarBody`、`BuildWifiRefreshButton`、`EnsureCalendarHolidaysAsync`、`OnCalDayClick`、`SyncDaySheet`、`FillDayPaper` | 假/班角标、wifi 挂红头、级联槽位 |
| `src/easyTodo.App/Views/DaySheet.xaml` | 当日纸 | `SetHeader`、`CloseRequested`、`LeftRequested` | 横线活页纸壳、行高 42px、阴影延迟 120ms 刷新 |
| `src/easyTodo.App/Views/SheetView.xaml` | 纸壳与红头 | `SetCalendarMode`、`HeadRightHost`、`RebuildPaperShape` | 双线圈、底板/底座/叠页；胶带与折角隐藏 |
| `src/easyTodo.App/ViewModels/TaskListViewModel.cs` | 当日查询 | `TasksDueOn`、`OpenDay`、`CloseDay`、`DayDate` | 重复虚拟展开、前置门控、当前步骤折叠 |
| `src/easyTodo.Core/Scheduling/HolidayCalendar.cs` | 节假日 | `GetKind`、`ManualRefreshAsync`、`EnsureYearAsync` | 落盘缓存 + 有效期判断 |

## 4. 数据流 / 关键流程

1. 进入日历纸 → `SetCalendarMode(true)` 切红台历头与二维外壳（底板、底座、叠页、双线圈）→ `BuildCalendarBody` 生成月格。
2. 每年首次进入按有效期预热节假日；数据就位后失效缓存并重建一次，角标随之出现。
3. 日格任务点来自 `TasksDueOn`：活动任务当前可做才显示、分步组只显示当前步骤、重复任务对未来日期虚拟展开（不落库）。
4. 点日期：已选 → 收回；空 → SnackBar 提示；有任务 → 抽当日纸，右侧每多一张纸前纸整体左移。
5. 当日纸行点击复用列表纸 `BuildItemRow` → `OnItemClick` → 详情按 Mode 路由；收回走 ✕/左箭头/Esc 末档。

## 5. 对外接口

- 服务：`TaskListViewModel.TasksDueOn` / `OpenDay` / `CloseDay`；`HolidayCalendar.ManualRefreshAsync`。
- 事件：`CloseRequested`、`LeftRequested`、`TasksChangedMessage`。
- 定时 / HTTP：无（节假日 API 由 `HolidayApiClient` 承担，见 [任务服务与视图](../任务服务与视图/README.md)）。

## 6. 配置与依赖

- 数据文件：holidays-cache.json（含 `lastManualFetch`，供 wifi 一天一次额度）。
- 依赖：`TasksDueOn` 复用列表口径；当日纸行构建器复用列表纸。
- 三方：官方节假日 API（失败降级内置/用户配置/周末判断）。

## 7. 已知限制与注意事项

- 不提供拖拽改期，也不纳入计划。
- 当日纸条目为独立构建、刷新走全量重建；当前任务量下不优化。
- 任务点上限 4 个，更多任务无溢出提示；月视图自绘 Grid，不显示农历。
- 假/班角标依赖官方数据：无数据年份不显示角标。
- wifi 刷新一天一次额度、跨会话持久于缓存文件；台历红头不再显示待办数量。
- 台历 3D 立体（faux-3D 俯视投影）已整体删除，理由与重估条件见关联决策。

## 8. 业务规则

- [INV-008](../../invariants.md) —— 烘焙阴影的白底必须与纸面轮廓同形（当日纸 `#day-loose` 轮廓）。
- [当日纸按当前步骤过滤](../../decisions/当日纸按当前步骤过滤.md) —— 日历任务点与当日纸只显示当前可做步骤。
- [级联关闭与空日期不抽纸](../../decisions/级联关闭与空日期不抽纸.md) —— 聚焦哪张纸其右侧全部收回；空日期只提示。

## 9. 设计理由

- [台历立体 faux-3D 内层变换](decisions/台历立体faux3D内层变换.md) —— 立体要么撑得比纸大、要么显得比纸小，最终回退二维。
- [多纸级联槽位与当日纸](../../decisions/多纸级联槽位与当日纸.md) —— 当日事项用独立纸承载，故有级联槽位规则。
- [纸壳三态手裁台历白板](../../decisions/纸壳三态手裁台历白板.md) —— 三种纸壳分别对应列表、台历与白板形态。

## 10. 已知坑点

- [纸身 ScrollViewer 吞冒泡事件级联只在头部生效](../../pitfalls/纸身ScrollViewer吞冒泡事件级联只在头部生效.md) —— 纸身滚动容器吃掉冒泡，级联关闭必须走隧道事件。
