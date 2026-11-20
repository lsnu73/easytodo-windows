using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using easyTodo.App.Infrastructure;
using Path = System.Windows.Shapes.Path;

namespace easyTodo.App.Views;

/// <summary>档案袋里的一袋资料 = 一个设置项（分类）。Entries 供搜索与卡片内预览。</summary>
public sealed record EnvelopeCategory(string Key, string Title, string[] Entries, string Hint);

/// <summary>
/// 绳扣式封口档案袋（easytodo.md 任务2，隐喻设置功能）：纯代码构建，常驻主窗顶层。
/// - 点击档案袋 → 绳扣解开 + 封口翻开，资料（设置项卡片）从袋口飞出散落桌面，其中一张自动移动到桌面中央；
///   台历/画布/今天等被暗化层盖住（颜色变暗且不可点击）。
/// - 再次点击档案袋 → 全部资料收回袋内，封口关闭（收绳 + 翻盖合拢）。
/// - 封口处暴露 SealHost 供主窗把标题栏搜索框移宿过来（任务1，同一实例搬移，INV-009 先断旧宿主）。
/// - 中央卡片「打开完整设置」→ FullSettingsRequested（主窗关档案袋后弹既有 SettingsWindow）。
/// 全部动画遵守 MainWindow.AnimationsEnabled：关闭时直接落位不播放。
/// </summary>
public sealed class EnvelopeOverlay : Grid
{
    private static readonly EnvelopeCategory[] Categories =
    [
        new("sync", "同步", ["角色（主机 / 客户端）", "主机地址", "配对令牌", "局域网增量同步"], "两台设备互为备份，改动互通"),
        new("ai", "AI 任务生成", ["厂商名称", "Base URL", "API Key（加密落盘）", "默认模型", "阶梯档位"], "把一句话拆成分步任务"),
        new("widget", "桌面组件", ["钉住（置顶常显）", "其他应用前台时隐藏", "胶囊最小化"], "桌面常显的迷你清单"),
        new("hotkey", "快捷键", ["Esc：逐张收纸 / 折叠画布", "← →：切换纸张", "Delete：画布批量移除卡片", "Enter：记下 / 确认", "空格：画布放置面板"], "键盘也能整理纸堆"),
        new("about", "关于", ["easyTodo · 纸堆原型", "数据目录 %APPDATA%\\easyTodo", "木纹桌面 + 七张纸 + 详情作文纸"], "一张木桌，一叠纸"),
    ];

    /// <summary>散落槽位（相对窗口中心的比例 + 倾角）；居中卡片固定走 CenterSlot。</summary>
    private static readonly (double Fx, double Fy, double Rot)[] ScatterSlots =
    [
        (-.27, -.10, -6),
        (-.07, -.24, 4),
        (.16, -.14, -3),
        (.28, .08, 6),
        (.09, .24, -5),
    ];
    private static readonly (double Fx, double Fy) CenterSlot = (0, -.04);
    private const double CardW = 176, CardH = 124, CenterCardW = 300, CenterCardH = 216;
    private const double TitleBarSafe = 38;

    private readonly Rectangle _dim;
    private readonly Canvas _cardsCanvas;
    private readonly Panel _envelopeRoot;
    private readonly Border _sealHost;
    private readonly Path _flap;
    private readonly Path _ropeA;
    private readonly Path _ropeB;
    private readonly List<EnvelopeCard> _cards = [];
    private EnvelopeCard? _centerCard;
    private string? _lastCenterKey;
    private bool _busy; // 开合动画进行中防重入
    private readonly RotateTransform _flapRot = new(0, 110, 4);
    private readonly RotateTransform _ropeARot = new(0, 110, 86);
    private readonly RotateTransform _ropeBRot = new(0, 110, 86);

    public bool IsOpen { get; private set; }

    /// <summary>封口处搜索框宿主（档案袋打开时主窗把 TitleSearchBox 挂到这里）。</summary>
    public Border SealHost => _sealHost;

    /// <summary>中央卡片「打开完整设置」：参数为分类 Key；主窗先 Close 档案袋再弹设置窗。</summary>
    public event Action<string>? FullSettingsRequested;

    /// <summary>档案袋打开（封口翻开动画启动后）；主窗把标题栏搜索框移宿到封口处。</summary>
    public event Action? Opened;

    /// <summary>档案袋关闭开始（资料收回中）；主窗把搜索框移回标题栏。</summary>
    public event Action? Closed;

    public EnvelopeOverlay()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;

        // 暗化层：盖住底下所有纸张（变暗 + 吞点击），档案袋与资料浮在其上
        _dim = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x9E, 0x14, 0x0A, 0x04)), Opacity = 0 };
        SetZIndex(_dim, 0);
        Children.Add(_dim);

        // 资料卡片层
        _cardsCanvas = new Canvas { ClipToBounds = false };
        SetZIndex(_cardsCanvas, 1);
        Children.Add(_cardsCanvas);

        // ===== 档案袋本体（左下角） =====
        var art = BuildEnvelopeArt(out _flap, out _ropeA, out _ropeB);
        _flap.RenderTransform = _flapRot;
        _ropeA.RenderTransform = _ropeARot;
        _ropeB.RenderTransform = _ropeBRot;

        var label = new TextBlock
        {
            Text = "档案袋 · 设置",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xE8, 0xC9, 0x5A)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };

        // 封口搜索框宿主：打开时可见（主窗搬搜索框进来），关闭时收回
        _sealHost = new Border
        {
            Width = 212,
            Height = 28,
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };

        _envelopeRoot = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(26, 0, 0, 30),
            Children = { _sealHost, art, label },
        };
        SetZIndex(_envelopeRoot, 2);
        Children.Add(_envelopeRoot);

        // 点击档案袋 = 开/合（资料卡片的点击各自路由）
        _envelopeRoot.Cursor = Cursors.Hand;
        _envelopeRoot.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!_busy) Toggle();
        };

        foreach (var cat in Categories)
        {
            var card = new EnvelopeCard(cat) { Host = this };
            card.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (IsOpen && !_busy) CenterCard(card, animate: MainWindow.AnimationsEnabled);
            };
            _cards.Add(card);
            _cardsCanvas.Children.Add(card);
        }

        SizeChanged += (_, _) => { if (IsOpen && !_busy) ApplyOpenLayout(animate: false); };
    }

    // ===== 视觉：档案袋绘制 =====

    private static FrameworkElement BuildEnvelopeArt(out Path flap, out Path ropeA, out Path ropeB)
    {
        var canvas = new Canvas { Width = 220, Height = 146, ClipToBounds = false };

        // 袋身
        var body = new Path
        {
            Data = RoundRect(0, 6, 220, 140, 8),
            Fill = KraftBrush(0xD8, 0xB9, 0x8C, 0xBC, 0x98, 0x68),
            Stroke = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x3F)),
            StrokeThickness = 1.2,
        };
        canvas.Children.Add(body);

        // 袋口内衬（开口处的暗缝）
        var mouth = new Path
        {
            Data = RoundRect(10, 58, 200, 10, 4),
            Fill = new SolidColorBrush(Color.FromRgb(0x4A, 0x36, 0x1E)),
        };
        SetZIndex(mouth, 1);
        canvas.Children.Add(mouth);

        // 袋前片（下半段，稍深）
        var pocket = new Path
        {
            Data = RoundRect(4, 66, 212, 78, 7),
            Fill = KraftBrush(0xC8, 0xA7, 0x76, 0xAC, 0x88, 0x58),
            Stroke = new SolidColorBrush(Color.FromArgb(0x99, 0x7A, 0x5C, 0x34)),
            StrokeThickness = 1,
        };
        SetZIndex(pocket, 2);
        canvas.Children.Add(pocket);

        // 封口盖（三角盖，铰链在袋顶边；闭合=盖住袋口，打开=向上翻起到袋身后侧）
        flap = new Path
        {
            Data = Geometry.Parse("M 2,2 L 218,2 L 110,84 Z"),
            Fill = KraftBrush(0xE0, 0xC2, 0x94, 0xC4, 0xA2, 0x70),
            Stroke = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x3F)),
            StrokeThickness = 1.2,
            StrokeLineJoin = PenLineJoin.Round,
        };
        SetZIndex(flap, 3);
        canvas.Children.Add(flap);

        // 绳扣：两根绳交叉绕在黄铜圆扣上（闭合）；打开时向两侧甩开
        ropeA = new Path
        {
            Data = Geometry.Parse("M 78,58 C 92,84 128,84 142,58"),
            Stroke = new SolidColorBrush(Color.FromRgb(0x8A, 0x5A, 0x33)),
            StrokeThickness = 3,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        ropeB = new Path
        {
            Data = Geometry.Parse("M 82,96 C 96,72 124,72 138,96"),
            Stroke = new SolidColorBrush(Color.FromRgb(0x9A, 0x66, 0x3C)),
            StrokeThickness = 3,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        SetZIndex(ropeA, 4);
        SetZIndex(ropeB, 4);
        canvas.Children.Add(ropeA);
        canvas.Children.Add(ropeB);

        // 黄铜圆扣
        var button = new Ellipse
        {
            Width = 17,
            Height = 17,
            Fill = new SolidColorBrush(Color.FromRgb(0xC9, 0xA2, 0x27)),
            Stroke = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x1F)),
            StrokeThickness = 1.4,
        };
        Canvas.SetLeft(button, 101.5);
        Canvas.SetTop(button, 64);
        SetZIndex(button, 5);
        canvas.Children.Add(button);

        return canvas;
    }

    private static Geometry RoundRect(double x, double y, double w, double h, double r)
        => Geometry.Parse(
            $"M {x + r},{y} H {x + w - r} A {r},{r} 0 0 1 {x + w},{y + r} V {y + h - r} A {r},{r} 0 0 1 {x + w - r},{y + h} H {x + r} A {r},{r} 0 0 1 {x},{y + h - r} V {y + r} A {r},{r} 0 0 1 {x + r},{y} Z");

    private static LinearGradientBrush KraftBrush(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
        => new()
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0.15, 1),
            GradientStops =
            {
                new GradientStop(Color.FromRgb(r1, g1, b1), 0),
                new GradientStop(Color.FromRgb(r2, g2, b2), 1),
            },
        };

    // ===== 开合 =====

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Open()
    {
        if (IsOpen || _busy) return;
        IsOpen = true;
        IsHitTestVisible = true;
        Visibility = Visibility.Visible;
        _sealHost.Visibility = Visibility.Visible;
        UpdateLayout();

        var animate = MainWindow.AnimationsEnabled;
        if (animate)
        {
            _busy = true;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(820) };
            t.Tick += (_, _) => { t.Stop(); _busy = false; };
            t.Start();
        }

        // 暗化层
        Choreograph(_dim, OpacityProperty, 0.62, animate, TimeSpan.FromMilliseconds(240), TimeSpan.Zero);

        // 封口翻开 + 绳扣解开（盖翻到袋身后侧：Z 降到内衬之下，翻起部分露出袋顶）
        SetZIndex(_flap, 1);
        Choreograph(_flapRot, RotateTransform.AngleProperty, -155, animate, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(60));
        Choreograph(_ropeARot, RotateTransform.AngleProperty, -38, animate, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(90));
        Choreograph(_ropeBRot, RotateTransform.AngleProperty, 38, animate, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(90));

        // 选中央设置项（上次浏览优先），其余散落；动画时卡片先隐到袋口再飞出
        var center = _cards.Find(c => c.Category.Key == _lastCenterKey) ?? _cards[0];
        if (animate)
        {
            var mouth = MouthPoint();
            foreach (var card in _cards)
                card.SnapTo(mouth.X, mouth.Y, 20, 0.12, 0);
        }
        ApplyOpenLayout(animate: animate, centerCard: center);
        Opened?.Invoke();
    }

    public void Close()
    {
        if (!IsOpen || _busy) return;
        IsOpen = false;
        _sealHost.Visibility = Visibility.Collapsed;
        Closed?.Invoke();
        var animate = MainWindow.AnimationsEnabled;
        var totalBack = animate ? 300 + Math.Max(0, _cards.Count - 1) * 40 : 0;
        if (animate)
        {
            _busy = true;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(totalBack + 430) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                _busy = false;
                Visibility = Visibility.Collapsed;
                IsHitTestVisible = false;
            };
            t.Start();
        }
        else
        {
            Visibility = Visibility.Collapsed;
            IsHitTestVisible = false;
        }

        // 资料按逆序收回袋口
        var mouth = MouthPoint();
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[_cards.Count - 1 - i];
            card.AnimateTo(mouth.X, mouth.Y, 18, 0.12, 0, animate, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(i * 40));
        }

        // 收绳 + 封盖合拢 + 暗化退去
        SetZIndex(_flap, 3);
        Choreograph(_flapRot, RotateTransform.AngleProperty, 0, animate, TimeSpan.FromMilliseconds(280), TimeSpan.FromMilliseconds(totalBack + 80));
        Choreograph(_ropeARot, RotateTransform.AngleProperty, 0, animate, TimeSpan.FromMilliseconds(280), TimeSpan.FromMilliseconds(totalBack + 80));
        Choreograph(_ropeBRot, RotateTransform.AngleProperty, 0, animate, TimeSpan.FromMilliseconds(280), TimeSpan.FromMilliseconds(totalBack + 80));
        Choreograph(_dim, OpacityProperty, 0, animate, TimeSpan.FromMilliseconds(260), TimeSpan.FromMilliseconds(totalBack));
    }

    /// <summary>打开态的卡片落位：中央卡走 CenterSlot，其余按散落槽位（比例坐标换算并 clamp 防出窗）。</summary>
    private void ApplyOpenLayout(bool animate, EnvelopeCard? centerCard = null)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 10 || h <= 10) return;
        centerCard ??= _centerCard ?? _cards[0];
        _centerCard = centerCard;
        _lastCenterKey = centerCard.Category.Key;

        var slot = 0;
        foreach (var card in _cards)
        {
            var centered = ReferenceEquals(card, centerCard);
            BuildCardContent(card, centered);
            if (centered)
            {
                var (cx, cy) = SlotPoint(CenterSlot.Fx, CenterSlot.Fy, CenterCardW, CenterCardH, w, h);
                card.AnimateTo(cx, cy, 0, 1, 1, animate, TimeSpan.FromMilliseconds(380), TimeSpan.FromMilliseconds(80));
            }
            else
            {
                var (fx, fy, rot) = ScatterSlots[Math.Min(slot, ScatterSlots.Length - 1)];
                var (x, y) = SlotPoint(fx, fy, CardW, CardH, w, h);
                card.AnimateTo(x, y, rot, 1, 1, animate, TimeSpan.FromMilliseconds(380), TimeSpan.FromMilliseconds(80 + (slot + 1) * 55));
                slot++;
            }
        }
    }

    private (double X, double Y) SlotPoint(double fx, double fy, double cardW, double cardH, double w, double h)
    {
        var x = w / 2 + fx * w - cardW / 2;
        var y = h / 2 + fy * h - cardH / 2 + 14; // +14 让出标题栏
        var maxX = Math.Max(14, w - cardW - 14);
        var maxY = Math.Max(TitleBarSafe + 8, h - cardH - 16);
        return (Math.Clamp(x, 14, maxX), Math.Clamp(y, TitleBarSafe + 8, maxY));
    }

    /// <summary>袋口坐标（资料飞出/收回的汇聚点）。</summary>
    private Point MouthPoint()
    {
        try
        {
            var origin = _envelopeRoot.TransformToVisual(this).Transform(new Point(0, 0));
            return new Point(origin.X + 110, origin.Y + 74);
        }
        catch
        {
            return new Point(136, Math.Max(120, ActualHeight - 168));
        }
    }

    // ===== 卡片内容与居中 =====

    public bool CenterCategory(string key)
    {
        var card = _cards.Find(c => c.Category.Key == key);
        if (card is null || !IsOpen) return false;
        CenterCard(card, animate: MainWindow.AnimationsEnabled);
        return true;
    }

    private void CenterCard(EnvelopeCard card, bool animate)
    {
        if (ReferenceEquals(card, _centerCard)) return;
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 10 || h <= 10) return;
        _centerCard = card;
        _lastCenterKey = card.Category.Key;

        var slot = 0;
        foreach (var c in _cards)
        {
            var centered = ReferenceEquals(c, card);
            BuildCardContent(c, centered);
            if (centered)
            {
                var (cx, cy) = SlotPoint(CenterSlot.Fx, CenterSlot.Fy, CenterCardW, CenterCardH, w, h);
                c.AnimateTo(cx, cy, 0, 1, 1, animate, TimeSpan.FromMilliseconds(360), TimeSpan.Zero);
            }
            else
            {
                var (fx, fy, rot) = ScatterSlots[Math.Min(slot, ScatterSlots.Length - 1)];
                var (x, y) = SlotPoint(fx, fy, CardW, CardH, w, h);
                c.AnimateTo(x, y, rot, 1, 1, animate, TimeSpan.FromMilliseconds(360), TimeSpan.FromMilliseconds(30));
                slot++;
            }
        }
    }

    private static void BuildCardContent(EnvelopeCard card, bool centered)
    {
        card.IsCentered = centered;
        card.Width = centered ? CenterCardW : CardW;
        card.Height = centered ? CenterCardH : CardH;

        var stack = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        stack.Children.Add(new TextBlock
        {
            Text = card.Category.Title,
            FontSize = centered ? 19 : 14,
            Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x29, 0x1F)),
            FontWeight = FontWeights.Bold,
        });

        var entries = centered ? card.Category.Entries : card.Category.Entries.Take(3);
        foreach (var entry in entries)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "· " + entry,
                FontSize = centered ? 12.5 : 10,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0x4F, 0x3C)),
                Margin = new Thickness(0, centered ? 7 : 4, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        if (centered)
        {
            stack.Children.Add(new TextBlock
            {
                Text = card.Category.Hint,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0x85, 0x60)),
                Margin = new Thickness(0, 10, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            });
            var btn = new Button
            {
                Content = "打开完整设置",
                FontSize = 12,
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0),
                Background = new SolidColorBrush(Color.FromRgb(0xC9, 0xA2, 0x27)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x1F)),
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFD, 0xF6)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 5, 12, 6),
            };
            btn.Click += (_, e) =>
            {
                e.Handled = true;
                card.Host?.FullSettingsRequested?.Invoke(card.Category.Key);
            };
            stack.Children.Add(btn);
        }
        else if (card.Category.Entries.Length > 3)
        {
            stack.Children.Add(new TextBlock
            {
                Text = $"… 共 {card.Category.Entries.Length} 条",
                FontSize = 9.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0x85, 0x60)),
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        card.Child = stack;
    }

    // ===== 搜索（档案袋态：设置条目检索，主窗把结果喂给搜索框） =====

    /// <summary>按关键字匹配设置条目（条目文本或分类名包含即命中，忽略大小写）。空查询返回空。
    /// 返回（分类 Key, 分类标题, 条目文本）：主窗按分类分组喂给搜索框，点击按 Key 居中该分类。</summary>
    public IReadOnlyList<(string Key, string Category, string Entry)> MatchEntries(string query)
    {
        var result = new List<(string, string, string)>();
        if (string.IsNullOrWhiteSpace(query)) return result;
        foreach (var cat in Categories)
        {
            var hitCat = cat.Title.Contains(query, StringComparison.OrdinalIgnoreCase);
            foreach (var entry in cat.Entries)
                if (hitCat || entry.Contains(query, StringComparison.OrdinalIgnoreCase))
                    result.Add((cat.Key, cat.Title, entry));
        }
        return result;
    }

    /// <summary>设置项分类清单（搜索结果分组/分类跳转用）。</summary>
    public IReadOnlyList<EnvelopeCategory> AllCategories => Categories;

    /// <summary>按分类 Key 查分类标题（搜索结果分组用）；未命中返回 null。</summary>
    public string? CategoryTitleOf(string key) =>
        Array.Find(Categories, c => c.Key == key) is { } cat ? cat.Title : null;

    // ===== 动画助手（与 MainWindow.Choreograph 同策略：目标未变不重启动画时钟；开关关闭直接落位） =====

    private static void Choreograph(DependencyObject target, DependencyProperty prop, double to, bool animate,
        TimeSpan dur, TimeSpan delay)
    {
        (target as IAnimatable)?.BeginAnimation(prop, null);
        if (!animate)
        {
            target.SetValue(prop, to);
            return;
        }
        var anim = new DoubleAnimation(to, dur) { EasingFunction = CubicBezierEase.Paper, BeginTime = delay };
        (target as IAnimatable)?.BeginAnimation(prop, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private sealed class EnvelopeCard : Border
    {
        public readonly EnvelopeCategory Category;
        public readonly TranslateTransform Trans = new();
        public readonly RotateTransform Rot = new();
        public readonly ScaleTransform Scale = new(1, 1);
        public bool IsCentered;
        public EnvelopeOverlay? Host;

        public EnvelopeCard(EnvelopeCategory category)
        {
            Category = category;
            Width = CardW;
            Height = CardH;
            CornerRadius = new CornerRadius(7);
            Background = KraftBrush(0xEA, 0xDB, 0xBA, 0xDA, 0xC5, 0x9C);
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x3F));
            BorderThickness = new Thickness(1);
            Opacity = 0;
            RenderTransform = new TransformGroup { Children = { Trans, Rot, Scale } };
            RenderTransformOrigin = new Point(.5, .5);
            Cursor = Cursors.Hand;
            BuildCardContent(this, false);
        }

        /// <summary>不做动画，直接把卡片钉到指定位姿（袋口隐藏态 / 窗口 resize 落位用）。</summary>
        public void SnapTo(double x, double y, double rot, double scale, double opacity)
        {
            BeginAnimation(Canvas.LeftProperty, null);
            BeginAnimation(Canvas.TopProperty, null);
            BeginAnimation(OpacityProperty, null);
            Rot.BeginAnimation(RotateTransform.AngleProperty, null);
            Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Canvas.SetLeft(this, x);
            Canvas.SetTop(this, y);
            Rot.Angle = rot;
            Scale.ScaleX = scale;
            Scale.ScaleY = scale;
            Opacity = opacity;
        }

        public void AnimateTo(double x, double y, double rot, double scale, double opacity,
            bool animate, TimeSpan dur, TimeSpan delay)
        {
            Host?.FlyCard(this, x, y, rot, scale, opacity, animate, dur, delay);
        }
    }

    /// <summary>卡片飞行动画：位置（Canvas.Left/Top）+ 倾角 + 缩放 + 透明度一并缓动。</summary>
    private void FlyCard(EnvelopeCard card, double x, double y, double rot, double scale, double opacity,
        bool animate, TimeSpan dur, TimeSpan delay)
    {
        Choreograph(card, Canvas.LeftProperty, x, animate, dur, delay);
        Choreograph(card, Canvas.TopProperty, y, animate, dur, delay);
        Choreograph(card.Rot, RotateTransform.AngleProperty, rot, animate, dur, delay);
        Choreograph(card.Scale, ScaleTransform.ScaleXProperty, scale, animate, dur, delay);
        Choreograph(card.Scale, ScaleTransform.ScaleYProperty, scale, animate, dur, delay);
        Choreograph(card, UIElement.OpacityProperty, opacity, animate, dur, delay);
    }
}
