# 纸堆主界面

<!-- 生成约束：所有二级标题原样保留，禁止重命名、合并、删除或调序；某节不适用时保留标题，正文写「空」并一句话说明原因。 -->

- 最后校验：2026-12-13
- 状态：已上线

<!-- 本文件是 features/纸堆主界面/ 的正文。同目录 invariants.md、decisions/、pitfalls/、map.md 放该功能专属的规则、理由、坑与隐性依赖；被多个功能共用的条目在顶层 invariants.md、decisions/、pitfalls/。 -->

## 1. 业务需求

- 载体：木纹桌面 + 七张可切换纸张（今天 / 明天 / 近7天 / 日历 / 画布 / 未定时 / 已删除）；纸堆态只露预览，点击换到中央。
- 抽纸级联：点任务右侧抽出详情纸；点时间线节点再抽一张节点详情纸；日历点日期抽一张当日纸。右侧每多一张纸，原先的纸整体左移让位（级联槽位；2026-11-21 起四纸态不缩纸，空间靠相邻纸重叠 ≤1/2 换取）；时间线纸与画布背纸上下重叠，背纸只露头部条，点头部交换前后。
- 撤销纸条：底部只在操作后显示撤销纸条，不显示常驻提示文字。
- 逾期分类（2026-12-12）：逾期不再把时间芯片染红；今天/近7天纸把未完成且已过展示时间的任务移到顶部「逾期」组，时间芯片保持普通样式。
- 分类组头（2026-12-13）：列表内的「逾期」「今天」「已完成」等分类标题在 42px 组头内垂直居中，不再贴顶。
- 删除范围：列表删除有传递后置的待办时先弹 `StepDeleteDialog` 选择范围；选择「连同后置删除」后撤销纸条一次恢复整批（2026-12-09）。已删除纸页脚提供「清空已删除」按钮（🗑，悬停变红），点按物理清理当前全部墓碑，规则见 [任务服务与视图](../任务服务与视图.md)。
- 添加待办：改用主窗中央输入区，支持时间解析、日期选择、标题与细节、AI 拆解和可改绑快捷键，详见 [添加待办](../添加待办.md)。
- 标题栏：顶部自绘标题栏（2026-11-20 起替代铜牌和系统标题栏），不再显示软件名。
  - 左侧：无外框的同步芯片、三档动画、通知和设置图标，统一垂直居中在同一水平线，随窗口宽度自适应收纳。
  - 同步芯片：显示真实阶段（等待配对 / 上次同步 HH:mm / 正在连接 / 同步中 / 已离线等），不加「同步模型 ·」前缀。
  - 中央：搜索框，搜待办项；资料卷打开时只切换占位文案与设置条目检索数据源，搜索框不移宿。结果默认只列未完成，按「未完成优先 → 截止时间近 → 最近更新」排序，超出 8 条与已完成条数在弹层底部提示行给出并可直接展开。
  - 右侧：最小化 / 最大化 / 关闭为 46px 宽无边框满高按钮。
- 设置资料卷：标题栏设置图标开合；四卷资料从按钮处抛出，一张居中内联编辑、三张预览；背景不压暗只吞点击；点空白 / Esc 不收回。
- 视觉：保留纸面噪点、横线纸、胶带、常规字体与纸张过渡动画；2026-11-18 v1.3 起纸壳分态——手裁纸感（已删除）、台式日历（日历）、白板（画布）、横线活页纸（今天 / 明天 / 近7天 / 未定时），见「复刻清单」。
- 记下到其他纸：用户原话「记下」时若截止时间不在当前纸范围（任务7），放小纸条飞向目标纸张动画 + 「已记到 X 纸」纸条。
- 页面切换：2026-11-26 起改用当前层数字直达——待办层切七张待办纸，设置层切四卷资料；同层数字唯一、跨层可复用。`Ctrl+Alt+A` 在显示主窗与收进托盘之间切换。

## 2. 入口与调用链

```
App.OnStartup → Host/DI → MainWindow(TaskListViewModel)
  ├─ 自绘标题栏（2026-11-20，替代铜牌）：WindowChrome（MainWindow.xaml:18，普通 CaptionHeight=38 / 最大化 44 / GlassFrameThickness=0 / UseAeroCaptionButtons=false / 缩放边框 8）+ TitleBar 视觉层
  │     ├─ 左侧：同步芯片（无外框；循环箭头 SyncIcon + SyncChipText ← SyncStatusText.Format / ApplySyncState；点击 OnSyncChipClick 立即同步，点击后箭头旋转一圈）+ 三档动画分段控件（OnAnimModeClick → AnimationMode，关闭/极速/完全）+ 通知按钮（OnNotificationClick → 通知中心；未读角标在图标右上方）+ 设置图标（OnSettingsClick → ToggleSettings）
  │     │     左侧控件均无外框；动画、通知与设置按钮统一 26px 高，图标用固定尺寸 + Stretch 居中在同一水平线；按钮文字改为悬停 ToolTip
  │     ├─ 右侧：最小化 / 最大化-还原 / 关闭，46px 宽、无边框、满高按钮（高度随标题栏 38/44）；图标随 StateChanged 切换
  │     ├─ 标题带内交互元素须 WindowChrome.IsHitTestVisibleInChrome="True"；空白区拖拽/双击最大化由 CaptionHeight 提供
  │     └─ 画布展开态收标题栏（UpdateExpandedChrome :1065）并联动 WindowChrome.CaptionHeight=0；最大化时标题栏 44px、内容下移 6px 安全内边距，右侧按钮用反向 margin 抵消该内边距以保持与标题栏等高
  ├─ 级联关闭（R4，构造函数注册，全部隧道事件 PreviewMouseLeftButtonDown）
  │     ├─ 中央纸 sv.PreviewMouseLeftButtonDown（MainWindow.xaml.cs:171）→ 空白点击收右侧全部（CloseDetail+CloseDay）
  │     ├─ DayPaper.PreviewMouseLeftButtonDown（:159）→ 空白点击收详情；✕ CloseRequested（:152）连带收详情
  │     ├─ DetailPaper/ChainCanvasPaper.PreviewMouseLeftButtonDown（:187/:188）→ OnChainPaperFocusClick（:751）收节点详情纸
  │     └─ ClickRoutesItself（:766）来源过滤：任务行/完成圆/日历格/画布卡片/节点/连线/按钮/输入框/滚动条按 Tag/DataContext 识别，跳过级联交给控件自身路由
  │           纸身是 ScrollViewer，会吞掉冒泡 MouseLeftButtonDown——兜底必须走隧道（INV-010）
  ├─ 窗口 resize（MainWindow.xaml.cs:341）
  │     └─ _resizeLayoutQueued 合并多次 SizeChanged 到 DispatcherPriority.Render；每轮最多一次 ApplyLayout(animate:false) + UpdateTitleBarLayout，不重启动画、不挂 BitmapCache
  ├─ MainWindow.ApplyLayout（MainWindow.xaml.cs:475）
  │     ├─ Slots/MSlots 槽位（:39/:51，今天与日历槽位已互换）+ sc 缩放 + 纸张 Rotate/Scale 动画（PaperMotion.CurrentDuration，完全档 300ms、极速档 150ms、关闭档直接落位）
  │     ├─ paperCount（:371）= 当日纸? + 详情纸? + 节点详情纸?（dual = Back 栈根 ShowTimeline 且当前≠根）
  │     │     中央纸左移档位 cScale（:379）：1 纸 .95；2 纸及以上 .90（2026-11-21 起四纸态不再缩到 .80）
  │     ├─ 级联槽位 cascade（:494）：右锚定，k=1 右缘单槽 / k=2 前槽-.02w+右槽.27w / k=3 CascadeThree（:573）
  │     │     2026-11-21 起三档同缩放 .95 不缩纸（任务6）：当日纸↔分步纸重叠 ≤ 半张渲染宽（槽距 ≥ rw/2），
  │     │     分步纸↔节点详情纸 ≤ .24w 铺开；槽位按 当日纸→详情纸→节点详情纸 顺序分配；z 36/40(背38)/45，右纸压左纸露边
  │     ├─ chainMode（:519）：时间线纸/画布背纸按 _chainCanvasFront 分前后槽位；2026-11-20 起背纸**上下重叠**——同水平位旋转 0°，只向上露出自身头部条（BackHeadH=68，:538；点露出的头部 = 交换前后），见 [任务详情](../任务详情.md)
  │     ├─ 级联左侧导航：UpdateLeftTargets 为当日纸、根详情纸、画布背纸和节点详情纸设置左侧目标；根详情纸/画布背纸收起右侧纸，当日纸回到中央纸，节点详情纸走返回栈
  │     ├─ 画布展开态（:389 全局 / :449 起背纸 _chainExpanded 分支）：占满窗口 z60；折叠期（_canvasFolding/_chainFolding）不干预该纸位姿
  │     ├─ 右侧纸 PlaceDetail（:629，打开/关闭均使用 PaperMotion.CurrentDuration，旋转 + 缩放 + 透明度；四纸共用）
  │     └─ mob = Width < 760（:364）：只显示一张右侧纸；chainMode 下按 _chainCanvasFront 选择时间线或画布，收窄窗口不复位前纸标志
  ├─ 纸张阴影刷新（SheetView / DaySheet / DetailSheet / ChainCanvasSheet）
  │     └─ 尺寸或轮廓变化 → PaperShadowUpdater.Update(defer:true) → 停止变化 120ms 后 UpdateShadow → ArtBrushes.PaperShadow；缩放期间旧阴影随纸面拉伸
  ├─ TaskListViewModel.Refresh（ViewModels/TaskListViewModel.cs:105）
  │     └─ 五视图查询 → IsFront 前置过滤（:258）→ Items / OverdueItems / CompletedItems / PreviewCounts；逾期活动行按 OverdueGroupPolicy 移入 OverdueItems（2026-12-12）；未定时纸折叠父子 Step 组为当前步骤（:178，2026-12-06）；分步行附「i/N」序号芯片（树步骤=兄弟 TopologicalOrderChildren、前置链成员=连通闭包×LayerTopologicalOrder，均与时间线行序同源，2026-11-22）
  │     └─ TasksChangedMessage 处理器先切回 UI 线程（详情纸防抖保存、同步回拉会在后台线程广播）
  ├─ RefreshAllSheets（MainWindow.xaml.cs:1133；ListRefreshed → OnListRefreshed :1131 同步 Invoke）
  │     ├─ UpdateHeaders（:1144）：纸堆预览计数 + 中央头部文案（台历红头 Count 为空，任务9）+ 台历红头/白板蓝头切换（SetCalendarMode/SetWhiteboardMode）
  │     ├─ BuildBodies：列表 / 日历 / 画布页身重建（按 (视图,DataVersion) 缓存复用）；日历构建时预热该年官方节假日数据（EnsureCalendarHolidaysAsync :2012，数据首次就位重建一次绘制假/班角标，见 [日历视图](../日历视图.md)）
  │     ├─ 已删除纸页脚 BuildTrashFooter（2026-12-08）：🗑「清空已删除」按钮悬停转红，点击 → `TaskListViewModel.ClearDeletedAsync` → `TodoService.PruneTombstonesAsync(TimeSpan.Zero)` 物理清理当前墓碑
  │     ├─ 根时间线开着 → ChainCanvasPaper.SetData 刷新画布背纸
  │     └─ 当日纸开着 → FillDayPaper 重建当日任务行
  ├─ Detail PropertyChanged → SyncDetailSheets（:655）：两张详情纸 DataContext 的唯一分配点（换根任务/关详情时一并收背纸放置面板 CloseChainPicker）
  │     └─ SwapChainSheets（:717）/ OnBackPaperEdgeClick（:731）：时间线 ⇄ 画布背纸交换（点露出的头部同效；背纸放置面板开着时让路），见 [任务详情](../任务详情.md)
  ├─ DayDate PropertyChanged → MainWindow.SyncDaySheet（:679）→ FillDayPaper（:686，复用 BuildItemRow :1364，点击行为同列表）
  ├─ 画布展开/折叠：ToggleCanvasExpand（:796）/ ToggleChainExpand（:828）→ StartUnfold(:871) Clip 矩形单段动画（缩放恒 1）/ StartFold(:914) 展开态纸面快照等比收拢 + 尾段淡出（FoldDurMs 读 PaperMotion.CurrentDuration），见 [画布视图](../画布视图/README.md)
  ├─ 详情纸 DetailSheet.xaml → DetailAction → MainWindow.OnDetailAction（:3910）
  │     └─ 作文纸字段/打分/划线 + 时间线四形态，见 [任务详情](../任务详情.md)
  ├─ 列表行删除（OnDeleteClick :3604）：重复任务先 RecurrenceDeleteDialog；有传递后置时 StepDeleteDialog 选择范围
  │     → TaskListViewModel.DeleteAsync(id, includeDependents) → MarkLastDeleted 记录单条或整批墓碑
  ├─ 撤销纸条（UndoAsync :3676）：有整批目标时 RestoreAsync(ids) 一次恢复，否则恢复单条；详情纸开着且目标在集合内时 ClearDeleted 复原
  └─ 键盘（OnPreviewKeyDown :3854）：录键位期间整段让路 → 搜索弹层 ↑/↓ 与 Enter 窗级兜底 → 可改绑动作命中（search.focus / task.create / settings.toggle / app.show / 画布 delete·remove；task.create :3910，默认空格，列表纸打开中央输入区，画布打开放置面板）→ 当前层页面数字直达 → Esc 链；RootGrid 可聚焦，点击非纸张区域或关闭输入区后焦点回到 RootGrid，保证快捷键不依赖纸张焦点
```

```
标题搜索框（easytodo.md 任务1，2026-11-21；2026-12-09 候选口径与底部提示行）
  MainWindow.xaml TitleBar 中央 SearchHostBar → TitleSearchBox（src/easyTodo.App/Views/TitleSearchBox.cs:26，纯代码 Border+Popup）
  构造接线（MainWindow.xaml.cs:303-304）：QueryChanged → OnSearchQueryChanged（:4040）/ ResultActivated → OnSearchResultActivated（:4078）
    ├─ 待办模式（资料卷关）：_vm.AllTasks() 标题包含匹配（TaskSearchOrder.MatchesTitle）
    │     默认只取未完成（TaskStatus.Active）；TaskSearchOrder.Sort 排序（未完成优先 → 截止时间近 → 最近更新），取前 8
    │     点击/Enter → ViewForDue 推导归属纸 → SwitchView（若不同）→ OpenDetail
    ├─ 底部提示行（SearchFooter，TitleSearchBox.cs:16；不参与 ↑/↓ 高亮与 Enter 激活）：
    │     结果池超过 8 条 →「还有 N 条，继续输入缩小范围」；有已完成且尚未展开 →「已完成 N 条，点击展开」
    │     点击展开把 _searchCompletedOpen 置 true 后重跑本次检索；查询清空时复位为 false
    ├─ 设置模式（资料卷开，OnSettingsOpened :3943 切占位「搜索设置项…」）：SettingsDocumentsOverlay.MatchEntries（:765）
    │     按设置条目匹配取前 8，按分类分组 → 点击 ShowCategory（:717）把该卷换到中央；不挂底部提示行
    ├─ 键盘导航（2026-11-24 修复）：↑/↓ 逐条高亮 + Enter 激活统一在 TitleSearchBox.HandleNavKey（:199），
    │     两个入口调用——主窗窗级隧道（MainWindow :4739）+ 弹层根元素隧道（TitleSearchBox :191，Popup 是独立 HWND 窗级隧道够不到）
    │     → 焦点在输入框/弹层/别处都能选；SetResults 时默认高亮第 0 条（:260），鼠标悬停同步高亮（BuildRow MouseEnter :332）
    ├─ 弹层宽度绑定搜索框 ActualWidth（2026-11-21 实测口径「与搜索框一致」，标题栏内随窗口自适应 clamp 180-320 同跟）
    ├─ 主窗 Deactivated（:306）→ CloseResults——弹层是独立 HWND（StaysOpen=True），失焦即收不浮在别的软件之上（2026-11-21 实测口径）
    └─ 外部点击自收：RootGrid PreviewMouseLeftButtonDown（OnRootPreviewMouseDown :4100）+ IsInWindowSubtree（:4120）——可视树上溯根非 Window
          （PopupRoot）= 弹层子树放行，只收真外部点击（INV-012 同款判定）；Esc 在全局 Esc 链最前清字/收弹层
  搜索框常驻标题栏，不再随设置开合移宿（2026-11-23 资料卷改版；INV-009 该场景终结，双模式切换只改占位文案与检索数据源）
  候选匹配与排序由 TaskSearchOrder（src/easyTodo.App/Infrastructure/TaskSearchOrder.cs）唯一提供，画布放置面板共用同一份口径

设置入口（easytodo.md 任务2 → 2026-11-23 资料卷改版，2026-11-26 数字直达）
  见 [设置资料卷.md](../设置资料卷.md)：标题栏「设置」钮（OnSettingsClick :3925 → ToggleSettings :3928，以按钮中心为抛出起点）
    → SettingsDocumentsOverlay（src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:270，z62 常驻 RootGrid）四卷摊桌 + 中央内联编辑
    → 开合事件 OnSettingsOpened/Closed（:3943/:3952）只切搜索框占位与残留查询；背景透明命中遮罩不压暗、只吞点击
    → 点空白/Esc 不再收回资料（用户定案）；数字直达按 _settingsDocs.IsOpen 选择当前层（:4801-:4819）
    → 「打开完整设置」出口已移除，旧 SettingsWindow/SettingsView 代码已于 2026-11-27 删除

记下越界飞纸条（easytodo.md 任务7；2026-11-28 落点动画调整）
  TaskListViewModel.AddFromDraftAsync（:310）→ VisibleOnCurrentPaper（:328）判定截止时间是否落在当前纸范围
    └─ 越界 → TaskAddedOutOfRange（:308，目标纸=ViewForDue）→ MainWindow.FlyStripToSheet（:3593）：
          先出纸条「已记到『明天』纸」→ 延迟 DispatcherPriority.Loaded 执行 FlyStripRun（:3605）
          （中央输入区在添加后关闭，坐标动画仍延迟到 Loaded，并判 IsLoaded）
          FlyStripRun：素纸条宽高 = 输入区标题框 ActualWidth/Height 的 1.5 倍，无文字；
          从输入区飞向目标纸堆槽位（完全档 560ms Snack 缓动，极速档减半，关闭档不播）+ 面积随飞行距离反比收缩 + 淡出
          → 到达后 SheetView.PlayFlip（SheetView.xaml.cs:259）：目标纸张内部 Root 绕垂直轴翻转一周
          （ScaleTransform.ScaleX 1 → -1 → 1，完全档 907ms，极速档减半，关闭档不播）
```

`TaskListViewModel.SwitchView`（ViewModels/TaskListViewModel.cs:228）会先清空详情与当日纸并触发 `ViewSwitched`；主窗收到后直接隐藏右侧纸，不播放收回动画（设计文档 §7.3）。

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/MainWindow.xaml(.cs)` | 主窗：标题栏、桌面与纸张、布局引擎、级联关闭、页身构建、键盘分发 | `ApplyLayout`、`UpdateTitleBarLayout`、`UpdateExpandedChrome`、`ClickRoutesItself`、`BuildBodies`、`RefreshAllSheets`、`SyncDetailSheets`、`OnSearchQueryChanged`、`OnPreviewKeyDown` | 本功能最大文件；级联兜底必须挂隧道事件（INV-010）；resize 合并到 Render 且强制无动画 |
| `src/easyTodo.App/Views/TitleSearchBox.cs` | 标题搜索框控件（纯代码 Border+Popup） | `HandleNavKey`、`SetResults`、`SearchFooter` | 弹层是独立 HWND，导航需窗级 + 弹层双隧道；外部点击自收须放行弹层子树（INV-012） |
| `src/easyTodo.App/Infrastructure/TaskSearchOrder.cs` | 搜索框与画布放置面板共用的候选口径 | `MatchesTitle`、`Sort` | 改匹配/排序只改这里，勿在调用方另写 `Contains`/`OrderBy` |
| `src/easyTodo.App/Views/TaskComposerOverlay.xaml(.cs)` | 中央添加待办输入区 | `OnTitleTextChanged`、`SplitOverflow` | 详见 [添加待办](../添加待办.md)；标题截断禁止在输入事件栈内同步改 Text（INV-025） |
| `src/easyTodo.App/ViewModels/NewTaskDraft.cs` | 添加待办输入数据 | — | 标题、细节、截止时间、提醒与重复规则 |
| `src/easyTodo.App/Views/SettingsDocumentsOverlay.cs` | 设置资料卷（取代已删除的 EnvelopeOverlay） | `Toggle`、`MatchEntries`、`ShowCategory` | 四卷抛出/飞回 + 中央内联编辑 + 设置条目检索；详见 [设置资料卷](../设置资料卷.md) |
| `src/easyTodo.App/Services/HotkeyService.cs` | 快捷键动作表、匹配、改绑落盘、系统级热键 | `Actions`、`Matches`、`Bind`、`RegisterGlobals` | 详见 [快捷键](../快捷键.md) |
| `src/easyTodo.App/Services/PageNavigationService.cs` | 当前层页面数字直达 | `Targets`、`FindByKey`、`Bind` | 七张待办纸与四卷资料的默认数字、同层冲突校验；详见 [快捷键](../快捷键.md) |
| `src/easyTodo.App/Views/SheetView.xaml(.cs)` | 单张纸：纸堆预览、中央头部、四态纸壳、落点翻转 | `SetCalendarMode`、`SetWhiteboardMode`、`ApplyLooseLeafMode`、`ApplyTone`、`RebuildPaperShape`、`PlayFlip` | 阴影烘焙必须传同一冻结轮廓（INV-008） |
| `src/easyTodo.App/Views/DaySheet.xaml(.cs)` | 当日纸 | `RebuildPaperShape` | 活页纸壳同列表纸，任务行由主窗注入；见 [日历视图](../日历视图.md) |
| `src/easyTodo.App/Views/DetailSheet.xaml(.cs)` | 详情纸 | — | 作文纸字段/打分/划线 + 时间线/链/步骤 + ⇄画布切换钮；见 [任务详情](../任务详情.md) |
| `src/easyTodo.App/Views/ChainCanvasSheet.xaml(.cs)` | 画布背纸 | `SetData` | 子树画布投影；见 [画布视图](../画布视图/README.md) |
| `src/easyTodo.App/ViewModels/TaskListViewModel.cs` | 视图切换与五视图数据 | `Refresh`、`SwitchView`、`IsFront`、`OverdueItems`、`AddFromDraftAsync`、`ClearDeletedAsync`、`RestoreAsync` | `DataVersion` 驱动 body 缓存失效；任务变化广播切回 UI 线程刷新；`ViewForDue` 推导记下越界目标纸 |
| `src/easyTodo.App/ViewModels/DetailViewModel.cs` | 详情字段编辑与时间线集合 | `RefreshCollections`、`ReloadExternalFields` | 故意不整体重建（保输入焦点）；任务变化广播切回 UI 线程；详见 [任务详情](../任务详情.md) |
| `src/easyTodo.App/ViewModels/TaskItemViewModel.cs` | 条目芯片 | `stepidx`、`time` | 分步序号「i/N」；时间芯片不再产生逾期红色 |
| `src/easyTodo.App/Infrastructure/CubicBezierEase.cs` | 纸张/撤销纸条贝塞尔缓动 | — | — |
| `src/easyTodo.App/Infrastructure/PaperShadowUpdater.cs` | 纸张阴影延迟刷新 | `Update` | 尺寸变化合并为最后一次任务，停止变化 120ms 后重烘 |
| `src/easyTodo.App/Infrastructure/ArtBrushes.cs` | 噪点/桌纹/纸壳轮廓/活页纸组与阴影烘焙 | `PaperOutline`、`LooseLeafPitch`、`PaperShadow` | `PaperShadow` 的 shape 参数决定阴影是否与轮廓同形 |
| `src/easyTodo.App/App.xaml(.cs)` | 色板/字体/标题栏按钮样式 + Host 组装 + 主窗显隐 | `TitleBarButton`、`TitleBarSegmentButton`、`ToggleMainWindow`、`ShowMainWindow` | DI、启动自动检查与全局异常日志安全网 |

## 4. 数据流 / 关键流程

1. **切纸（页面数字直达）**：裸数字 → `PageNavigationService.FindByKey` → 主窗按当前层（`_settingsDocs.IsOpen` 决定设置层/待办层）路由 → `TaskListViewModel.SwitchView`（清详情与当日纸并发 `ViewSwitched`）→ 主窗静默隐藏右侧纸 → `Refresh(dataChanged:false)` → `RefreshAllSheets` → `BuildBodies` 按 (视图, DataVersion) 命中缓存复用 → `ApplyLayout` 落位。
2. **抽右侧纸（级联）**：点任务行 → `OpenDetail` → `Detail` PropertyChanged → `SyncDetailSheets`（两张详情纸 DataContext 的唯一分配点）→ `paperCount` +1 → `ApplyLayout` 重排槽位并由 `PlaceDetail` 播放动画，原纸左移让位；点纸面空白 → 隧道兜底 → `ClickRoutesItself` 过滤交互子元素 → 收该纸右侧全部。
3. **记下越界**：`AddFromDraftAsync` → `VisibleOnCurrentPaper` 判定截止时间是否落在当前纸 → 越界发 `TaskAddedOutOfRange`（目标纸由 `ViewForDue` 推导）→ `FlyStripToSheet` 先出「已记到 X 纸」纸条 → 延迟到 `DispatcherPriority.Loaded` 执行 `FlyStripRun` 并判 `IsLoaded` → 目标纸 `SheetView.PlayFlip` 绕垂直轴翻转一周。
4. **删除与整批撤销**：`OnDeleteClick` → 重复任务先 `RecurrenceDeleteDialog` → 有传递后置时 `StepDeleteDialog` 选范围 → `DeleteAsync(id, includeDependents)` → `MarkLastDeleted` 记录单条或整批墓碑 → 底部撤销纸条 `UndoAsync` → `RestoreAsync(ids)` 按服务返回的墓碑集合一次恢复整批。
5. **标题搜索**：`TitleSearchBox.QueryChanged` → `OnSearchQueryChanged` → `TaskSearchOrder.MatchesTitle` + `Sort` 取前 8（默认只列未完成）→ `SetResults` 渲染结果与底部提示行 → ↑/↓ + Enter 经双隧道 `HandleNavKey` 激活 → `ViewForDue` 推导归属纸 → `SwitchView`（若不同）→ `OpenDetail`。
6. **逾期分类**：`TaskListViewModel.Refresh` 构造行时用 `OverdueGroupPolicy.Belongs` 判定活动且已过展示时间的任务 → 加入 `OverdueItems`（不进 `Items`）→ `BuildListBody` 在今天/近7天纸顶部先渲染「逾期:」组头与行 → 空态判断同时检查 `Items`、`OverdueItems` 与 `CompletedItems`。

## 5. 对外接口

- 事件（Messenger）：`TasksChangedMessage`（任务写盘后的唯一变更通知，触发 `Refresh(dataChanged:true)` 使 body 缓存失效；发送方可能位于后台线程，消费方必须先切回 UI 线程再改集合）；`ViewSwitched`（切页，主窗静默隐藏右侧纸并复位画布展开标志）。
- 视图模型集合：`Items`（普通行）、`OverdueItems`（今天/近7天纸顶部「逾期」组）、`CompletedItems`（今天纸「已完成」组）。
- 视图模型事件：`TaskAddedOutOfRange`（记下越界，目标纸 = `ViewForDue`）；`Detail.PropertyChanged`（→ `SyncDetailSheets`）；`DayDate.PropertyChanged`（→ `SyncDaySheet` → `FillDayPaper`）；`ListRefreshed`（→ `OnListRefreshed` → `RefreshAllSheets`）。
- 纸控件事件（控件只发事件、不持服务）：`CloseRequested`、`ExpandRequested`、`LeftRequested`、`SwitchRequested`、`DetailAction`。
- HTTP / 定时任务：无 —— 桌面单机应用，任务数据走本地 JSON 存储。

## 6. 配置与依赖

- 配置：`settings.json`（快捷键改绑 `Hotkeys`、页面数字 `PageHotkeys`；? 动画档位是否持久化本文未确认）；画布布局 `canvas-layout.json` 属 [画布视图](../画布视图/README.md)。
- 第三方：官方节假日数据（日历页身构建时经 `EnsureCalendarHolidaysAsync` 预热，来源见 [日历视图](../日历视图.md)）；系统级 `RegisterHotKey`（全局显隐主窗）。
- 数据表：无 —— 任务数据存本地 JSON，见 [任务模型与存储](../任务模型与存储.md)。

## 7. 已知限制与注意事项

- 列表标题单行化：超长标题以省略号截断，全文在详情纸可见（用户 2026-11-27 确认接受）。
- 芯片较多的行（时间/提醒/重复等多芯片）行宽由标题+芯片共同分配，窄窗口下芯片可能溢出省略；当前不做滚动或折叠。
- 级联关闭兜底必须用隧道事件（`PreviewMouseLeftButtonDown`）+ `ClickRoutesItself` 来源过滤；新增交互子元素类型须同步其识别规则，否则其点击会被级联误收（INV-010）。通用经验见 [playbook/WPF容器级点击兜底用隧道事件与来源过滤.md](../../playbook/WPF容器级点击兜底用隧道事件与来源过滤.md)。
- ? 视觉与交互模型原型存在标题栏差异（系统样式 vs 纸面风格），用户已知情采纳。
- 详情纸编辑期间列表刷新会全量重建条目，焦点保留；当前任务量下暂不优化。
- 性能取舍：纸张/详情纸阴影改为 `ArtBrushes.PaperShadow` 烘焙位图，实时 `DropShadowEffect` 已从所有动画元素移除；换纸动画期间纸面挂 `BitmapCache`（动画结束移除，非常驻）；阴影缓存兜底上限为总字节 64MB。
- 窗口连续缩放时，纸张布局每个 Render 轮最多更新一次且不播放动画；阴影在停止缩放 120ms 后才按最终尺寸重烘，缩放过程中旧阴影会随纸面短暂拉伸。
- ? 四纸级联不缩纸：当日纸↔分步纸重叠可达半张渲染宽，窄窗（~1000px）时当日纸左缘可能略出屏、中央纸被遮面积比旧缩纸版大——用户定案接受（不缩纸优先）。
- 窄屏断点（<760px）：右侧只显示一张纸，当前前纸为画布时继续显示画布（收窄窗口不复位前纸标志）。
- 列表排序口径：今天/明天/近7天按截止时间从早到晚（活动在前，已完成随后拆入已完成组）；今天/近7天纸的活动逾期行先进入顶部「逾期」组，其余行再按原排序；未定时/已删除无时间语义，保持新任务置顶原序。

## 8. 业务规则

> 只放链接 + 一句话结论；违反代价与强制点写在 invariants 原文件。

- [INV-008](../../../lore/invariants.md#inv-008) —— 烘焙阴影白底必须与纸面轮廓同形，否则波浪内凹被填平（顶层共用）
- [INV-009](../../../lore/invariants.md#inv-009) —— 元素换容器前必须先断开旧逻辑父子，否则运行时抛异常（顶层共用）
- [INV-010](./invariants.md#inv-010) —— 空白点击兜底必须挂隧道事件并按来源过滤，子控件开纸须 `e.Handled=true`（本功能专属）
- [INV-012](../../../lore/invariants.md#inv-012) —— 弹层外点击自收必须放行弹层子树，禁止无条件关闭弹层（顶层共用）
- [INV-017](../../../lore/invariants.md#inv-017) —— 内部交互必须静音，仅提醒实际显示时响一次，界面禁手写体（顶层共用）
- [INV-019](../../../lore/invariants.md#inv-019) —— 全局动画必须读 `PaperMotion`（300/150/0），禁各处写死时长（顶层共用）

## 9. 设计理由

> 只放链接 + 一句话结论；背景、候选方案、结论与重估条件写在 decisions 原文件。

- [主窗保留系统边框](./decisions/主窗保留系统边框.md) —— 保留系统标题栏三键，无边框方案被用户否决
- [2026-11-18-双详情纸与画布背纸](../../../lore/decisions/2026-11-18-双详情纸与画布背纸.md) —— 节点详情用第二张纸不遮时间线；DataContext 只在 `SyncDetailSheets` 赋值
- [2026-11-18-多纸级联槽位与当日纸](../../../lore/decisions/2026-11-18-多纸级联槽位与当日纸.md) —— 用离散三档槽位而非连续求解，当日纸复用列表行构建器
- [2026-11-18-画布展开用改尺寸而非缩放](../../../lore/decisions/2026-11-18-画布展开用改尺寸而非缩放.md) —— 展开要真实空间不是 zoom；展开用 Clip、折叠用快照
- [2026-11-18-纸壳三态手裁台历白板](../../../lore/decisions/2026-11-18-纸壳三态手裁台历白板.md) —— 同一 SheetView 程序化三态外壳，不用位图贴图
- [切纸动画改动画期BitmapCache动态缓存](./decisions/切纸动画改动画期BitmapCache动态缓存.md) —— 只在动画期挂 BitmapCache，结束即摘，禁常驻
- [2026-11-19-级联关闭与空日期不抽纸](../../../lore/decisions/2026-11-19-级联关闭与空日期不抽纸.md) —— 点哪张纸其右侧全收；空日期不抽纸只出轻提示
- [2026-11-21-台历立体faux3D内层变换](../../../lore/decisions/2026-11-21-台历立体faux3D内层变换.md) —— 已废弃：立体要么撑大要么显小，手机无法等比复刻
- [四纸级联不缩纸改重叠](./decisions/四纸级联不缩纸改重叠.md) —— 级联纸恒 .95 不缩，空间靠相邻重叠不超过半张换取
- [活页纸单行28px档距](./decisions/活页纸单行28px档距.md) —— 行锁单行 42px 坐线，横格挂滚动内容背景随滚动走
- [设置档案袋取代设置入口](./decisions/设置档案袋取代设置入口.md) —— 已被资料卷取代，仅保留「设置从钮出发、搜索框单实例」口径
- [2026-11-26-页面数字直达取代左右键循环](../../../lore/decisions/2026-11-26-页面数字直达取代左右键循环.md) —— 裸数字直达当前层，同层唯一、跨层可复用、文本输入优先
- [2026-11-27-内部静音与提醒音效及常规字体](../../../lore/decisions/2026-11-27-内部静音与提醒音效及常规字体.md) —— 内部全静音，仅提醒显示时发声；改用常规字体
- [2026-11-27-级联左侧导航与窄窗画布保留](../../../lore/decisions/2026-11-27-级联左侧导航与窄窗画布保留.md) —— 三类纸加左侧导航钮；窄窗按前纸标志保留画布不复位
- [2026-11-27-纸张过渡统一300ms标准时长](../../../lore/decisions/2026-11-27-纸张过渡统一300ms标准时长.md) —— 所有纸张过渡共用 300ms 常量，设置卷取消 stagger
- [2026-11-28-全局动画三档时长](../../../lore/decisions/2026-11-28-全局动画三档时长.md) —— 关闭/极速/完全三档，关闭档直接落位不播动画
- [2026-11-28-添加待办使用中央输入区](../../../lore/decisions/2026-11-28-添加待办使用中央输入区.md) —— 移除列表底部输入栏，改中央输入区加可改绑快捷键
- [2026-12-06-未定时列表按当前步骤折叠分步任务](../../../lore/decisions/2026-12-06-未定时列表按当前步骤折叠分步任务.md) —— 未定时纸按当前步骤折叠父子组，与当日纸同口径
- [2026-12-08-清空已删除复用墓碑清理边界](../../../lore/decisions/2026-12-08-清空已删除复用墓碑清理边界.md) —— 复用墓碑清理传零时限，边界必须改为 `<=` 才清得掉
- [2026-12-09-删除分步待办连同后置与整批撤销](../../../lore/decisions/2026-12-09-删除分步待办连同后置与整批撤销.md) —— 有后置先弹范围，撤销按服务返回的墓碑集合整批恢复
- [2026-12-09-搜索与放置面板的候选收敛](../../../lore/decisions/2026-12-09-搜索与放置面板的候选收敛.md) —— 统一排序只取前 8，截断与已完成必须显式提示不得静默丢
- [逾期待办改为纸张内逾期分组](./decisions/逾期待办改为纸张内逾期分组.md) —— 时间芯片不再染红，逾期活动行归入今天/近7天纸顶部「逾期」组

## 10. 已知坑点

> 只放链接 + 一句话结论；表象、根因、修复与复发防护写在 pitfalls 原文件。

- [烘焙阴影白底填平波浪纸缘](./pitfalls/烘焙阴影白底填平波浪纸缘.md) —— 阴影白底是直边矩形，把波浪内凹填平并露白三角
- [DP同值赋值不触发回调纸堆封面空白](./pitfalls/DP同值赋值不触发回调纸堆封面空白.md) —— 依赖属性赋同值不触发回调，初始化须显式调一次
- [2026-11-19-纸身ScrollViewer吞冒泡事件级联只在头部生效](../../../lore/pitfalls/2026-11-19-纸身ScrollViewer吞冒泡事件级联只在头部生效.md) —— ScrollViewer 吞冒泡点击，兜底必须走隧道事件
- [2026-11-19-阴影缓存以Geometry实例为键内存泄漏](../../../lore/pitfalls/2026-11-19-阴影缓存以Geometry实例为键内存泄漏.md) —— 缓存键含 Geometry 实例引用，resize 一次泄漏一张位图
- [2026-11-19-组件折叠展开逻辑子元素崩溃](../../../lore/pitfalls/2026-11-19-组件折叠展开逻辑子元素崩溃.md) —— 元素换容器前必须先断开旧逻辑父子（INV-009 关联）
- [2026-11-21-同步重建未Loaded元素TransformToVisual崩溃](../../../lore/pitfalls/2026-11-21-同步重建未Loaded元素TransformToVisual崩溃.md) —— 广播重建后须隔一轮 Loaded 再算坐标并判 `IsLoaded`
- [2026-11-24-搜索弹层方向键被输入框与独立HWND吃掉](../../../lore/pitfalls/2026-11-24-搜索弹层方向键被输入框与独立HWND吃掉.md) —— TextBox 吃方向键且 Popup 是独立 HWND，须双隧道入口
- [窗口缩放同步重烘阴影并重启动画缓存](./pitfalls/窗口缩放同步重烘阴影并重启动画缓存.md) —— resize 合并到 Render 且无动画，阴影停 120ms 后重烘
- [最大化标题栏搜索框上边框被裁切](./pitfalls/最大化标题栏搜索框上边框被裁切.md) —— 最大化客户区偏移，标题栏须加 6px 安全内边距
- [2026-12-02-同步回拉悬空前置导致列表刷新崩溃](../../../lore/pitfalls/2026-12-02-同步回拉悬空前置导致列表刷新崩溃.md) —— 同步并发产生悬空前置，ID 映射须用字典并跳过缺失
- [2026-12-02-点击通知文本Run触发父级遍历异常](../../../lore/pitfalls/2026-12-02-点击通知文本Run触发父级遍历异常.md) —— Run 不是 Visual，父级遍历须先判类型再取父
- [2026-12-03-任务变化广播重置同步芯片文案](../../../lore/pitfalls/2026-12-03-任务变化广播重置同步芯片文案.md) —— 芯片文案只许由同步状态回调生成
- [后台任务广播刷新界面集合需切回UI线程](./pitfalls/后台任务广播刷新界面集合需切回UI线程.md) —— 详情纸防抖保存/同步回拉在后台线程广播，列表与详情集合必须先切回 UI 线程再改
