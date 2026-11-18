using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace easyTodo.App.Infrastructure;

/// <summary>程序化纹理（设计文档 §2.3 / §3.1 / §5.4 / §6.2）：噪点、横线纸、木板缝、日历斜纹、装订环。</summary>
public static class ArtBrushes
{
    private static ImageSource? _noiseImage;
    private static Brush? _ruling;
    private static Brush? _deskLines;
    private static Brush? _plankSeams;
    private static Brush? _calendarDim;
    private static Brush? _bindingRings;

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

    /// <summary>台历装订环：transparent 0–30 / 深棕 30–36 / 高光 36–38 / transparent 38–68。</summary>
    public static Brush BindingRings => _bindingRings ??= Freeze(new DrawingBrush
    {
        TileMode = TileMode.Tile,
        Viewport = new Rect(0, 0, 68, 9),
        ViewportUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.None,
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 68, 9))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0xBF, 0x34, 0x24, 0x14)), null, new RectangleGeometry(new Rect(30, 0, 6, 9))),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), null, new RectangleGeometry(new Rect(36, 0, 2, 9))),
            },
        },
    });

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

    /// <summary>纸张阴影一次性烘焙成冻结位图：实时 DropShadowEffect 会在纸张动画期间逐帧重算整面模糊。</summary>
    public static BakedShadow PaperShadow(double w, double h, string variant)
    {
        w = Math.Ceiling(w);
        h = Math.Ceiling(h);
        var key = (w, h, variant);
        if (_paperShadows.TryGetValue(key, out var cached)) return cached;

        var (blur, depth, opacity) = variant switch
        {
            "sheet" => (50.0, 24.0, 0.55),
            "pileHover" => (26.0, 14.0, 0.5),
            "detail" => (44.0, 22.0, 0.5),
            _ => (18.0, 8.0, 0.4),
        };
        var pad = blur + 2;
        var bw = (int)(w + pad * 2);
        var bh = (int)(h + pad * 2 + depth);
        var border = new Border
        {
            Width = w,
            Height = h,
            CornerRadius = new CornerRadius(4),
            Background = Brushes.White,
            Effect = new DropShadowEffect
            {
                BlurRadius = blur,
                ShadowDepth = depth,
                Direction = 270,
                Opacity = opacity,
                Color = Color.FromRgb(0x14, 0x0A, 0x04),
            },
        };
        border.Measure(new Size(bw, bh));
        border.Arrange(new Rect(pad, pad, w, h));
        var bmp = new RenderTargetBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(border);
        bmp.Freeze();

        var result = new BakedShadow(bmp, pad, depth);
        foreach (var old in _paperShadows.Keys.Where(k => k.Variant == variant && k != key).ToList())
            _paperShadows.Remove(old);
        _paperShadows[key] = result;
        return result;
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
