# 功能清单与覆盖度

最后校验：2026-11-18

| 功能 | 覆盖度 | 文档 |
|---|---|---|
| 任务模型与存储 | ✅ | [features/任务模型与存储.md](features/任务模型与存储.md) |
| 任务服务与五视图查询 | ✅ | [features/任务服务与视图.md](features/任务服务与视图.md) |
| 纸堆主界面（列表交互） | ✅ | [features/纸堆主界面.md](features/纸堆主界面.md) |
| 中文时间解析 | ✅ | [features/中文时间解析.md](features/中文时间解析.md) |
| 提醒与重复（调度器/托盘） | ✅ | [features/提醒调度与托盘常驻.md](features/提醒调度与托盘常驻.md) |
| 日历视图 | ✅ | [features/日历视图.md](features/日历视图.md) |
| 画布视图 | ✅ | [features/画布视图.md](features/画布视图.md) |
| AI 任务生成 | ⚠️ 核心纯函数已落地，设置页 UI/入口未接 | [features/AI任务生成.md](features/AI任务生成.md) |
| 局域网同步 | ⚠️ 骨架落地，mDNS/配对/notify/增量上传未做 | [features/局域网同步.md](features/局域网同步.md) |
| 桌面组件 | ⚠️ 主功能落地，吸附/缩放/多显示器未做 | [features/桌面组件.md](features/桌面组件.md) |
| 自动更新（Velopack） | ❌ | （打包阶段任务，未开始） |

## 未决问题（? 标记，等待用户统一决策）

各功能文档「已知限制」节的 ? 项汇总索引（正文见对应文档）：

| # | 问题 | 所在文档 |
|---|---|---|
| ?1 | SaveAsync 磁盘失败异常上抛策略 / 多进程写防护 | 任务模型与存储 |
| ?2 | 今天视图含未定时任务（文档表格 vs 交互模型行为差异） | 任务服务与视图 |
| ?3 | holidays.json 自定 schema；内置数据未生成；周内"前置阻塞隐藏"未接 | 任务服务与视图 |
| ?4 | NaturalTimeResult 扩展字段（CleanedText/Reminder/Recurrence）超出文档 6.1 接口 | 中文时间解析 |
| ?5 | 解析用例 40/200+；长尾词（下下周三/元旦）待补 | 中文时间解析 |
| ?6 | TodoTask.Note 字段为文档外扩展；LWW 对 Note 的覆盖粒度 | 任务服务与视图 |
| ?7 | 音效未实现；手写体需打包 Ma Shan Zheng 字体文件；纸面噪点纹理 | 纸堆主界面 |
| ?8 | reminder-state.json 无限增长；周期固定 45s；多任务串窗 | 提醒调度与托盘常驻 |
| ?9 | 日历拖拽改期；螺旋装订装饰 | 日历视图 |
| ?10 | Toast 整体降级（Toolkit 包 TFM 不兼容），按钮激活协议未接线 | 提醒调度与托盘常驻 |
| ?11 | 桌面组件：淡出动画/贴边吸附/多显示器坐标/全屏特判/设置页开关 | 桌面组件 |
| ?12 | 同步：客户端写路径非真增量；revision 重启回退；mDNS/配对未做；notify 未实现；30 天墓碑清理 | 局域网同步 |
| ?13 | AI：Microsoft.Extensions.AI 未引入（HttpClient 直连）；设置页 UI 未做；AI 入口未接建任务 | AI任务生成 |
| ?14 | 画布：框选/缩放/平移/Delete 键；StepGraphView 占位未接线（触发方式未定案） | 画布视图 |
| ?15 | TimeProvider 注入未在 UI 层强制（测试层已用 FakeTimeProvider） | 架构约定 |
| ?16 | ~~主窗无窗口控制按钮~~ → 已恢复系统边框（lore 决策：主窗保留系统边框）；Alt+F4/关闭 = 隐藏到托盘 | 纸堆主界面 |
