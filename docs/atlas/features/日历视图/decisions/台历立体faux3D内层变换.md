# 台历立体用 faux-3D 内层变换（ScaleY+Skew），不引入 WPF 3D

- 状态：已废弃
- 关联约束：无新增
- 关联坑点：无

## 废弃结论（先看这一节）

立体方案已删除，台历回到二维外壳：`src/easyTodo.App/Views/SheetView.xaml` 恢复 7377a81 的纸部件参数，`src/easyTodo.App/Views/SheetView.xaml.cs` 删掉 PoseRoot/Tent 层与 `ApplyStandPose`/`UpdateTent`/`ResetTent`/`EnsureCoilRings`/`StandWarp` 及立体常量，`src/easyTodo.App/App.xaml` 站姿画刷与 `ArtBrushes.PaperShadow` 的 `"stand"`/`"standHover"` 阴影变体一并清除。废弃理由（用户定案，两条都是硬约束）：

1. **尺寸悖论**：要保持可信的三维透视，正交投影把立面压到原高的 cos(倾角)≈0.55，台历内容区随之缩水——要么把台历整体撑得比其它纸张大（破坏纸堆同宽同高的复刻口径），要么视觉上比纸张小（用户实测反馈「模型比纸张模型都要小」）。两条路都不可接受，且这是投影几何的必然结果，不是调参能解决的。
2. **手机版必须复刻电脑版页面**：立体是靠固定像素比例（ScaleY/Skew/边距探出）烘焙出来的视觉假象，在小屏手机上要么压到不可读、要么占满屏；二维外壳才能随窗口尺寸等比复刻。

**重新评估条件**：①手机版不再要求与电脑版同版面；②且改用真正的 3D（Viewport3D 或按视口自适应的投影参数）而不是本决策的定比例 faux-3D。二者不同时成立就不要重走这条路。

## 背景

easytodo.md 任务5：俯视主窗口时所有纸张平躺，台历改立体——只有移到中央才平躺显示日期。WPF 无 PlaneProjection（那是 Silverlight/WinRT 的），Viewport3D 成本过高；台历壳是红底板/底座/叠页/双线圈的自绘结构。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：faux-3D——内层 PoseRoot 挂 TransformGroup(ScaleY .88 + SkewX -7°)，RenderTransformOrigin=(0.5,1.0) 底边锚定；纸堆态站姿、中央态 300ms 归零 | 便宜、动画与既有 Choreograph 风格一致、不碰布局引擎占用的 SheetView.RenderTransform | 不是真透视（梯形畸变做不出来）；角度是视觉估值 |
| B：Viewport3D 真透视 | 几何正确 | 整个台历壳要重画成 3D 网格，命中测试/材质/文本全变 3D 问题，成本数量级不对 |
| C：改 SheetView 自身 RenderTransform 叠加 | 少一层容器 | 该变换被 MainWindow.ApplyLayout 布局引擎占用（Rotate/Scale 切纸动画），叠加必冲突 |

## 结论与理由

方案 A。要点：
- 变换必须挂在**内层 PoseRoot**（SheetView.xaml 新增容器包全部内容含烘焙纸影 ShadowImage）——纸影随站姿一起压缩，否则站姿上缘露出阴影白底（INV-008 同类「影与形分离」症状）；SheetView 自身的 RenderTransform 是布局引擎领地，禁碰。
- 原点 (0.5, 1.0)：底座贴桌不动，站姿向「纸内」压缩。
- 触发点在 `OnIsCenterChanged → UpdateMode → ApplyStandPose(true)`；AnimationsEnabled=false 或首次显示（Loaded 前）直接落位，Loaded 时再 snap 一次取消残留动画。
- 参数 ScaleY=0.88 / SkewX=-7.0 是视觉估值（atlas ?28），用户实测后可只调这两个常量。
- 重新评估条件：见文首「废弃结论」节——本条原写「用户要求真透视/光影旋转效果时再议 Viewport3D」，实际触发废弃的是尺寸悖论与手机版复刻要求。

## 修订缘由

2026-11-22 整体回退为二维平面台历

- 视角由「正前方 3/4」改为「**正上方俯视**」（用户给 A 字帐篷台历参考图，指出场景是俯视木桌、应从上方往下看）。参数：StandScaleY .88→.55（帐篷立面倾角≈56° 的 cos 投影）、StandSkewX -7°→0（正上方无侧倾）；新增两条与立面压缩同一拍缓动的辅助面——CalendarBack 背板向后（远离观者/屏幕上方）探出 = 帐篷背脸、CalendarBase 底座向前（靠近观者/屏幕下方）前伸加厚 = A 字底脚；物理依据：纯俯视正交投影中立面带高 = 高度×cos(倾角)、锚定在底脚前缘，顶线圈（双线圈）随压自然成横带。参数仍为视觉估值，实测后只调 SheetView 顶部的常量。
- **方案废弃并整体回退二维**。用户给出两条不可调和的约束（立体要么撑大台历破坏纸堆同宽口径、要么视觉比纸张小；手机版必须复刻电脑版页面而小屏放不下立体），三轮视觉改版（前视 3/4 → 俯视压缩 → 俯视加背板/底脚）均未通过实测。代码侧删除 SheetView 的 PoseRoot/Tent 层与全部站姿方法与常量、App.xaml 站姿画刷、ArtBrushes 的 `"stand"`/`"standHover"` 阴影变体；`SheetView.xaml` 以 `7377a81`（立体引入前的最后一个二维提交）为基准恢复，后续非立体功能（活页纸壳、金色柔光、窄屏字号、「日历」预览标题字号字距）全部保留。立体版源码备份于 `%TEMP%\tent3d-backup\`。本条保留的价值：候选方案表（Viewport3D 成本、SheetView.RenderTransform 是布局引擎领地禁碰）与「影与形分离」INV-008 教训仍然成立，未来若重做立体必须先读这一节。

## 相关功能代码

- 功能文档：[atlas/features/日历视图.md](../README.md)（台历外壳段已改写回二维）
- 核心文件：立体代码已删除，现存 `src/easyTodo.App/Views/SheetView.xaml.cs` 的 `SetCalendarMode`（二维红头/底板/底座/叠页/双线圈切换）

