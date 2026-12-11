# 隐性依赖与模块拓扑

<!-- 落点：与某个功能相关的链条 → features/<功能>/map.md；未归属任何功能的链条 → 顶层 map.md。 -->

> 只记「改了 A 会牵连谁」的认知型依赖。技术栈、目录职责、分层图不写在这里，见 `architecture.md`。
> 缺信息留空或标 `?`，禁止编造。

## 模块

### 纸面轮廓与烘焙阴影的同形依赖

- 职责：纸的视觉轮廓 = 纸面 Geometry 与烘焙阴影白底的并集——两者必须同一冻结 Geometry，否则阴影白底把内凹波浪填平（INV-008）
- 关键依赖：`RebuildPaperShape`（SheetView/DaySheet 各一份）→ `PaperBorder.Data` + 内容/噪点/暗角 Clip + `_paperGeo` → `PaperShadowUpdater.Update` → `UpdateShadow` → `ArtBrushes.PaperShadow(w,h,variant,shape)`；主窗 resize 先合并布局并强制无动画，纸张尺寸变化再进入 120ms 阴影防抖
- 易错点：新增纸面或改轮廓生成时漏传 shape 会静默复现直边症状（见 [pitfalls/烘焙阴影白底填平波浪纸缘.md](./pitfalls/烘焙阴影白底填平波浪纸缘.md)）；台历/白板态刻意传 null 走圆角矩形；三态切换（SetCalendarMode/SetWhiteboardMode）必须触发 RebuildPaperShape 重选几何；不要在纸张 `SizeChanged` 中同步重烘阴影，也不要在主窗 resize 布局中挂动画缓存，否则连续缩放会卡顿，见 [pitfalls/窗口缩放同步重烘阴影并重启动画缓存.md](./pitfalls/窗口缩放同步重烘阴影并重启动画缓存.md)
- 决策依据：见 [decisions/2026-11-18-纸壳三态手裁台历白板.md](../../../lore/decisions/2026-11-18-纸壳三态手裁台历白板.md)
- 代码索引：见 [atlas/features/纸堆主界面/README.md](./README.md)

### 纸面控件树缓存与数据版本 `MainWindow.BuildBodies`

- 职责：切纸零重建——body 控件树按 (SheetViewId, TaskListViewModel.DataVersion) 缓存复用
- 关键依赖：DataVersion 只在真正数据变化（TasksChangedMessage → Refresh(dataChanged:true)）时递增；SwitchView 走 Refresh(dataChanged:false) 不动版本
- 易错点：**依赖 RefreshAllSheets 重建 body 的内部状态变化必须显式失效缓存**（如日历翻月 `_sheetBodyCache.Remove(Calendar)`），否则缓存命中翻月不动；新增「改 body 内部状态 + RefreshAllSheets」式交互时检查这一点
- 代码索引：见 [atlas/features/纸堆主界面/README.md](./README.md)

### 标题栏窗口状态与安全内边距

- 职责：标题栏视觉高度、内容边距和 WindowChrome 拖拽带必须随普通/最大化/画布展开状态一起变化
- 关键依赖：`StateChanged` 与画布展开/收起 → `UpdateExpandedChrome` → `TitleBar.Height` / `TitleBarGrid.Margin` / `WindowChrome.CaptionHeight` → `UpdateTitleBarLayout`
- 易错点：只改 XAML 高度会让拖拽带与视觉标题栏不一致；最大化时缺少顶部安全内边距会裁掉搜索框上边框。画布展开时必须把 `CaptionHeight` 归零，恢复时按当前窗口状态还原
- 易错点（坑点）：见 [pitfalls/最大化标题栏搜索框上边框被裁切.md](./pitfalls/最大化标题栏搜索框上边框被裁切.md)
- 代码索引：见 [atlas/features/纸堆主界面/README.md](./README.md)
