using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using easyTodo.App.Infrastructure;
using easyTodo.App.ViewModels;

namespace easyTodo.App.Views;

/// <summary>
/// 一张纸（交互模型 .sheet）：纸堆态露预览，中央态展示完整视图。
/// 头部/预览文案由 MainWindow 按视图注入；页身/页脚由外部注入 ContentControl。
/// 纸壳四态：手裁纸感（trash 等）/ 台历（calendar）/ 白板（canvas）/ 横线活页纸（today/tomorrow/week/undated，任务6）。
/// </summary>
public partial class SheetView : UserControl
{
    public static readonly DependencyProperty IsCenterProperty = DependencyProperty.Register(
        nameof(IsCenter), typeof(bool), typeof(SheetView),
        new PropertyMetadata(false, OnIsCenterChanged));

    private static readonly Dictionary<string, string> Scribbles = new()
    {
        ["today"] = "秩序，从一张纸开始。",
        ["tomorrow"] = "明天的事，明天再慌。",
        ["week"] = "一周摊开，心里有数。",
        ["calendar"] = "格子是时间的抽屉。",
        ["canvas"] = "连线即父子，落笔即关系。",
        ["undated"] = "没想好什么时候，先记下来。",
        ["trash"] = "揉掉的纸，也留三十天。",
    };

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["today"] = "今天", ["tomorrow"] = "明天", ["week"] = "近7天", ["calendar"] = "日历",
        ["canvas"] = "画布", ["undated"] = "未定时", ["trash"] = "已删除",
    };

    // ===== 台历立体站姿（任务5，2026-11-21 二次改版：视角从前方 3/4 改为正上方俯视） =====
    // 场景是俯视木桌（所有纸张平躺），台历按参考图 A 字帐篷模型立起，但投影改为**正上方往下看**：
    // 立面强压缩（倾角≈56° 的 cos 投影）、无侧倾；背板向屏幕上方（远离观者）探出=帐篷背脸；
    // 底座向屏幕下方（靠近观者）前伸加宽=A 字底脚。中央态动画归零（平躺可读）。
    /// <summary>俯视投影纵向压缩（帐篷立面倾角的 cos）；角度按视觉可调。</summary>
    private const double StandScaleY = 0.55;
    /// <summary>正上方俯视无侧倾（旧版正前方 3/4 视角的 SkewX=-7° 已废除）。</summary>
    private const double StandSkewX = 0.0;
    /// <summary>站姿背板外扩（帐篷背脸向观者后方探出）；平躺态还原原值。</summary>
    private static readonly Thickness StandBackMargin = new(-8, -16, -8, -18);
    private static readonly Thickness FlatBackMargin = new(-8, -4, -8, -18);
    /// <summary>站姿底座前伸（A 字底脚向观者方向加宽加厚）。</summary>
    private const double StandBaseHeight = 22;
    private const double FlatBaseHeight = 14;
    private static readonly Thickness StandBaseMargin = new(0, 0, 0, -26);
    private static readonly Thickness FlatBaseMargin = new(0, 0, 0, -16);

    private bool _calendar;
    private bool _whiteboard;
    private bool _looseLeaf;
    private bool _trashTone;
    private bool _mob;
    private bool _mobSet;
    private bool _shown; // 首次显示（Loaded）前一律直接落位站姿，不播动画
    private string _shadowVariant = "pile";
    private Geometry? _paperGeo;
    private string _shadowShapeKey = ""; // 轮廓身份指纹（形态/种子/裁角，不含尺寸）——缓存键不能用 Geometry 实例（泄漏）
    private readonly ScaleTransform _poseScale;
    private readonly SkewTransform _poseSkew;

    public SheetView()
    {
        InitializeComponent();
        DataContext = this;
        NoiseLayer.Fill = ArtBrushes.Noise(0.10);
        CalendarRings.Background = ArtBrushes.SpiralCoil;
        BodyHost.Background = ArtBrushes.Ruling;
        Tape.Data = ArtBrushes.TornTape();
        PaperShade.Fill = ArtBrushes.PaperVignette;
        // 任务6：活页纸面层画刷与三枚打孔（纵位在 RebuildPaperShape 随尺寸摆放）
        LooseLeafSheen.Fill = ArtBrushes.LooseLeafSheen;
        LooseLeafMarginLine.Fill = ArtBrushes.LooseLeafMargin;
        // 静态横格层退场：横格改挂在列表内容 StackPanel 背景上随滚动走（MainWindow.BuildListBody），
        // 列表滚到哪行都坐在格线上；纸面层只留高光/装订线/打孔这些不随内容动的纸部件
        LooseLeafRules.Visibility = Visibility.Collapsed;
        LooseLeafMarginLine.Fill = ArtBrushes.LooseLeafMargin;
        for (var i = 0; i < 3; i++)
        {
            var hole = ArtBrushes.LooseLeafHole();
            Canvas.SetLeft(hole, 16);
            LooseLeafHoles.Children.Add(hole);
        }
        // 任务5：台历立体站姿走内层变换（SheetView 自身 RenderTransform 被布局引擎占用，禁碰）；
        // 原点取纸底中点——站姿压缩/侧倾时底座贴桌不动
        _poseScale = new ScaleTransform(1, 1);
        _poseSkew = new SkewTransform(0, 0);
        PoseRoot.RenderTransform = new TransformGroup { Children = { _poseScale, _poseSkew } };
        PoseRoot.RenderTransformOrigin = new Point(0.5, 1.0);
        SizeChanged += (_, _) => { UpdatePreviewLines(); RebuildPaperShape(); UpdateLooseLeafPhase(); };
        // 中央态头部高度变化时横格相位跟随（锚定页身顶）；预览态由 UpdateMode 归零
        HeaderBand.SizeChanged += (_, _) => UpdateLooseLeafPhase();
        MouseEnter += OnHoverEnter;
        MouseLeave += OnHoverLeave;
        Loaded += (_, _) =>
        {
            _shown = true;
            ApplyStandPose(false); // 首次显示直接落位：取消 Loaded 前可能已挂上的动画
        };
        // 显式初始化纸面模式：IsCenter 默认值 false 与 ApplyLayout 赋值相同，DP 变化回调不触发，
        // 否则启动时非中央纸 PreviewPanel/FullPanel 双双保持 Collapsed → 空白纸壳（2026-11-19 修复）
        UpdateMode();
    }

    public bool IsCenter
    {
        get => (bool)GetValue(IsCenterProperty);
        set => SetValue(IsCenterProperty, value);
    }

    public string ViewKey { get; set; } = "today";

    public int ViewIndex { get; set; } = 1;

    private static void OnIsCenterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var s = (SheetView)d;
        s.UpdateMode();
    }

    private void UpdateMode()
    {
        var center = IsCenter;
        FullPanel.Visibility = center ? Visibility.Visible : Visibility.Collapsed;
        PreviewPanel.Visibility = center ? Visibility.Collapsed : Visibility.Visible;
        Tape.Visibility = center && !_calendar && !_whiteboard && !_looseLeaf ? Visibility.Visible : Visibility.Collapsed;
        _shadowVariant = center ? "sheet" : _calendar ? "stand" : "pile";
        UpdateLooseLeafPhase();
        UpdateShadow();
        if (center) HoverRing.Visibility = Visibility.Collapsed;
        Cursor = center ? null : System.Windows.Input.Cursors.Hand;
        ApplyStandPose(true); // 任务5 翻转触发点：IsCenter 变化处——中央平躺 / 纸堆站立
    }

    /// <summary>设置预览与头部文案（MainWindow 调用）。</summary>
    public void ApplyTexts(int count, string countSuffix, (string Num, string Title, string Sub, string Count)? head, bool greenNum)
    {
        PreviewIndex.Text = $" {ViewIndex:00}";
        PreviewTitle.Text = Labels.GetValueOrDefault(ViewKey, ViewKey);
        PreviewCount.Text = $"{count} {countSuffix}";
        PreviewScribble.Text = Scribbles.GetValueOrDefault(ViewKey, "");
        UpdatePreviewLines();

        if (head is { } h)
        {
            HeadNum.Text = h.Num;
            HeadTitle.Text = h.Title;
            HeadSub.Text = h.Sub;
            HeadCount.Text = h.Count;
            if (!_calendar && !_whiteboard)
                HeadNum.Foreground = greenNum
                    ? (Brush)Application.Current.Resources["GreenBrush"]
                    : (Brush)Application.Current.Resources["RedBrush"];
        }
    }

    public void SetBody(object content, object? footer = null)
    {
        BodyHost.Content = content;
        FooterHost.Content = footer;
    }

    /// <summary>台历形态：红头白字、双线圈、卡纸底板 + 底座 + 叠页，隐藏胶带。</summary>
    public void SetCalendarMode(bool on)
    {
        if (_calendar == on) return;
        _calendar = on;
        PaperTint.Opacity = on ? 1 : 0;
        CalendarRings.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        CalendarBack.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        CalendarBase.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        CalendarPages.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        HeaderBand.CornerRadius = on ? new CornerRadius(3, 5, 0, 0) : new CornerRadius(0);
        HeaderRule.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        BodyHost.Background = on || _looseLeaf ? null : ArtBrushes.Ruling;
        if (on)
        {
            HeaderBand.Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromRgb(0xB0, 0x3A, 0x3A), 0),
                    new GradientStop(Color.FromRgb(0x8F, 0x27, 0x29), 1),
                },
            };
            NumChip.Background = new SolidColorBrush(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF));
            NumChip.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
            NumChip.BorderThickness = new Thickness(1);
            NumChip.CornerRadius = new CornerRadius(6);
            NumChip.Padding = new Thickness(8, 0, 8, 0);
            HeadNum.Foreground = Brushes.White;
            HeadTitle.Foreground = Brushes.White;
            HeadSub.Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
            HeadCount.Foreground = Brushes.White;
            // 任务9：台历红头右上角不显示代办数量，换成 wifi 手动刷新钮（MainWindow 挂入 HeadRightHost）
            HeadCount.Visibility = Visibility.Collapsed;
            HeadRightHost.Visibility = Visibility.Visible;
        }
        else
        {
            HeaderBand.Background = null;
            NumChip.Background = null;
            NumChip.BorderThickness = new Thickness(0);
            NumChip.Padding = new Thickness(0);
            HeadTitle.Foreground = (Brush)Application.Current.Resources["InkBrush"];
            HeadSub.Foreground = (Brush)Application.Current.Resources["Ink2Brush"];
            HeadCount.Foreground = (Brush)Application.Current.Resources["Ink3Brush"];
            HeadCount.Visibility = Visibility.Visible;
            HeadRightHost.Visibility = Visibility.Collapsed;
        }
        Tape.Visibility = IsCenter && !on && !_whiteboard && !_looseLeaf ? Visibility.Visible : Visibility.Collapsed;
        _shadowVariant = IsCenter ? "sheet" : on ? "stand" : "pile";
        ApplySurface();
        RebuildPaperShape();
        ApplyStandPose(false); // 形态切换直接落位（出现即站好/躺平），不播动画
    }

    /// <summary>白板形态：铝框白面、无胶带无横线，页头马克笔蓝字。</summary>
    public void SetWhiteboardMode(bool on)
    {
        if (_whiteboard == on) return;
        _whiteboard = on;
        NoiseLayer.Fill = on ? null : ArtBrushes.Noise(0.10);
        BodyHost.Background = on || _looseLeaf ? null : ArtBrushes.Ruling;
        HeadTitle.FontFamily = (FontFamily)Application.Current.Resources[on ? "HandFont" : "SerifFont"];
        HeadTitle.Foreground = on
            ? (Brush)Application.Current.Resources["BlueBrush"]
            : (Brush)Application.Current.Resources["InkBrush"];
        if (on) HeadNum.Foreground = (Brush)Application.Current.Resources["BlueBrush"];
        BoardFrame.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        HeaderBand.BorderBrush = new SolidColorBrush(on ? Color.FromArgb(0x66, 0x2F, 0x5D, 0x8A) : Color.FromArgb(0x73, 0xB0, 0x3A, 0x3A));
        HeaderRule.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Tape.Visibility = IsCenter && !on && !_calendar && !_looseLeaf ? Visibility.Visible : Visibility.Collapsed;
        ApplySurface();
        RebuildPaperShape();
    }

    /// <summary>横线活页纸形态（任务6）：today/tomorrow/week/undated 四张列表纸（当日纸由 DaySheet 自带同壳）。
    /// 方正轮廓 + 42px 横格 + 朱红装订线 + 三枚打孔；无折角/撕边胶带/老化暗角，噪点保留。由 ApplyTone 按 ViewKey 判定。</summary>
    public void ApplyLooseLeafMode(bool on)
    {
        _looseLeaf = on;
        LooseLeafOverlay.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        BodyHost.Background = on || _calendar || _whiteboard ? null : ArtBrushes.Ruling;
        Tape.Visibility = IsCenter && !on && !_calendar && !_whiteboard ? Visibility.Visible : Visibility.Collapsed;
        HeaderGrid.Margin = on ? new Thickness(66, 16, 26, 10) : new Thickness(22, 16, 22, 10);
        HeaderRule.Visibility = !on && !_calendar && !_whiteboard ? Visibility.Visible : Visibility.Collapsed;
        HoverRing.CornerRadius = on ? new CornerRadius(0) : new CornerRadius(3, 5, 4, 6);
        UpdateLooseLeafPhase();
        ApplySurface();
        RebuildPaperShape();
    }

    /// <summary>纸面气质：默认 / 已删除（灰纸）。任务6：四张列表纸由 ViewKey 判定换活页纸壳。</summary>
    public void ApplyTone(string viewKey)
    {
        _trashTone = viewKey == "trash";
        ApplyLooseLeafMode(viewKey is "today" or "tomorrow" or "week" or "undated");
    }

    /// <summary>金色柔光扫过纸面（记下飞纸条到达的落点反馈，2026-11-21）：扫光形状复用纸面轮廓 PaperBorder.Data
    /// （手裁/台历圆角/活页纸方正同形同源），金色窄带沿 X 相对包围盒平移一次扫过，纸缘同时描金发亮；
    /// 挂 PoseRoot 顶层随站姿/纸影位姿一起走，IsHitTestVisible=false 不拦交互；AnimationsEnabled=false 不播。</summary>
    public void PlayGoldSweep()
    {
        if (!MainWindow.AnimationsEnabled || PaperBorder.Data is null) return;
        var gold = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0), // MappingMode 默认 RelativeToBoundingBox：窄带居中，两侧透明
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x00, 0xF5, 0xD9, 0x8A), 0),
                new GradientStop(Color.FromArgb(0x00, 0xF5, 0xD9, 0x8A), 0.32),
                new GradientStop(Color.FromArgb(0xB0, 0xFF, 0xE3, 0xA3), 0.5),
                new GradientStop(Color.FromArgb(0x00, 0xF5, 0xD9, 0x8A), 0.68),
                new GradientStop(Color.FromArgb(0x00, 0xF5, 0xD9, 0x8A), 1),
            },
        };
        var slide = new TranslateTransform(-1, 0);
        gold.RelativeTransform = slide; // X: -1→1 即窄带从纸左缘外扫到右缘外，恰好一次
        var sweep = new System.Windows.Shapes.Path
        {
            Data = PaperBorder.Data,
            Fill = gold,
            Stroke = new SolidColorBrush(Color.FromArgb(0xB8, 0xD9, 0xB1, 0x5C)), // 边框描金
            StrokeThickness = 1.2,
            IsHitTestVisible = false,
        };
        PoseRoot.Children.Add(sweep);

        var dur = TimeSpan.FromMilliseconds(680);
        var ease = CubicBezierEase.Snack;
        slide.BeginAnimation(TranslateTransform.XProperty, null);
        slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-1, 1, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.18)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.72)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
        sweep.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);

        var t = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            { Interval = dur + TimeSpan.FromMilliseconds(80) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            PoseRoot.Children.Remove(sweep);
        };
        t.Start();
    }

    private void ApplySurface()
    {
        if (_looseLeaf)
        {
            // 任务6：活页纸面——暖白漂白浆渐变（横格/装订线/打孔在 LooseLeafOverlay 层）
            PaperBorder.Fill = ArtBrushes.LooseLeafSurface;
            PaperBorder.Stroke = new SolidColorBrush(Color.FromRgb(0xD8, 0xCC, 0xB0));
            PaperBorder.StrokeThickness = 0.5;
        }
        else if (_whiteboard)
        {
            PaperBorder.Fill = (Brush)Application.Current.Resources["WhiteboardSurface"];
            PaperBorder.Stroke = new SolidColorBrush(Color.FromRgb(0xB9, 0xC0, 0xC7));
            PaperBorder.StrokeThickness = 0.5;
        }
        else
        {
            PaperBorder.Fill = (Brush)Application.Current.Resources[_trashTone ? "TrashPaperGradient" : "PaperGradient"];
            PaperBorder.Stroke = new SolidColorBrush(Color.FromRgb(0xD8, 0xCC, 0xB0));
            PaperBorder.StrokeThickness = 0.5;
        }
    }

    /// <summary>按当前尺寸重建纸轮廓：活页纸态方正矩形（无圆角无波浪）；日历/白板态圆角矩形；纸态手裁波浪 + 折角。
    /// 内容/噪点/面层同形裁剪。INV-008：纸影 PaperShadow 的 shape 参数与纸面同形。</summary>
    private void RebuildPaperShape()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        Geometry geo;
        if (_looseLeaf)
        {
            // 任务6：活页纸就是方方正正的一张——四边方正、无圆角无波浪，无折角/暗角
            geo = new RectangleGeometry(new Rect(0, 0, w, h));
            DogEar.Visibility = Visibility.Collapsed;
            DogEarShadow.Visibility = Visibility.Collapsed;
            PaperShade.Visibility = Visibility.Collapsed;
            ArtBrushes.PositionLooseLeafHoles(LooseLeafHoles, h);
            _shadowShapeKey = "#loose";
        }
        else if (_calendar || _whiteboard)
        {
            geo = new RectangleGeometry(new Rect(0, 0, w, h), 4, 4);
            DogEar.Visibility = Visibility.Collapsed;
            DogEarShadow.Visibility = Visibility.Collapsed;
            PaperShade.Visibility = Visibility.Collapsed;
            _shadowShapeKey = "#rect";
        }
        else
        {
            var cut = _trashTone ? 0 : 16 + ViewIndex % 3 * 5;
            geo = ArtBrushes.PaperOutline(w, h, ViewIndex * 97 + 13, cut);
            if (cut > 0)
            {
                DogEar.Data = ArtBrushes.DogEarFold(w, h, cut);
                DogEarShadow.Data = DogEar.Data;
                DogEar.Visibility = Visibility.Visible;
                DogEarShadow.Visibility = Visibility.Visible;
            }
            else
            {
                DogEar.Visibility = Visibility.Collapsed;
                DogEarShadow.Visibility = Visibility.Collapsed;
            }
            PaperShade.Visibility = Visibility.Visible;
            _shadowShapeKey = $"#out-{ViewIndex * 97 + 13}-{_trashTone}";
        }
        geo.Freeze();
        PaperBorder.Data = geo;
        FullPanel.Clip = geo;
        PreviewPanel.Clip = geo;
        NoiseLayer.Clip = geo;
        PaperShade.Clip = geo;
        LooseLeafOverlay.Clip = geo;
        _paperGeo = geo;
        UpdateShadow();
    }

    /// <summary>活页纸横格相位：锚定页身顶（中央态头部之下），行高对齐只需 LooseLeafPitch 的倍数偏移；
    /// 预览态无头部，横格从纸顶铺起。头部高度动态（文案/字号变化），挂 SizeChanged 跟随。</summary>
    private void UpdateLooseLeafPhase()
    {
        LooseLeafRules.Margin = new Thickness(0, IsCenter ? HeaderBand.ActualHeight : 0, 0, 0);
    }

    /// <summary>窄窗口排版（设计文档 §10：mob 断点 W&lt;760）。</summary>
    public void ApplyMob(bool mob)
    {
        if (_mobSet && _mob == mob) return;
        _mobSet = true;
        _mob = mob;
        PreviewTitle.FontSize = mob ? 30 : 44;
        PreviewScribble.FontSize = mob ? 12 : 15;
        HeadNum.FontSize = mob ? 34 : 46;
    }

    private void UpdatePreviewLines()
    {
        var w = ActualWidth * 0.78;
        if (w <= 0) w = 440;
        PreviewLines.Width = w;
        if (PreviewLines.Children.Count == 4)
        {
            ((FrameworkElement)PreviewLines.Children[0]).Width = w;
            ((FrameworkElement)PreviewLines.Children[1]).Width = w * 0.82;
            ((FrameworkElement)PreviewLines.Children[2]).Width = w * 0.64;
            ((FrameworkElement)PreviewLines.Children[3]).Width = w * 0.73;
        }
    }

    private void OnHoverEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (IsCenter) return;
        HoverRing.Visibility = Visibility.Visible;
        _shadowVariant = _calendar ? "standHover" : "pileHover";
        UpdateShadow();
    }

    private void OnHoverLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HoverRing.Visibility = Visibility.Collapsed;
        if (!IsCenter)
        {
            _shadowVariant = _calendar ? "stand" : "pile";
            UpdateShadow();
        }
    }

    /// <summary>台历立体（任务5）：日历态纸堆预览（IsCenter=false）呈现 faux-3D 站姿，中央态动画归零平躺。
    /// 走内层变换（PoseRoot），不碰 SheetView 自身 RenderTransform；时长/缓动与 MainWindow.Choreograph 同款（300ms Paper）；
    /// AnimationsEnabled 关闭或首次显示（Loaded 前）直接落位，不播动画。</summary>
    private void ApplyStandPose(bool animate)
    {
        var stand = _calendar && !IsCenter;
        var scaleY = stand ? StandScaleY : 1.0;
        var skewX = stand ? StandSkewX : 0.0;
        var backMargin = stand ? StandBackMargin : FlatBackMargin;
        var baseHeight = stand ? StandBaseHeight : FlatBaseHeight;
        var baseMargin = stand ? StandBaseMargin : FlatBaseMargin;

        var instant = !_shown || !animate || !MainWindow.AnimationsEnabled
            || (_poseScale.ScaleY == scaleY && _poseSkew.AngleX == skewX
                && CalendarBack.Margin == backMargin && CalendarBase.Height == baseHeight);
        if (instant)
        {
            _poseScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _poseSkew.BeginAnimation(SkewTransform.AngleXProperty, null);
            CalendarBack.BeginAnimation(MarginProperty, null);
            CalendarBase.BeginAnimation(MarginProperty, null);
            CalendarBase.BeginAnimation(HeightProperty, null);
            _poseScale.ScaleY = scaleY;
            _poseSkew.AngleX = skewX;
            CalendarBack.Margin = backMargin;
            CalendarBase.Height = baseHeight;
            CalendarBase.Margin = baseMargin;
            return;
        }
        var dur = new Duration(TimeSpan.FromMilliseconds(300));
        var ease = CubicBezierEase.Paper;
        _poseScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(scaleY, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
        _poseSkew.BeginAnimation(SkewTransform.AngleXProperty,
            new DoubleAnimation(skewX, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
        // 俯视帐篷的两条辅助面同步缓动：背脸向后探出、A 字底脚向前伸（跟立面压缩同一拍）
        CalendarBack.BeginAnimation(MarginProperty,
            new ThicknessAnimation(backMargin, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
        CalendarBase.BeginAnimation(MarginProperty,
            new ThicknessAnimation(baseMargin, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
        CalendarBase.BeginAnimation(HeightProperty,
            new DoubleAnimation(baseHeight, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
    }

    private void UpdateShadow()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var s = ArtBrushes.PaperShadow(w, h, _shadowVariant, _paperGeo, _shadowShapeKey);
        ShadowImage.Source = s.Source;
        ShadowImage.Margin = new Thickness(-s.Pad, -s.Pad, -s.Pad, -(s.Pad + s.ExtraBottom));
    }
}
