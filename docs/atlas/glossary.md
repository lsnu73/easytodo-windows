# 术语表

最后校验：2026-11-22

| 标准术语 | 用户说法（别名） | 代码锚点 | 一句话含义 | 易混淆项 |
|---|---|---|---|---|
| 纸张（sheet） | 「纸堆中的纸」「页面」「视图」 | `src/easyTodo.App/Views/SheetView.xaml.cs` | 七选一的分类视图纸页（今天/明天/近7天/日历/画布/未定时/已删除） | 主窗、Tab |
| 纸堆态（pile） | 「只露预览」「散着的纸」 | `src/easyTodo.App/MainWindow.xaml.cs` 的 `ApplyLayout` | 非当前视图的纸张，缩放旋转堆在桌边 | 中央态 |
| 中央态（center） | 「换到中央」「当前纸」 | `src/easyTodo.App/Views/SheetView.xaml.cs` 的 `IsCenter` | 当前激活视图的纸张，居中放大 | 纸堆态 |
| 详情纸（detail） | 「右侧那张纸」「任务详情」「时间线这张纸」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs` | 点任务后右侧抽出的编辑纸（字段/时间线/步骤四形态）；主窗实例 DetailPaper | 弹窗、节点详情纸 |
| 节点详情纸（NodePaper） | 「三纸时右边那张任务详情」「第三张纸」 | `src/easyTodo.App/MainWindow.xaml` 的 `NodePaper` | 点时间线节点后抽出的第二张 DetailSheet，不覆盖时间线纸 | 详情纸（DetailPaper） |
| 画布背纸（ChainCanvasSheet） | 「时间线背面的画布纸」「画布这张纸」 | `src/easyTodo.App/Views/ChainCanvasSheet.xaml.cs:64` 的 `SetData` | 垫在时间线纸背后的子树画布（白板外壳），露边点击/切换钮与时间线交换前后；头部「＋ 放置任务」（2026-11-22，PlaceTask 手动放置走会话级 _extraIds） | 全局画布页（SheetCanvas） |
| 当日纸（DaySheet） | 「日历点日期右边那张纸」「显示当日代办的纸」「日期纸」 | `src/easyTodo.App/Views/DaySheet.xaml.cs` 的 `DaySheet`；填充 `src/easyTodo.App/MainWindow.xaml.cs:671` 的 `FillDayPaper` | 日历选中日右侧抽出的任务列表纸，行点击与列表纸同路由 | 详情纸、日历页身 |
| 纸级联（cascade） | 「三纸态」「三张纸」「每多一张纸原先的往左移」 | `src/easyTodo.App/MainWindow.xaml.cs:356` 的 `paperCount` / `:479` 的 `cascade` | 右侧当日/详情/节点详情纸按数量排槽、整体左移让位的布局（k=1/2/3 三档同缩放 .95，2026-11-21 起四纸态不缩纸） | 窄屏降级（最右纸独占详情槽位）、级联关闭 |
| 级联关闭（cascade close） | 「点纸收右边」「聚焦收回」「点未定时把时间线和详情关掉」 | `src/easyTodo.App/MainWindow.xaml.cs:736` 的 `OnChainPaperFocusClick` / `:751` 的 `ClickRoutesItself`（注册 :158/:170/:186） | 聚焦哪张纸其右侧全部收回；空白点击走隧道事件兜底，交互子元素按来源跳过 | 纸级联（布局）、Esc 逐张收回 |
| 完成圆（check circle） | 「圆圈点击标完成」「每行左边那个圈」「21px 圆圈」 | `src/easyTodo.App/MainWindow.xaml.cs:1349` 的 `ck`（BuildItemRow 内，Tag=任务 VM）→ `:3380` 的 `OnToggleClick` | 任务行左侧完成切换钮：点击即完成/取消，完成绿勾、未完成 hover 绿环 | 详情纸完成打分按钮 |
| 画布展开态（expanded）/ 折叠快照幽灵（fold ghost） | 「放大画布」「展开画布」「画布铺满窗口」「平滑展开/平滑缩小」「缩小文字变扁」「收起时文字按钮不动/跟着窗口一起动」 | `src/easyTodo.App/MainWindow.xaml.cs:781` 的 `ToggleCanvasExpand`（折叠入口 `StartFold :899`） | 画布页/画布背纸改窗口尺寸；展开 = Clip 矩形单段敞开（缩放恒 1），折叠 = `CaptureFoldGhost :912` 截展开态纸面位图挂 FlyLayer，等比收拢 + 尾段淡出交给已就位的折叠态小纸（背纸入口 `ToggleChainExpand :813`） | 画布视口缩放/平移（世界坐标）、浏览器 zoom |
| 作文纸（compose） | 「图2风格」「作文式详情」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs:162` 的 `ApplyMode` | 详情纸的作文纸形态：红题线 + 三格字段弹层 + 横格正文 + 撕纸孔落款 | 经典蓝头时间线形态 |
| 打分（grade） | 「图3」「100分」「完成打分」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs:216` 的 `ApplyGrade` | 完成时红笔「100」+ 双波浪线过冲弹入，可撤销 | 列表完成印章 |
| 划掉态（struck） | 「图4」「删除划线」「划掉的纸」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs:275` 的 `EnterStruck` | 删除后的会话级状态：4 红线划全文 + 文字褪灰，撤销复原 | 墓碑（数据层软删除） |
| 撤销纸条（snack） | 「底部提示条」 | `src/easyTodo.App/ViewModels/TaskListViewModel.cs` 的 `ShowSnack` | 操作后底部弹出 4.2s 的提示与撤销入口 | Toast |
| 连线（link） | 「画布上的线」「前置连线」「父子线」 | `src/easyTodo.App/ViewModels/CanvasViewModel.cs:270` 的 `ConnectAsync`（断开 `:305` DisconnectAsync 按边类型路由） | 画布上用铜点拖出的连线，两类分色（2026-11-21 起手势写**前置边** PrerequisiteIds 浅灰、一任务可收多条；树边 ParentTaskId 马克笔蓝只读展示历史画布链；2026-11-22 起连线建前置有时间顺序校验，冲突弹窗裁决） | 分步时间线 rail、父子树（单父 INV-007） |
| 墓碑（tombstone） | 「已删除」「回收站里的」 | `src/easyTodo.Core/Models/TodoTask.cs` | DeletedAt 非 null 的软删除标记，参与同步，30 天后物理清理 | 物理删除 |
| LWW（Last-Write-Wins） | 「冲突裁决」「谁后改听谁的」 | `src/easyTodo.Core/Sync/LastWriteWinsResolver.cs` | 记录级裁决：UpdatedAt 新者胜，平局 DeviceId 字典序 | 字段级合并 |
| revision 游标 | 「同步进度」「增量位置」 | `src/easyTodo.Core/Sync/SyncContracts.cs` | 主机单调递增版本号，客户端据此拉增量 | 时间戳 |
| 思考阶梯（ladder） | 「AI 强度」「推理档位」 | `src/easyTodo.App/Ai/RequestBodyComposer.cs` | 同一参数名按档位取值（关闭=整键不发） | 静态参数 |
| 收敛加载 | 「坏文件不崩」「容错加载」 | `src/easyTodo.Core/Storage/LoadConvergence.cs` | 只丢弃、不抛错、逐条 warning 的加载策略 | 严格解析 |
| 台历（desk calendar） | 「台式日历」「日历那张板」「红底板」「台历立体」「俯视台历」（后两个指已废弃的立体方案，现均为二维平面） | `src/easyTodo.App/Views/SheetView.xaml.cs:160` 的 `SetCalendarMode` | 日历视图外壳：红底板+底座+叠页+双线圈，纸面圆角矩形；2026-11-22 起立体投影方案已删除，堆态与中央态同为平面 | 日历页身（月格 calBody）、画布展开态 |
| 白板（whiteboard） | 「画布改白板」「白板那张纸」「铝框」 | `src/easyTodo.App/Views/SheetView.xaml.cs:169` 的 `SetWhiteboardMode` | 画布视图/画布背纸外壳：铝框+点阵板面，无噪点无横线（2026-11-19 移除笔槽） | 全局画布页身（board） |
| 手裁轮廓（paper outline） | 「纸太端正」「波浪纸边」「纸感」「折角」 | `src/easyTodo.App/Infrastructure/ArtBrushes.cs:125` 的 `PaperOutline` | 列表纸/当日纸的手裁波浪四边形+右下折角切口（seed 逐纸确定） | 圆角矩形（台历/白板态） |
| 便利贴（sticky note） | 「贴纸」「便签」「磁贴」 | `src/easyTodo.App/MainWindow.xaml.cs:2564` 的 `BuildCanvasCard`（磁贴/倾角 `src/easyTodo.App/Infrastructure/ArtBrushes.cs` 的 StickyMagnet/StickyTilt，画布 2026-11-21 起停用） | 画布卡片旧外观（v1.3-2026-11-20）：黄/绿贴+逐贴倾角+顶部磁贴；2026-11-21 改 DAG 白底圆角版式，磁贴/倾角仅画布背纸仍在用 | DAG 卡片（现行）、详情纸 |
| 画布视口（viewport） | 「alt 把画布拖走了」「画布缩放/平移」「代办跑到画布外」 | `src/easyTodo.App/MainWindow.xaml.cs:2755` 的 `PersistCanvasView`（_canvasScale/_canvasView 变换） | 全局画布的缩放+平移变换层（世界坐标→屏幕）；落 canvas-layout.json，重置布局连视口一起归位；平移增量用宿主屏幕坐标 | 画布展开态（改纸尺寸）、卡片世界坐标 |
| 框选（marquee） | 「框选批量移动」「拉框选一堆」「alt 移动框选一堆问题」 | `src/easyTodo.App/MainWindow.xaml.cs:2930` 的 `FinishCanvasMarquee`（_marquee + CaptureMouse） | 空白左键拉矩形相交选中多卡（红描边），拖任一选中卡整组同 dx/dy 随动，Delete 批量移除 | 单选点击、连线拖拽 |
| 官方节假日数据（holiday api） | 「API 获取真实节假日」「官方放假数据」「调休数据」 | `src/easyTodo.Core/Scheduling/HolidayApiClient.cs:45` 的 `FetchYearAsync`；缓存 `src/easyTodo.Core/Scheduling/HolidayCalendar.cs:311` 的 `EnsureYearAsync` | 每年从 apisbo API 拉取法定放假日/调休上班日（10 秒超时），成功覆盖内置数据；失败降级内置 BuiltinJson 或周末判断 | 内置 BuiltinJson（降级兜底）、用户 holidays.json |
| 假/班角标（holiday badge） | 「假字图标」「班字图标」「右上角的假/班」 | `src/easyTodo.App/MainWindow.xaml.cs:1768` 的 `BuildCalendarBody`（判定 `src/easyTodo.Core/Scheduling/HolidayCalendar.cs:294` 的 `GetKind`） | 台历日格右上角：官方放假日红「假」、调休上班日（原本放假需上班）蓝「班」；普通周末不标 | 周末红字（既有样式）、法定节假日 |
| 重复删除三选（recurrence delete） | 「删除重复时三选」「只删这次」「删未来所有」「全删」 | `src/easyTodo.App/Views/RecurrenceDeleteDialog.xaml.cs:29` 的 `Show` → `src/easyTodo.App/MainWindow.xaml.cs:3993` 的 `DetailDeleteRecurringAsync` | 删除重复任务时弹三选：仅当前（推进到下一次）/未来所有（终止重复留当前）/全部（墓碑级联删除）；列表行与详情纸删除同路由 | 普通删除（无弹窗）、级联墓碑（INV-006） |
| 自绘标题栏（title bar） | 「左上角的纸堆原型」「顶部那条」「动画开关」 | `src/easyTodo.App/MainWindow.xaml:18`（WindowChrome）+ `src/easyTodo.App/MainWindow.xaml.cs:82` 的 `AnimationsEnabled` | 替代系统标题栏与铜牌（2026-11-20）：左侧同步时间/动画开关/设置（2026-11-21 起无音效钮），右侧最小化/最大化/关闭；画布展开态收栏并联动 CaptionHeight=0 | 铜牌（已删除）、托盘常驻 |
| 背纸露头重叠（overlap reveal） | 「时间线和画布重叠」「只露出头部」「上下重叠」 | `src/easyTodo.App/MainWindow.xaml.cs:523` 的 `BackHeadH` / `:529`（chainMode 背纸 PlaceDetail） | 时间线纸与画布背纸上下重叠：被覆盖的纸同水平位旋转 0°、只向上露出头部条 68px，点露出的头部交换前后 | 级联槽位（左右让位）、画布展开态（占满窗口） |
| 重复虚拟展开（recurrence expansion） | 「日历未来日期显示重复任务」「重复的代办日历上看不到」「明天/近7天看不到每天重复的代办」「正常情况需要显示」 | `src/easyTodo.Core/Scheduling/RecurrenceCalculator.cs:46` 的 `OccursOn` → `src/easyTodo.App/ViewModels/TaskListViewModel.cs:431` 的 `TasksDueOn`（日历/当日纸）+ `:114` 的 `Refresh`（今天/明天/近7天列表纸，2026-11-22 起同口径展开） | 日历/当日纸/列表纸对未来日期按重复规则虚拟展开任务（同任务可按发生日多行各归组），不落库不改数据；滚动实例从当前 DueAt 起算 | 滚动实例（完成推进同一条记录）、完成历史不追溯 |
| 逾期红（overdue chip） | 「时间过时了变红」「时间颜色改红」「过期的红字」 | `src/easyTodo.App/ViewModels/TaskItemViewModel.cs:52` 的 `RefreshChips`（kind=timeod）→ `src/easyTodo.App/MainWindow.xaml.cs:1529` 的 `BuildChip` 红色样式 | 未完成代办的截止时间已过 → 列表时间芯片转红色；已完成与未来虚拟实例不染红；随刷新重算（非秒级计时） | 节点详情「已完成」褪灰、AI 红头台历 |
| 时间选择弹层（time picker popup） | 「设置时间弹窗」「日期选择框」「选时间」 | `src/easyTodo.App/Views/DetailSheet.xaml:775` 的 `TimePop`（打开 `src/easyTodo.App/Views/DetailSheet.xaml.cs:453` OnTimeFieldClick） | 详情纸「时间」格就地弹层（2026-11-22 起选择式）：月历 PopCalendar + 时/分两列选择列表，选中即应用（500ms 防抖落库），**无文本输入框**；「未定时」按钮清空日期 | 提醒/重复弹层（选项清单）、解析预览芯片 |
| 航空信封通知（airmail reminder） | 「通知」「提醒弹窗」「测试提醒」 | `src/easyTodo.App/Views/ReminderPopupWindow.xaml.cs:21` 的 `ReminderPopupWindow`（AddRange :78 队列入口；滑入 :211/滑出 :229/盖章 :240；托盘测试提醒 `src/easyTodo.App/Services/TrayIconService.cs:35`） | 到期提醒的信封式弹窗（360×180，右下滑入不随失焦关闭）：完成 / 延期15分钟（箭头下拉 30分钟·1小时·2小时·1天）/ 关闭，动作盖红章（DELAY·+N MIN 与所选分钟一致）后 1.5s 滑出，多任务队列逐封；托盘「测试提醒」用未落库演示任务手动预览 | 系统通知（ToastService，另一条通道）、撤销纸条（snack） |

> 锚点行号随开发推进更新；符号改名时同步改本表。
> 复核于 2026-11-21：easytodo.md 任务1-7 批次后新增 前置要求/设置档案袋/标题搜索框/横线活页纸/记下越界飞纸条/台历站姿 6 术语；同日晚补 git-graph 图道；同日再修 连线（改前置边）/前置要求（放宽+直接口径）/便利贴（画布改 DAG 版式） 3 行；同日再晚改 git-graph 图道行（线路驱动迁移 NextTodo + 补「泳道」「泳道线」别名）。
> 复核于 2026-11-22（四次，六项口径批次）：新增 逾期红、时间选择弹层 2 术语；重复虚拟展开行扩列表纸口径（同任务按发生日多行各归组）+ 别名；标题搜索框行补自适应宽度；锚点校准（TasksDueOn :431、Refresh :114、CollectTimeOrderConflicts :433、BuildChip :1529、OnSearchQueryChanged :3675）。
> 复核于 2026-11-22（五次，提醒通知批次）：新增 航空信封通知 1 术语（别名「通知」「提醒弹窗」「测试提醒」）。
> 复核于 2026-11-22（三次）：台历立体方案删除——「台历站姿」行移除，别名「台历立体」「俯视台历」合并进「台历」行并注明已废弃；台历行锚点 SetCalendarMode :119→:160。
> 复核于 2026-11-22（二次）：新增 时间顺序校验 术语（四项口径批次）；连线行补校验。
> 复核于 2026-11-22：新增 分步序号芯片 术语（用户口径「当前代办序号/分步任务总代办数」）；画布背纸行补「＋ 放置任务」；锚点全量校准（MainWindow 折叠快照与放置家族改动整体偏移、ChainCanvasSheet SetData :64、CanvasViewModel ConnectAsync :270/DisconnectAsync :305、DetailSheet RebuildRail :615、OnToggleClick :3374 等）。

| 标准术语 | 用户说法（别名） | 代码锚点 | 一句话含义 | 易混淆项 |
|---|---|---|---|---|
| 节假日缓存有效期（holiday cache ttl） | 「存盘」「记录最后一个放假日期」「过期才拉」 | `src/easyTodo.Core/Scheduling/HolidayCalendar.cs:311` 的 `EnsureYearAsync`（缓存 LoadCache :199 / PersistCache :249） | API 拉取一次原子存盘 holidays-cache.json；今天 < 该年最后放假日期（推导自 Holidays 最大值）跨会话不拉，今天 >= LastHoliday 或无数据才重新拉取 | API 优先（旧策略，已演进）、内置 BuiltinJson |
| wifi 手动刷新（manual holiday refresh） | 「日历右上角 wifi 图标」「手动更新节假日」 | `src/easyTodo.App/MainWindow.xaml.cs:2044` 的 `BuildWifiRefreshButton`（挂 `SheetCalendar.HeadRightHost` 台历红头右上角）→ `src/easyTodo.Core/Scheduling/HolidayCalendar.cs:365` 的 `ManualRefreshAsync` | 台历红头右上角程序化 wifi 图标（2026-11-21 起替代代办数量，白圆片墨色弧线、无 hover 触发器）：点击强制拉取当年（绕过有效期），一天一次额度（lastManualFetch 持久）；拉取中信号低到高循环动画，失败中央红「!」 | 自动预热（EnsureCalendarHolidaysAsync）、假/班角标 |
| 前置要求（prerequisite） | 「前置」「多个前置要求」「等 N 项」「共同的前提」 | `src/easyTodo.Core/Relations/PrerequisiteGraph.cs:35` 的 `ValidateSetPrerequisites`（计数 `:154` IncompletePrerequisiteCount） | 任务间解锁 DAG：2026-11-21 起不限同父/Kind/有父（画布跨树连线），禁自引用/重复/缺失/墓碑/环；前置全完成才可做，且直接前置未完成的任务从今日/明天/近7天/未定时纸隐藏（完成前置自动出现；chainhide 尾提示 2026-11-22 移除，分步行改带「i/N」序号芯片）；「等 N 项」= **直接前置 ∪ 父祖先链**未完成数（不沿边传递；「连同前置一起完成」仍用传递闭包） | 父子树（单父组织结构 INV-007）、画布树边（Link）、时间线步骤顺序 |
| 设置档案袋（envelope） | 「档案袋」「绳扣封口」「设置袋子」「资料散落」 | `src/easyTodo.App/Views/EnvelopeOverlay.cs:25` 的 `EnvelopeOverlay`（Open :261 / CenterCategory :398 / MatchEntries :511） | 主窗常驻设置隐喻控件（任务2）：点袋绳扣解开、资料（设置项卡片）散落 + 一张自动居中 + 底纸变暗不可点；再点收回封口合拢 | 设置窗（SettingsWindow 完整表单）、标题栏设置按钮（= 开合档案袋） |
| 标题搜索框（title search） | 「搜索框」「顶部搜索」「搜设置」 | `src/easyTodo.App/Views/TitleSearchBox.cs:21` 的 `TitleSearchBox`（检索接线 `src/easyTodo.App/MainWindow.xaml.cs:3675` OnSearchQueryChanged） | 标题栏中央常驻（任务1）：代办清单态搜代办项（跳归属纸抽详情），档案袋态移宿封口处搜设置条目（点击该设置项居中）；弹层宽随搜索框（2026-11-22 起标题栏内宽度随窗口自适应 clamp 180-320，弹层同跟），主窗失焦弹层即收 | 解析预览芯片（建任务输入）、撤销纸条 |
| 横线活页纸（loose-leaf） | 「活页纸」「横格纸」「打孔纸」 | `src/easyTodo.App/Infrastructure/ArtBrushes.cs:76` 的 `LooseLeafPitch`（壳切换 `SheetView.ApplyLooseLeafMode :237`） | 今天/明天/近7天/未定时/当日纸的纸壳（任务6）：暖白渐变 + 42px 蓝灰横格（2026-11-21 实测由 28 增大 1/2）+ 46px 朱红装订线 + 三枚打孔，四边方正；列表行一行一档坐线 | 手裁纸感（已删除纸）、台历态、白板态 |
| 记下越界飞纸条（fly strip） | 「纸条飞过去」「代办去哪了」「记下动画」「金色柔光扫过纸张」 | `src/easyTodo.App/MainWindow.xaml.cs:3744` 的 `FlyStripToSheet`（动画本体 `:3757` FlyStripRun；到达 `src/easyTodo.App/Views/SheetView.xaml.cs:261` PlayGoldSweep；判定 `src/easyTodo.App/ViewModels/TaskListViewModel.cs:354` VisibleOnCurrentPaper） | 建任务截止时间不在当前纸显示范围时（任务7）：素纸条（宽=建任务输入框，无文字，面积随飞行距离反比收缩）飞向目标纸张 + 「已记到 X 纸」提示 → 落地金色柔光带扫过目标纸面 + 纸缘描金 | 撤销纸条（底部 snack）、解析预览芯片 |
| git-graph 图道（timeline rail） | 「时间线的展示样式」「时间线连线」「图道」「泳道」「泳道线」「git 提交图」「时间线背景太白」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs:651` 的 `RebuildRail`（车道列 `src/easyTodo.App/ViewModels/DetailViewModel.cs:26` 的 `RailColumn`；布局算法 `src/easyTodo.Core/Relations/RailLayout.cs` 的 `Layout`） | Timeline 形态左侧图道（2026-11-21 晚改线路驱动，迁移 NextTodo rail.ts）：每条依赖边画完整路径，扇出/扇入边共享车道——主干贯穿 + 逐个分叉弯，同级分支并列呈现；4 策略取交叉最少，上限 3 车道（rail 宽度自适应加宽，圆心 x=18+列×36），超限回退主干/副车道竖线 + 段首 S 弯 + 尾梢；2.2px，颜色按源节点状态（青绿 #1D6B5C/灰 #B9C2BD）；纸色透明底，30px 圆圈（青绿实环=可做/已完成、灰虚线=后置）+ 33px 行号 + 矢量肘形连接符 | 前置要求 DAG（数据语义）、经典蓝头时间线（Chain 形态）、画布背纸分层布局（另一套）、列表连线（画布） |
| 分步序号芯片（step index chip） | 「当前代办序号/分步任务总代办数」「i/N」「分步任务序号」 | `src/easyTodo.App/ViewModels/TaskItemViewModel.cs` 的 `RefreshChips`（stepIndex/stepCount；样式 `src/easyTodo.App/MainWindow.xaml.cs:1529` 的 `BuildChip` stepidx） | 列表中分步任务成员行在「重复」芯片后显示族内序号/总步数（1 起步）；序与时间线行序同源——父子树步骤=同父兄弟 TopologicalOrderChildren，画布前置链成员=连通闭包×LayerTopologicalOrder 展开序（链首也编 1/N，N=整链含被门控隐藏成员） | 前置要求「等 N 项」、桌面组件折叠行「第 N/M 步」 |
| 时间顺序校验（time order check） | 「后置时间必须晚于前置」「时间冲突弹窗」「强制执行」「取消时间修改」「取消连线」 | `src/easyTodo.App/ViewModels/DetailViewModel.cs:433` 的 `CollectTimeOrderConflicts`（详情保存）/ `src/easyTodo.App/ViewModels/CanvasViewModel.cs:271` 的 `ConnectAsync`（连线）/ `src/easyTodo.App/Views/TimeConflictDialog.xaml.cs` 的 `Show`/`ShowConnect` | 分步任务中后置代办时间原则上必须晚于前置（软约束）：详情改时间、画布连线建前置两个入口冲突时弹窗裁决（取消[默认，Esc]/强制执行）；仅改时间时校验、无时间一侧不约束、存量冲突不拦 | 前置要求（数据语义）、链式先后顺序 |
