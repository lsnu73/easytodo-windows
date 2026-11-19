# §12 WPF 控件映射附录

> 总索引：[纸堆原型-复刻设计文档](../纸堆原型-复刻设计文档.md) · 本文件 = 原 §12

## 12. WPF 控件映射附录

| 原型构造 | WPF 实现 |
|---|---|
| #desk 叠层背景 | Grid + 多层 Rectangle（GradientBrush/DrawingBrush）+ 噪点 ImageBrush |
| sheet / detail | Border（CornerRadius、Background 渐变、Effect 阴影）+ 内层 Grid；位置/旋转/缩放按 [§1.3](01-舞台与布局.md) |
| 当日纸 / 节点详情纸 / 画布背纸 | WPF：`Views/DaySheet.xaml`、主窗 `NodePaper`（第二张 DetailSheet）、`Views/ChainCanvasSheet.xaml`；路由唯一入口 `MainWindow.SyncDetailSheets` |
| 级联布局 | `MainWindow.ApplyLayout`（paperCount/cascade 槽位表/中央档位），[§1.4](01-舞台与布局.md) 为其规格 |
| 展开/折叠 | `MainWindow.ToggleCanvasExpand/ToggleChainExpand/StartUnfold/StartFold/FoldAnim/RestoreFolded`（Clip 矩形单段动画，缩放恒 1），[§7.6](11-展开折叠.md) 为其规格 |
| 纸张状态动画 | TransformGroup + DoubleAnimation×4（同 duration/曲线），或 MatrixAnimationUsingKeyFrames |
| preview/full 两态 | 两个子容器 Visibility 切换（无淡入淡出，原型即直切） |
| 横线纸/点阵/斜纹 | DrawingBrush（TileMode=Tile，Viewport 绝对 px） |
| 噪点 | 预渲染 120×120 PNG ImageBrush |
| 滚动 fbody/dbody/pkl | ScrollViewer + 细滚动条 Style（[§5.4](04-纸张外壳.md)） |
| titem / tlnode / cc / pk | Button 模板或 Border+MouseLeftButtonUp；hover 用 VisualStateManager 或 Trigger |
| ck 圆圈 | ToggleButton 模板（圆 + ✓ Path） |
| chips | ItemsControl + DataTemplate（Border r9） |
| 下拉 reminder/repeat/remU | ComboBox 自定义模板（边/圆角/聚焦环按 [§7.2](08-详情与时间线.md)） |
| date / time 输入 | DatePicker + 掩码 TextBox（或自绘日历弹层）；视觉按字段控件通用规格 |
| note 多行 | TextBox AcceptsReturn=True TextWrapping=Wrap MinHeight=104 VerticalScrollBarVisibility=Auto |
| SVG 连线/箭头/临时线 | Path + PathFigure/BezierSegment；箭头=终点切线旋转的三角 Path；命中=同几何 StrokeThickness=14 透明 |
| pointer capture 拖拽 | UIElement.CaptureMouse + MouseMove/Up；坐标换算按 [§6.3](07-画布页.md)（不补偿缩放，与原型一致） |
| elementFromPoint | VisualTreeHelper.HitTest 或 InputManager 命中 |
| letter-spacing | 附加属性逐字排布（serif/hand 文本均需） |
| aspect-ratio 1.15 | 日格 Height 绑定 Width×(1/1.15)（IValueConverter 或自定义 Panel） |
| fixed 铜牌/hint/snack | 外层 Grid 对齐 + Margin；snack 垂直位移用 TranslateTransform 动画 |
| 声音 | 预渲染 WAV + SoundPlayer/NAudio |
| 字体 | 嵌入 TTF + 复合 FontFamily 回退链 |
| z-index | Panel.ZIndex |
| localStorage | 原型无；C# 按开发文档持久化 |

已知原型限制（复刻时保持一致，不要"修好"）：
1. 详情打开时画布拖拽/临时线不做中央纸缩放补偿。
2. 返回栈单级（根+节点两纸；节点内再钻取替换节点纸而非压栈）。
3. 同步/提醒/重复仅模型与视觉状态，无真实调度。
4. 当日纸不做顺序过滤（列表页才过滤）。
5. 解析 chip 与 parseWhen 为 lite 正则，不处理农历/跨年歧义等。
6. HTML 原型 steps 为内嵌数组（WPF 为带 ParentTaskId 的子任务）；背纸 step 卡片无 port/cx。
7. 背纸拖拽坐标 chPos 会话级，不随换根/关闭清理。