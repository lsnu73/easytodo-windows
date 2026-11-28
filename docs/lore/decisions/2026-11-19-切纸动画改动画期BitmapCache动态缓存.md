# 切纸动画挂「动画期 BitmapCache」而非常驻缓存
- 日期：2026-11-19
- 状态：已采纳
- 关联约束：无新增（阴影烘焙禁实时 DropShadowEffect 决策不变，且与本题互补）
- 关联坑点：pitfalls/2026-11-19-阴影缓存以Geometry实例为键内存泄漏.md（同日的字节预算二次修正）

## 背景

用户实测：快速切换纸张时内存峰值 600MB（停止切换后回落 → 瞬时 GC 垃圾而非泄漏），CPU 总占用仅 3.7% 但风扇狂转。CPU 低 + 风扇高指向 MILCore 合成线程满负荷：WPF 对旋转/缩放变换默认**逐帧重新栅格化**元素矢量内容（噪点纹理、手裁波浪轮廓、烘焙阴影、列表行），快速换纸时 400ms 动画永不停歇。每帧临时位图的高分配速率同时推高 GC 峰值（内存 600MB 的来源）。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：动画期间挂 `CacheMode=BitmapCache`，动画结束移除 | 动画期纸面只栅格化一次成 GPU 纹理，变换/位移全走 GPU；静止时不占纹理内存；内容频繁变化期（卡片拖拽/光标闪烁/hover）无缓存不付「整纸重栅格化」代价 | 每场动画开始/结束各一次全栅格化（与无缓存时的逐帧相比可忽略）；动画期间 GPU 拉伸纹理，文字略软（瞬时，动画结束恢复矢量清晰）；需要 epoch 计数防旧定时器摘缓存 |
| B：所有纸常驻 BitmapCache | 实现最简 | 画布页/画布背纸内卡片拖拽、详情纸光标闪烁、行 hover 都是「缓存内容失效」→ 每次失效整纸重栅格化一次，静止期反复付出大代价；纹理常驻 |
| C：不处理，等 Tauri 重写 | 浏览器合成器线程天然 GPU 化 transform 动画 | 重写成本周级；内存诉求不成立（WebView2 基线不更低）；C 的收益恰是本方案 A 在 WPF 内可拿到的部分 |

## 结论与理由

- 选 A，落点在四个动画入口：`PlaceSheet`/`PlaceDetail`（Choreograph 前）与 `StartUnfold`/`StartFold`（MainWindow.xaml.cs `CacheDuringAnimation`，:837/:859；原 PlayPaperFold 已于 2026-11-19 画布重写中删除，折叠改 Clip 矩形动画）。epoch 计数保证快速连切时上一场动画的收尾定时器不会摘掉进行中动画的缓存。
- 明确**不追求常驻缓存**：本应用的纸面是「高频内容变化」（画布拖卡、光标闪烁、hover 金环）与「高频变换动画」混合体，B 方案把缓存失效变成整纸重栅格化事件，得不偿失。
- 与烘焙阴影决策互补：烘焙解决「模糊逐帧重算」，本决策解决「矢量内容逐帧重栅格化」——两者合起来才消除换纸动画的每帧 CPU 开销。
- 动画结束时移除缓存即恢复矢量渲染，静止视觉质量与改前一致。
- 2026-11-28 补充：窗口 resize 不属于换纸动画。`SizeChanged` 合并到 Render 优先级后强制 `ApplyLayout(animate: false)`，不挂动画缓存；纸张阴影改由 `PaperShadowUpdater` 在停止缩放 120ms 后刷新，避免每个中间尺寸重烘位图。
- 重新评估条件：① 若换纸动画仍有合成线程热点（可用 WPF Performance Suite 验证），下一步是把纸面拆层（阴影层缓存、内容层不缓存）；② 若 Tauri 重写立项，本决策连同阴影烘焙决策一并作废（浏览器侧无对应问题）。

## 相关功能代码

- 功能文档：[atlas/features/纸堆主界面.md](../../atlas/features/纸堆主界面.md)
- 核心文件：`src/easyTodo.App/MainWindow.xaml.cs`（`CacheDuringAnimation` :126，字段 `_cacheEpoch`；PlaceSheet :724 / PlaceDetail :765 / StartUnfold :1012 / StartFold :1057 四个接入点）、`src/easyTodo.App/Infrastructure/ArtBrushes.cs`（PaperShadow 字节预算）、`src/easyTodo.App/Infrastructure/PaperShadowUpdater.cs`（resize 阴影防抖）
