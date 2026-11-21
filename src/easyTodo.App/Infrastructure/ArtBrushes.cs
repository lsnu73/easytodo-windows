using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace easyTodo.App.Infrastructure;

/// <summary>程序化纹理（设计文档 §2.3 / §3.1 / §5.4 / §6.2）：噪点、横线纸、木板缝、日历斜纹、装订环。</summary>
public static class ArtBrushes
{
    private static ImageSource? _noiseImage;
    private static Brush? _ruling;
    private static Brush? _deskLines;
    private static Brush? _plankSeams;
    private static Brush? _calendarDim;
    private static Brush? _paperVignette;
    private static Brush? _spiralCoil;
    private static Brush? _whiteboardDots;

    /// <summary>120×120 灰度噪点（确定性种子），Tile 平铺。opacity 由使用处控制（纸 .09 / 桌面 .15）。</summary>
    public static Brush Noise(double opacity)
    {
        if (_noiseImage is null)
        {
            const int size = 120;
            var bmp = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
            var pixels = new byte[size * size * 4];
            var rnd = new Random(20261118);
            for (var i = 0; i < size * size; i++)
            {
                var v = (byte)rnd.Next(110, 150);
                var o = i * 4;
                pixels[o] = v;
                pixels[o + 1] = v;
                pixels[o + 2] = v;
                pixels[o + 3] = 255;
            }
            bmp.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
            bmp.Freeze();
            _noiseImage = bmp;
        }

        var brush = new ImageBrush(_noiseImage)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 120, 120),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
            Opacity = opacity,
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>页身横线纸：每 31px 一条 1px 蓝线（rgba(47,93,138,.10)）。</summary>
    public static Brush Ruling => _ruling ??= Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 1, 31),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 1, 31))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x1A, 0x2F, 0x5D, 0x8A)), null, new RectangleGeometry(new Rect(0, 30, 1, 1))),
            },
        },
    });

    /// <summary>活页纸横格档距（任务6）：42px 一档（2026-11-21 用户实测后由 28px 增大 1/2）。BuildItemRow 行高
    /// 对齐以该常量为准——行高应设 42，线画在每档最后 1px（档内 y=41），行底像素恰好压在格线上。</summary>
    public const double LooseLeafPitch = 42.0;

    private static Brush? _looseLeafSurface;
    private static Brush? _looseLeafRuling;
    private static Brush? _looseLeafSheen;

    /// <summary>活页纸面底色：漂白浆暖白垂直渐变（原型 .paper 基底 #F8F3E6 → #EFE7D2）。</summary>
    public static Brush LooseLeafSurface => _looseLeafSurface ??= Freeze(new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0xF8, 0xF3, 0xE6), 0),
            new GradientStop(Color.FromRgb(0xEF, 0xE7, 0xD2), 1),
        },
    });

    /// <summary>活页纸横格：每 42px（LooseLeafPitch）一条 1px 蓝灰线 rgba(88,120,152,.34)，线在档底（档距原型 28px 增大 1/2 后的口径）。</summary>
    public static Brush LooseLeafRuling => _looseLeafRuling ??= Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 1, LooseLeafPitch),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 1, LooseLeafPitch))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x57, 0x58, 0x78, 0x98)), null,
                    new RectangleGeometry(new Rect(0, LooseLeafPitch - 1, 1, 1))),
            },
        },
    });

    /// <summary>活页纸斜向高光（原型 .paper 基底第二层）：100° 白光 .38 → 38% 处透明。</summary>
    public static Brush LooseLeafSheen => _looseLeafSheen ??= Freeze(new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 0.22),
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0x61, 0xFF, 0xFF, 0xFF), 0),
            new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.38),
        },
    });

    /// <summary>朱红装订线（原型 .paper::before）：rgba(184,78,70,.52)，画在左缘 46px 处（使用处定 Margin）。</summary>
    public static readonly Brush LooseLeafMargin = Freeze(new SolidColorBrush(Color.FromArgb(0x85, 0xB8, 0x4E, 0x46)));

    /// <summary>活页纸打孔（原型 .hole）：Ø15 深色桌面透出 #171D25 + 顶部内凹阴影（inset 0 2px 3px 黑 .6），
    /// 孔沿下缘一道 1px 白高光（0 1px 0 白 .55）——用垫底的白色椭圆下移 1px 露出下弦实现。</summary>
    public static FrameworkElement LooseLeafHole()
    {
        var glow = new Ellipse
        {
            Width = 15,
            Height = 15,
            Fill = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)),
            RenderTransform = new TranslateTransform(0, 1),
        };
        var hole = new Ellipse
        {
            Width = 15,
            Height = 15,
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromRgb(0x09, 0x0C, 0x10), 0),
                    new GradientStop(Color.FromRgb(0x17, 0x1D, 0x25), 0.3),
                    new GradientStop(Color.FromRgb(0x17, 0x1D, 0x25), 1),
                },
            },
        };
        return new Grid { Width = 15, Height = 15, Children = { glow, hole } };
    }

    /// <summary>活页纸三枚打孔纵位（原型 .hole.h1/h2/h3）：top 17% / 垂直居中 / bottom 17%。</summary>
    public static void PositionLooseLeafHoles(Canvas holes, double height)
    {
        if (holes.Children.Count < 3) return;
        Canvas.SetTop(holes.Children[0], height * 0.17);
        Canvas.SetTop(holes.Children[1], height * 0.5 - 7.5);
        Canvas.SetTop(holes.Children[2], height * (1 - 0.17) - 15);
    }

    /// <summary>桌面横向细纹：rgba(255,255,255,.035) 1px / 6px 周期。</summary>
    public static Brush DeskLines => _deskLines ??= Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 1, 6),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 1, 6))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x09, 0xFF, 0xFF, 0xFF)), null, new RectangleGeometry(new Rect(0, 0, 1, 1))),
            },
        },
    });

    /// <summary>木板缝：rgba(0,0,0,.10) 2px / 96px 周期。</summary>
    public static Brush PlankSeams => _plankSeams ??= Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 96, 96),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.None,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 96, 96))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x1A, 0x00, 0x00, 0x00)), null, new RectangleGeometry(new Rect(0, 0, 2, 96))),
            },
        },
    });

    /// <summary>日历月首空位：45°、5px 交替 #f3edde / #ece4d2。</summary>
    public static Brush CalendarDim => _calendarDim ??= Freeze(new LinearGradientBrush
    {
        MappingMode = BrushMappingMode.Absolute,
        StartPoint = new Point(0, 0),
        EndPoint = new Point(10, 10),
        SpreadMethod = GradientSpreadMethod.Repeat,
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0xF3, 0xED, 0xDE), 0),
            new GradientStop(Color.FromRgb(0xF3, 0xED, 0xDE), 0.5),
            new GradientStop(Color.FromRgb(0xEC, 0xE4, 0xD2), 0.5),
            new GradientStop(Color.FromRgb(0xEC, 0xE4, 0xD2), 1),
        },
    });

    /// <summary>手裁纸轮廓：四边微波浪 + 微弓（确定性种子）；dogEar&gt;0 时右下角切出折角。</summary>
    public static Geometry PaperOutline(double w, double h, int seed, double dogEar)
    {
        var rnd = new Random(seed);
        double J(double a) => (rnd.NextDouble() * 2 - 1) * a;
        var cut = Math.Max(0, Math.Min(dogEar, Math.Min(w, h) / 4));
        var pts = new List<Point>();

        void Edge(Point a, Point b, bool jitterEnd)
        {
            var len = (b - a).Length;
            var n = Math.Max(2, (int)(len / 26));
            var bow = J(2.4);
            var nx = -(b.Y - a.Y) / len;
            var ny = (b.X - a.X) / len;
            for (var i = 1; i < n; i++)
            {
                var t = (double)i / n;
                var off = Math.Sin(Math.PI * t) * bow + J(2.0);
                pts.Add(new Point(a.X + (b.X - a.X) * t + nx * off, a.Y + (b.Y - a.Y) * t + ny * off));
            }
            pts.Add(jitterEnd ? new Point(b.X + J(1.4), b.Y + J(1.4)) : b);
        }

        pts.Add(new Point(J(1.4), J(1.4)));
        Edge(new Point(0, 0), new Point(w, 0), true);
        Edge(new Point(w, 0), new Point(w, cut > 0 ? h - cut : h), cut == 0);
        if (cut > 0) pts.Add(new Point(w - cut, h));
        Edge(new Point(cut > 0 ? w - cut : w, h), new Point(0, h), true);
        Edge(new Point(0, h), new Point(0, 0), false);

        var fig = new PathFigure { StartPoint = pts[0], IsClosed = true };
        fig.Segments.Add(new PolyLineSegment(pts.Skip(1), true));
        var geo = new PathGeometry([fig]);
        geo.Freeze();
        return geo;
    }

    /// <summary>折角 flap 三角（与 PaperOutline 的切口同坐标）。</summary>
    public static Geometry DogEarFold(double w, double h, double cut)
    {
        var geo = new PathGeometry(
        [
            new PathFigure
            {
                StartPoint = new Point(w - cut, h),
                IsClosed = true,
                Segments = { new PolyLineSegment([new Point(w, h - cut), new Point(w - cut, h - cut)], true) },
            },
        ]);
        geo.Freeze();
        return geo;
    }

    /// <summary>撕边胶带（96×24，左右锯齿 torn 边）。</summary>
    public static Geometry TornTape()
    {
        var geo = Geometry.Parse("M4,1 L92,0 L96,4 L92,8 L96,12 L92,16 L96,20 L93,24 L4,23 L0,19 L4,15 L0,11 L4,7 L0,3 Z");
        geo.Freeze();
        return geo;
    }

    /// <summary>纸缘老化暗角（中心透明 → 边缘暖褐）。</summary>
    public static Brush PaperVignette => _paperVignette ??= Freeze(new RadialGradientBrush
    {
        Center = new Point(0.5, 0.42),
        GradientOrigin = new Point(0.5, 0.42),
        RadiusX = 0.72,
        RadiusY = 0.72,
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0x00, 0x5E, 0x3A, 0x1A), 0),
            new GradientStop(Color.FromArgb(0x00, 0x5E, 0x3A, 0x1A), 0.62),
            new GradientStop(Color.FromArgb(0x12, 0x5E, 0x3A, 0x1A), 0.85),
            new GradientStop(Color.FromArgb(0x26, 0x5E, 0x3A, 0x1A), 1),
        },
    });

    /// <summary>台历双线圈：34×26 周期，金属双线 + 纸面打孔（孔落在红头带上）。</summary>
    public static Brush SpiralCoil => _spiralCoil ??= Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 34, 26),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.None,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 34, 26))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x99, 0x24, 0x14, 0x10)), null, new EllipseGeometry(new Point(11, 20.5), 3, 3)),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x99, 0x24, 0x14, 0x10)), null, new EllipseGeometry(new Point(21, 20.5), 3, 3)),
                new GeometryDrawing(WireBrush(8.2, 13.8), new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0x30, 0x34, 0x3A)), 0.8), new RectangleGeometry(new Rect(8.2, 1, 5.6, 20), 2.8, 2.8)),
                new GeometryDrawing(WireBrush(18.2, 23.8), new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0x30, 0x34, 0x3A)), 0.8), new RectangleGeometry(new Rect(18.2, 1, 5.6, 20), 2.8, 2.8)),
            },
        },
    });

    private static Brush WireBrush(double x1, double x2) => new LinearGradientBrush
    {
        MappingMode = BrushMappingMode.Absolute,
        StartPoint = new Point(x1, 0),
        EndPoint = new Point(x2, 0),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0xF2, 0xF3, 0xF4), 0),
            new GradientStop(Color.FromRgb(0xB9, 0xBF, 0xC6), 0.45),
            new GradientStop(Color.FromRgb(0x7E, 0x86, 0x8E), 0.8),
            new GradientStop(Color.FromRgb(0xD8, 0xDB, 0xDE), 1),
        },
    };

    /// <summary>白板点阵：22×22 周期，透明底 + 淡蓝灰点（板面渐变由外壳提供）。</summary>
    public static Brush WhiteboardDots => _whiteboardDots ??= Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 22, 22),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.None,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 22, 22))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x2E, 0x2F, 0x5D, 0x8A)), null, new EllipseGeometry(new Point(1.2, 1.2), 1.1, 1.1)),
            },
        },
    });

    /// <summary>白板磁贴便签：普通便签边框色。</summary>
    public static readonly Brush StickyBorder = Freeze(new SolidColorBrush(Color.FromRgb(0xC9, 0xB4, 0x58)));

    /// <summary>白板马克笔连线色（蓝，微透）。</summary>
    public static readonly Brush MarkerStroke = Freeze(new SolidColorBrush(Color.FromArgb(0xB3, 0x2F, 0x5D, 0x8A)));

    // ===== 画布 DAG 改版（2026-11-21 参考图：白底圆角卡片 + 浅灰前置连线）=====

    /// <summary>画布卡片（DAG 版式）：普通卡片描边浅灰。</summary>
    public static readonly Brush CanvasCardBorder = Freeze(new SolidColorBrush(Color.FromRgb(0xE1, 0xE6, 0xDF)));

    /// <summary>画布卡片（DAG 版式）：可执行卡片薄荷绿底（参考图绿色节点）。</summary>
    public static readonly Brush CanvasCardFreeFill = Freeze(new SolidColorBrush(Color.FromRgb(0xAC, 0xE8, 0xC4)));

    /// <summary>画布卡片（DAG 版式）：可执行卡片描边深一号的绿。</summary>
    public static readonly Brush CanvasCardFreeBorder = Freeze(new SolidColorBrush(Color.FromRgb(0x7F, 0xD1, 0xA2)));

    /// <summary>画布前置连线色（浅灰绿，参考图箭头；树边仍用 MarkerStroke 蓝）。</summary>
    public static readonly Brush CanvasPrereqStroke = Freeze(new SolidColorBrush(Color.FromRgb(0xC0, 0xCA, 0xC1)));

    /// <summary>便签微倾角（按任务 id 确定性，±1.65°）。</summary>
    public static double StickyTilt(Guid id) => (id.ToByteArray()[1] % 7 - 3) * 0.55;

    /// <summary>便签顶部磁扣（红/蓝/绿按 id 确定性）。</summary>
    public static Ellipse StickyMagnet(Guid id)
    {
        var tone = id.ToByteArray()[0] % 3;
        var color = tone switch
        {
            0 => Color.FromRgb(0xB0, 0x3A, 0x3A),
            1 => Color.FromRgb(0x2F, 0x5D, 0x8A),
            _ => Color.FromRgb(0x3E, 0x7A, 0x5E),
        };
        return new Ellipse
        {
            Width = 11,
            Height = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -14, 0, 0),
            Fill = new SolidColorBrush(color),
            Stroke = new SolidColorBrush(Color.FromArgb(0x59, 0x00, 0x00, 0x00)),
            StrokeThickness = 0.8,
            IsHitTestVisible = false,
        };
    }

    /// <summary>旧纸 scrap 横线纹（透明 0–16 / rgba(107,91,72,.18) 16–18 周期）。</summary>
    public static Brush ScrapLines => Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 1, 18),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 1, 18))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x2E, 0x6B, 0x5B, 0x48)), null, new RectangleGeometry(new Rect(0, 16, 1, 2))),
            },
        },
    });

    /// <summary>作文纸横格：每 30px 一条 1px 蓝线（rgba(47,93,138,.13)），线在格底。</summary>
    public static Brush ComposeRuling => Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 1, 30),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 1, 30))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x21, 0x2F, 0x5D, 0x8A)), null, new RectangleGeometry(new Rect(0, 29, 1, 1))),
            },
        },
    });

    /// <summary>字段值底部虚线：rgba(165,148,124,.75) 2px / 4px 周期。</summary>
    public static Brush DashUnderline => Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 4, 1),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 4, 1))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0xBF, 0xA5, 0x94, 0x7C)), null, new RectangleGeometry(new Rect(0, 0, 2, 1))),
            },
        },
    });

    /// <summary>撕纸孔线：11×12 周期圆点 r1.6 rgba(165,148,124,.55)。</summary>
    public static Brush Perforation => Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 11, 12),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
        Drawing = new GeometryDrawing(
            new SolidColorBrush(Color.FromArgb(0x8C, 0xA5, 0x94, 0x7C)), null,
            new EllipseGeometry(new Point(5.5, 6), 1.6, 1.6)),
    });

    public sealed record BakedShadow(ImageSource Source, double Pad, double ExtraBottom);

    private static readonly Dictionary<(double W, double H, string Variant), BakedShadow> _paperShadows = new();
    private static readonly Dictionary<(double W, double H, string Variant), long> _shadowBytes = new();
    private const long ShadowBudgetBytes = 64 * 1024 * 1024;

    /// <summary>纸张阴影一次性烘焙成冻结位图：实时 DropShadowEffect 会在纸张动画期间逐帧重算整面模糊。
    /// shape 传入纸面轮廓时阴影随轮廓起伏，否则用圆角矩形；白底必须与纸面同形，否则内凹波浪会被填平。
    /// shapeKey 由调用方提供（轮廓参数指纹，如种子/裁角/形态），**不能把 Geometry 实例当键**——
    /// 每次 SizeChanged 重建 Geometry 都是新实例，同尺寸也永远 miss，位图（数 MB/张）永不驱逐 → 内存泄漏（2026-11-19 修复）。
    /// 缓存上限按总字节数（64MB）而非张数：单张可达 ~12MB（画布展开态），按张数（40）最坏可堆 ~470MB。
    /// 超限从大到小逐出本次烘焙之外的旧条目（位图可随时重烘，宁可重算不可积压）。</summary>
    public static BakedShadow PaperShadow(double w, double h, string variant, Geometry? shape = null, string? shapeKey = null)
    {
        w = Math.Ceiling(w);
        h = Math.Ceiling(h);
        var key = (W: w, H: h, Variant: variant + (shapeKey ?? ""));
        if (_paperShadows.TryGetValue(key, out var cached)) return cached;

        var (blur, depth, opacity) = variant switch
        {
            "sheet" => (50.0, 24.0, 0.55),
            "stand" => (30.0, 18.0, 0.52), // 任务5：台历站姿下投影，比纸堆 pile 稍强更深
            "standHover" => (38.0, 24.0, 0.56),
            "pileHover" => (26.0, 14.0, 0.5),
            "detail" => (44.0, 22.0, 0.5),
            _ => (18.0, 8.0, 0.4),
        };
        var pad = blur + 2;
        var bw = (int)(w + pad * 2);
        var bh = (int)(h + pad * 2 + depth);
        var effect = new DropShadowEffect
        {
            BlurRadius = blur,
            ShadowDepth = depth,
            Direction = 270,
            Opacity = opacity,
            Color = Color.FromRgb(0x14, 0x0A, 0x04),
        };
        FrameworkElement border = shape == null
            ? new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(4),
                Background = Brushes.White,
                Effect = effect,
            }
            : new System.Windows.Shapes.Path { Data = shape, Fill = Brushes.White, Effect = effect };
        border.Measure(new Size(bw, bh));
        border.Arrange(new Rect(pad, pad, w, h));
        var bmp = new RenderTargetBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(border);
        bmp.Freeze();

        var result = new BakedShadow(bmp, pad, depth);
        var bytes = (long)bw * bh * 4; // Pbgra32 = 4 字节/像素
        // 驱逐同 variant（含 shapeKey）的其它尺寸条目：每张纸/每种形态只保留当前尺寸
        foreach (var old in _paperShadows.Keys.Where(k => k.Variant == key.Variant && (k.W != w || k.H != h)).ToList())
        {
            _paperShadows.Remove(old);
            _shadowBytes.Remove(old);
        }
        // 总字节预算：超限从大到小逐出其它条目，本次烘焙的结果永不自逐
        while (_shadowBytes.Values.Sum() + bytes > ShadowBudgetBytes)
        {
            var victim = _shadowBytes.OrderByDescending(kv => kv.Value).FirstOrDefault(kv => kv.Key != key);
            if (victim.Key == default((double, double, string))) break;
            _paperShadows.Remove(victim.Key);
            _shadowBytes.Remove(victim.Key);
        }
        _paperShadows[key] = result;
        _shadowBytes[key] = bytes;
        return result;
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
