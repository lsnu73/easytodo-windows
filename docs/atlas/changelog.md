# atlas 修订时间线

| 日期 | 修订 |
|---|---|
| 2026-11-21（画布前置 DAG·四次） | 画布背纸 DAG 平铺投影（用户实测「切换到画布只显示分步任务的第一个代办」——背纸树形 DFS 只剩根卡）：ChainCanvasSheet.SetData 无树子任务但参与前置边时按详情时间线 BuildDagTimeline 同口径扩展节点集（有后置=下游视图 / 汇点=上游视图），ComputeAutoLayout 分层布局；分层排序与反向闭包下沉 Core（PrerequisiteGraph.LayerTopologicalOrder / TransitiveDependents 新纯函数，DetailViewModel 删本地实现共用，5 新用例）；修订 画布视图/分步任务与父子关系/changelog/lore；Core 214 绿 Ai 31 Sync 5 |
| 2026-11-21（画布前置 DAG·三次） | 详情时间线支持平铺前置 DAG（用户实测反馈「点击分步任务不显示时间线列表了」——连线改前置后画布 DAG 任务无树关系，路由全落 TaskFields）：TaskListViewModel.OpenDetail 路由扩展（无树关系但参与前置边：有后置/顶层带前置 → Timeline），DetailViewModel.BuildDagTimeline 平铺 DAG 视图（有后置=下游视图 自身+传递后置；汇点=上游视图 前置闭包自身殿后；DagLayerOrder 前置就绪 Kahn 分层、层内 UpdatedAt；车道近似=每层首个走主干；IsDagTimeline 切换提示文案）；经典分步树 BuildStepTimeline 零变化；修订 任务详情（路由/涉及文件行号）、分步任务与父子关系（详情时间线调用链/变更记录）、lore 决策补记、changelog；构建 0 错误 Core 209 绿 |
| 2026-11-21（画布前置 DAG·二次） | 列表前置门控（用户实测反馈「今日纸里任务还是独立的，不是分步任务」）：TaskListViewModel.IsFront 增加 PrerequisiteGraph.HasBlockingPrerequisites 门控——直接前置未完成的任务从今日/明天/近7天/未定时纸隐藏（含 Kind=Step），完成前置后自动出现，计入既有 chainhide 尾提示；预览角标同步只算可见任务；当日纸/日历（TasksDueOn）保持全量不门控；画布卡片「解锁 N 项」改树子∪直接后置去重数（原只数树子，DAG 下恒 0）——CanvasViewModel/ChainCanvasSheet CardState 同步；PrerequisiteGraph.HasBlockingPrerequisites 字典重载转公开；修订 任务服务与视图（IsFront 调用链/已知限制）、分步任务与父子关系（列表前置过滤/状态行/变更记录）、画布视图（状态行/变更记录）、lore 决策画布连线改前置DAG（二次追加）+ map 消费链；Core 209 绿 |
| 2026-11-21（画布前置 DAG） | 画布连线改前置 DAG（用户口径「画布给一个代办添加多个前置代办」，参考图 1→{4,3,2}→5）：连线手势写 PrerequisiteIds（CanvasViewModel.ConnectAsync 增量追加 + SetPrerequisitesAsync 校验）、树边只读展示历史画布链、两类边分色（前置浅灰/树边马克笔蓝）、断开按 CanvasEdgeKind 路由、RemoveCardsAsync 前置边双向清理、卡片改白底圆角 DAG 版式（去便利贴磁贴/倾角）+「↳ 等 N 项」状态行；Core 前置校验放宽（PrerequisiteGraph 删 TargetNotStep/TargetParentMissing/PrerequisiteNotStep/CrossParent，保留自引用/重复/缺失/墓碑/环）+ IncompletePrerequisiteCount 改直接前置∪父祖先链口径（参考图深链钉死）；背纸 SubtreeEdges 补前置边渲染 + 断开事件带边类型；修订 画布视图/分步任务与父子关系（业务需求/调用链/已知限制/变更记录）、glossary 3 行、file-map 4 行；lore INV-013 修订 + 新决策 画布连线改前置DAG + 原决策补修订标注 + map 两节更新；Core 测试 209 绿（限制类用例改写 + 新增深链/画布场景钉死用例），Ai 31 / Sync 5 绿 |
| 2026-11-21（图道版式） | 分步时间线图道按 git-graph 参考重做：车道驱动绘制（根/每父首个步骤=主干、其余同级=副车道、分支后代跟随）、纸色透明底、30px 圆圈 + 76px 行高 + 33px 行号 + 矢量肘连接符；修订 任务详情（行为规则/已知限制/涉及文件/变更记录）、分步任务与父子关系（调用链/涉及文件/已知限制/变更记录）、file-map 两行描述 + 树重绘、glossary +1 术语（git-graph 图道）、architecture 编码约定 +1（本地值压过样式触发器） |
| 2026-11-20（三次） | 节假日数据源改落盘缓存 + 有效期判断（API 拉取一次原子存盘 holidays-cache.json，今天 < 该年最后放假日期跨会话不拉、>= 才重拉；lore 决策就地修订）+ 日历月格右上角 wifi 手动刷新钮（ManualRefreshAsync 一天一次额度，拉取中信号循环动画，失败中央红「!」）；任务服务与视图/日历视图/glossary（+2 术语）/file-map 回写 |
| 2026-11-20（二次） | 两项 UI 需求回写：时间线 ⇄ 画布背纸改上下重叠模型（背纸同水平位旋转 0° 只露头部条 68px，点头部交换前后，双向对称）——任务详情/纸堆主界面；删除「纸堆原型 v0.1」铜牌 + WindowChrome 自绘标题栏（左：同步时间/动画开关 AnimationsEnabled/音效/设置，右：最小化/最大化/关闭；展开态收栏联动 CaptionHeight=0）——纸堆主界面；glossary 锚点再校准 +2 术语（自绘标题栏、背纸露头重叠）；architecture 编码约定 +1（WindowChrome 参数组合与 IsHitTestVisibleInChrome/CaptionHeight 联动/动画统一入口）；file-map MainWindow 描述更新 + 树重绘 |
| 2026-11-20 | 七项需求开发回写：已删除纸恢复按钮右缘对齐（纸堆主界面）、同步防抖 30 秒（局域网同步）、时间弹层消失修复（任务详情，弹层子树来源放行）、删除重复任务三选（任务详情 + RecurrenceDeleteDialog + Skip/Stop 写路径）、节假日官方 API 优先（任务服务与视图 + HolidayApiClient/EnsureYearAsync，10s 超时降级）、重复任务日历未来虚拟展开（OccursOn + TasksDueOn）、台历假/班角标（日历视图）；glossary 锚点全量校准 +4 术语；architecture 编码约定 +1（弹层子树路由）；file-map 新文件 2 项 + 树重绘 |
| 2026-11-18 | 初始化：overview / getting-started / architecture / glossary / file-map / tech-debt / README（工作流 C） |
| 2026-11-18 | 新增功能文档 7 份：任务模型与存储、任务服务与视图、中文时间解析、纸堆主界面、提醒调度与托盘常驻、日历视图、AI任务生成 |
| 2026-11-18 | 新增功能文档 3 份：桌面组件、局域网同步、画布视图；_index 覆盖度更新（7✅ 3⚠️ 1❌）；? 未决问题汇总 16 条 |
| 2026-11-18 | 修复启动卡死：同步扩展自引用 DI 注册 + 补注册 CanvasLayoutStore（用户实机启动暴露） |
| 2026-11-18 | 主窗恢复系统边框（用户决策）；ITodoStore 加同步 LoadAll（死锁修复）；lore 地图初始化（约束 7/决策 2/坑点 3） |
| 2026-11-18 | UI 一比一复刻更新：动画/音效/纸面纹理/四形态详情/链式时间线/窄屏断点；新增「分步任务与父子关系」功能文档；重写 file-map 并生成目录树；修正 README task-router / _index / glossary 锚点 |
| 2026-11-18 | 切纸卡顿修复：纸张/详情纸阴影改烘焙位图（ArtBrushes.PaperShadow），移除动画元素上的实时 DropShadowEffect，Choreograph 目标值去重；更新架构约定与两功能文档已知限制 |
| 2026-11-18 | 纸张切换动效用户调优：600ms→400ms、曲线改 cubic-bezier(0.65,0,0.35,1)；设计文档 §9.2 与 atlas 同步 |
| 2026-11-18 | 任务详情重设计为作文纸风格（三格弹层/完成打分/删除划线/撤销联动）：新增 features/任务详情.md，修订 纸堆主界面 / file-map（DetailSheet、DetailViewModel 主归属改 任务详情）/ README router / _index（?18–20）/ glossary（作文纸/打分/划掉态） |
| 2026-11-18 | 时间线整树展开 + 三纸态布局 + 时间线⇄画布背纸切换：修订 纸堆主界面/任务详情/分步任务与父子关系/画布视图 四份功能文档（调用链行号校准）；file-map 新增 ChainCanvasSheet 并重绘树；glossary 新增 节点详情纸/画布背纸/三纸态；README router +1 行；_index ?21–22；lore 新增双详情纸决策 |
| 2026-11-18 | 画布展开态（全局画布+画布背纸占满窗口、纸张展开/折叠动画）：画布视图新增展开态节，纸堆主界面/任务详情/分步任务行号再校准；glossary 新增 画布展开态；_index ?23；lore 新增改尺寸而非缩放决策 + 展开态复位点依赖 |
| 2026-11-18 | 今天/日历纸堆槽位互换；日历选中日改右侧当日纸（新增 DaySheet 控件 + DayDate 状态），布局泛化为 paperCount 级联槽位（k=1/2/3）：修订 日历视图/纸堆主界面/任务详情（行号全量校准）；file-map +DaySheet 重绘树（66 文件）；glossary 三纸态行改 纸级联 + 新增 当日纸 + 4 处锚点校准；README router 2 行；_index ?24；lore 新增级联槽位与当日纸决策 + 当日纸复位点依赖 |
| 2026-11-18 | 画布展开/折叠动画改单段平滑缩放（弃两段错峰折纸近似）：修订 画布视图 展开态节/纸堆主界面 复刻清单/任务详情/日历视图/分步任务 行号校准；glossary 画布展开态补别名「平滑展开/平滑缩小」；lore 修订改尺寸决策 |
| 2026-11-18 | 折叠收尾视觉凹陷修复（RestoreFolded 尺寸与 scale 同帧归一，隔离构建验证 0 警告 0 错误）：lore 新增坑点 2026-11-18-折叠收尾视觉凹陷 + map 复位点条目补链接 + 关联决策修订（:714/:756）；glossary 锚点复核无偏移 |
| 2026-11-18 | 设计文档回写：纸堆原型-复刻设计文档 v1.0→v1.1（事实源反转为 WPF 实现；级联/双纸/当日纸/背纸/平滑展开规格入 §1.4/§7/§8/§13），交互模型.html v0.1→v0.2 同步落地全部已实现交互（浏览器冒烟通过） |
| 2026-11-18 | 视觉三改造 v1.3（台历外壳/白板外壳/手裁纸感+阴影同形烘焙）：修订 纸堆主界面/日历视图/画布视图（调用链行号校准）；glossary 新增 台历/白板/手裁轮廓/便利贴 4 术语 + 画布背纸锚点校准；file-map 两行描述更新并重绘树；lore 新增 INV-008 + 烘焙阴影坑点 + 纸壳三态决策 + map 同形依赖 |
| 2026-11-18 | 补 bdb2cf3 欠账（未定时语义）：任务服务与视图 修订（Undated 过滤器/Completed 移除/归属规则调用链/TasksDueOn :308）；纸堆主界面 复刻清单「随时·未定时」组改「已完成」组；日历视图 TasksDueOn 锚点 :305→:308 + 归属链接；README/overview 七纸清单改未定时；lore 新增归属决策 |
| 2026-11-19 | 设计文档原子化拆分 v1.4：纸堆原型-复刻设计文档 拆为 docs/纸堆原型/ 下 17 个原子文件（按组件/页面），原路径保留为总索引（§ 映射 + 改动路由表）；规格内容无变更，跨文件 § 引用转链接；lore 折叠凹陷坑点引用改指 11-展开折叠.md |
| 2026-11-19 | ？项批量清账（25→12）：批次 A 十二项小修（单实例互斥体 TD-3、弹层吞点击 ?18、划掉态还原 ?19、自定义提醒回显 ?20、时间线即时刷新 ?22、当日纸再点收回 ?25、静音持久化 ?7a、内置节假日数据 ?3、解析长尾 135 用例 ?5、reminder-state 裁剪 ?8a、TimeProvider 全量注入 ?15/TD-1）；批次 B TD-4 TaskKind 拆分；批次 C 大块补全（局域网同步全套 ?12、AI 设置页+入口 ?13、画布框选/缩放/平移/Delete ?14/TD-5、桌面组件增强 ?11）；_index 未决表与 tech-debt 重写；file-map 新增 9 行 + 重绘树（69 文件）；新增功能文档已知限制修订 12 份；lore 决策 3 条；check-drift STALE=0 |
| 2026-11-19 | 启动崩溃三连修（ITodoService DI 映射 / PopSmallBtn 跨作用域 ×2 / 组件折叠展开逻辑树）：architecture 编码约定 +2 条（DI 接口映射、资源键作用域）并修订 TimeProvider 强制状态；桌面组件已知限制修订
| 2026-11-19 | 修复启动时纸堆侧纸封面空白（SheetView ctor 显式 UpdateMode；DP 同值赋值不触发回调，lore 坑点新增）
| 2026-11-19 | 交互五项：添加后输入框回焦（R1）、列表按截止时间升序（R2）、完成圆圈确认已有（R3）、日历级联关闭语义（R4）、空日期不抽当日纸（R5）；日历视图/纸堆主界面文档修订
| 2026-11-19 | 当日纸条目按截止时间升序（R2 扩展到日历侧）
| 2026-11-19 | 级联关闭补漏：任务行点击 toggle（同任务再点=收详情）、中央纸空白点击收右侧全部（此前只挂当日纸空白，行覆盖导致点击无效）
| 2026-11-19 | 三纸态 ✕ 最右节点详情纸改为只关该纸（CloseNodeDetail），时间线背纸保留——关闭=焦点回左侧
| 2026-11-19 | 内存泄漏修复：PaperShadow 缓存键去 Geometry 实例改 shapeKey 指纹、驱逐策略修正、40 张上限；lore 坑点记录
| 2026-11-19 | 画布修复：放置弹窗挂视口层（不再被平移/缩放拖出屏幕）；视口落盘 300ms 防抖（Alt 平移/滚轮缩放卡顿根因=逐帧同步写 JSON）
| 2026-11-19 | 画布视图涉及文件表补视口 handler/读写分离描述；architecture 编码约定 +2 条（高频事件禁同步 IO、缓存键禁 Freezable 实例）
| 2026-11-19 | 切纸内存优化：BuildBodies 按 (视图, DataVersion) 缓存控件树，切纸零重建（此前每次切纸全量重建中央纸控件树）；日历翻月显式失效缓存；纸堆主界面/map 同步
| 2026-11-19 | 级联关闭实装收口（隧道事件 + ClickRoutesItself 来源过滤，纸身 ScrollViewer 吞冒泡根因）+ 完成圆补 Tag + 画布视口三修（重置连视口归位/放置视口反变换/防抖 Tick 去重）+ 移除白板笔槽：修订 纸堆主界面/画布视图/日历视图/任务详情（行号全量校准）；glossary +3 术语（级联关闭/完成圆/画布视口）+ 锚点校准；file-map 两行描述更新重绘树；README router +1；architecture 编码约定 +1（隧道兜底）；lore 坑点 2 + INV-010 + map 画布双层坐标 + 级联决策修订；playbook 首条经验（WPF 容器级点击兜底） |
| 2026-11-19 | 画布交互+折叠动画整体重写（用户报四缺陷：折叠压扁文字/✕ 删不掉/Alt 平移框选批量失效/拖拽瞬移不跟手）：手势状态机（板级 PreviewMouseDown/Up+MouseMove+LostMouseCapture）、拖拽实时偏移+可视世界 clamp+组移同 dx/dy、平移改宿主屏幕坐标、框选 CaptureMouse、RemoveCardsAsync 批量、Save 内存+磁盘同步、RebuildCanvas 补页眉计数；折叠改 Clip 矩形单段动画（缩放恒 1，删 PlayPaperFold）。UIA 实测全修复。修订 画布视图（调用链/展开态/涉及文件/已知限制/变更记录）+ glossary 锚点全量校准 + 新增框选术语 + architecture 编码约定 +4（坐标空间/手势捕获/Clip 折叠/存储内存磁盘）+ BitmapCache 入口改 StartUnfold/StartFold；lore 坑点 3（压扁文字/只写盘不改内存/手势坐标捕获）+ INV-011 + map 双层坐标扩展 + 改尺寸决策修订为 Clip + 重置坑点行号校准 |
| 2026-11-19 | 连线收尾修复：FinishCanvasConnect 先清 _connectingFrom/临时线再 ReleaseMouseCapture（释放同步触发 LostMouseCapture 兜底清状态，原顺序致松手不成立）；用户实测恢复。画布视图/纸堆主界面/任务详情/glossary 行号校准（+3 偏移及重写遗留旧锚点）；architecture 手势约定补收尾顺序 |
| 2026-11-19 | 提醒弹窗退出崩溃修复回写：ReminderPopupWindow 加 _closing 守卫 + 删 ctor 重复 Deactivated 订阅（shutdown 关窗期间失活消息重入 Close 抛 VerifyNotClosing）；提醒调度与托盘常驻 已知限制 +1；lore 坑点 +1 |
| 2026-11-21 | easytodo.md 任务 5/6/9/10/11 收口 + 三轮用户实测修复：桌面组件六项增强（行内容两行式/分步折叠 StepCurrentSelector/圆圈可点击/5 行滚动/胶囊最小化+拖拽/可见性收紧+隐藏去抖）+ DPI 换算修复；台历 wifi 钮移红头右上角替代代办数量（无 hover 变色）；音效整体移除（SoundService/♪ 钮/SoundMuted 删除）；四纸级联不缩纸（恒 .95，重叠 ≤1/2）；托盘恢复保持最大化。修订 桌面组件（重写）/日历视图/纸堆主界面/任务详情/分步任务与父子关系/architecture（编码约定 -1+3）/file-map（SoundService 删、WidgetLog/StepCurrentSelector 增，树重绘 72 文件）/glossary（+最小化胶囊，锚点全量校准）；lore 决策 2（Win+D 定案不支持/音效移除/级联不缩纸）+ 坑点 1（DPI 与窗口相对坐标反馈环） |
| 2026-11-21 | easytodo.md 任务1-7 批次（动画分支 feat/p2-batch-20261121）：前置要求 DAG（PrerequisiteGraph + TodoService 写路径 + 40 单测，解锁改前置门控；详情时间线 DAG rail + 实/虚圆圈三选 + 右键设前置）；标题栏中央搜索框（TitleSearchBox 双模式，档案袋态移宿封口）；设置档案袋（EnvelopeOverlay 开合/散落/居中/暗化）；今天/明天/近7天/未定时/当日纸改横线活页纸 + 列表行一档 28px 单行化（横格随滚动）；记下越界飞纸条；台历站姿。修订 分步任务与父子关系/任务详情/纸堆主界面/日历视图（调用链+行为规则+已知限制）/README router +2/file-map 新文件 4 树重绘 76/glossary +6 术语/architecture 编码约定 +3；lore 决策 4 + INV-013 + map 前置消费链。check-drift 待跑 |
| 2026-11-21 | 三轮实测修复 + 飞纸条重做（接任务1-7 批次）：全局异常日志安全网（App CRASH → widget.log + Handled 保活）；记下飞纸条崩溃根因修复（同步重建未 Loaded 元素 TransformToVisual 崩溃 → 延迟 Loaded 执行 FlyStripRun）；飞纸条重做（宽=输入框/无文字/面积随距离反比收缩/落地 PlayGoldSweep 金色柔光扫纸+纸缘描金）；搜索弹层宽随搜索框 + 主窗失焦即收；活页纸档距 28→42px；近7天日期头加粗 17 号+冒号+无分隔线。修订 纸堆主界面（调用链全量行号校准+复刻清单+变更记录）/日历视图（42px）/glossary（3 行锚点+描述）/architecture（编码约定 +2：未 Loaded 禁 TransformToVisual、全局异常日志）/file-map（2 行 42px）；lore 坑点 +1 + 28px 决策增补 42px + map + changelog |
| 2026-11-21 | 任务行两轮实测修复（四列 Grid 漏 SetColumn 全叠第 0 列；LineHeight 撑行高致字面偏上→MinHeight 撑高+子元素居中）+ 台历立体视角改版（正上方俯视投影：压缩 .55/无侧倾/背板后探/底座前伸）——日历视图/纸堆主界面锚点校准、glossary 台历站姿行更新、lore 决策 2 份修订 |
