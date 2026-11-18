# atlas 修订时间线

| 日期 | 修订 |
|---|---|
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
