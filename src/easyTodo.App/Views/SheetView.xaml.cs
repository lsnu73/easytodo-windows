using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using easyTodo.App.Infrastructure;
using easyTodo.App.ViewModels;

namespace easyTodo.App.Views;

/// <summary>
/// 一张纸（交互模型 .sheet）：纸堆态露预览，中央态展示完整视图。
/// 头部/预览文案由 MainWindow 按视图注入；页身/页脚由外部注入 ContentControl。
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

    private bool _calendar;
    private bool _whiteboard;
    private bool _trashTone;
    private bool _mob;
    private bool _mobSet;
    private string _shadowVariant = "pile";
    private Geometry? _paperGeo;
    private string _shadowShapeKey = ""; // 轮廓身份指纹（形态/种子/裁角，不含尺寸）——缓存键不能用 Geometry 实例（泄漏）

    public SheetView()
    {
        InitializeComponent();
        DataContext = this;
        NoiseLayer.Fill = ArtBrushes.Noise(0.10);
        CalendarRings.Background = ArtBrushes.SpiralCoil;
        BodyHost.Background = ArtBrushes.Ruling;
        Tape.Data = ArtBrushes.TornTape();
        PaperShade.Fill = ArtBrushes.PaperVignette;
        SizeChanged += (_, _) => { UpdatePreviewLines(); RebuildPaperShape(); };
        MouseEnter += OnHoverEnter;
        MouseLeave += OnHoverLeave;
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
        Tape.Visibility = center && !_calendar && !_whiteboard ? Visibility.Visible : Visibility.Collapsed;
        _shadowVariant = center ? "sheet" : "pile";
        UpdateShadow();
        if (center) HoverRing.Visibility = Visibility.Collapsed;
        Cursor = center ? null : System.Windows.Input.Cursors.Hand;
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
        BodyHost.Background = on ? null : ArtBrushes.Ruling;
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
        Tape.Visibility = IsCenter && !on && !_whiteboard ? Visibility.Visible : Visibility.Collapsed;
        ApplySurface();
        RebuildPaperShape();
    }

    /// <summary>白板形态：铝框白面、无胶带无横线，页头马克笔蓝字。</summary>
    public void SetWhiteboardMode(bool on)
    {
        if (_whiteboard == on) return;
        _whiteboard = on;
        NoiseLayer.Fill = on ? null : ArtBrushes.Noise(0.10);
        BodyHost.Background = on ? null : ArtBrushes.Ruling;
        HeadTitle.FontFamily = (FontFamily)Application.Current.Resources[on ? "HandFont" : "SerifFont"];
        HeadTitle.Foreground = on
            ? (Brush)Application.Current.Resources["BlueBrush"]
            : (Brush)Application.Current.Resources["InkBrush"];
        if (on) HeadNum.Foreground = (Brush)Application.Current.Resources["BlueBrush"];
        BoardFrame.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        HeaderBand.BorderBrush = new SolidColorBrush(on ? Color.FromArgb(0x66, 0x2F, 0x5D, 0x8A) : Color.FromArgb(0x73, 0xB0, 0x3A, 0x3A));
        HeaderRule.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Tape.Visibility = IsCenter && !on && !_calendar ? Visibility.Visible : Visibility.Collapsed;
        ApplySurface();
        RebuildPaperShape();
    }

    /// <summary>纸面气质：默认 / 已删除（灰纸）。</summary>
    public void ApplyTone(string viewKey)
    {
        _trashTone = viewKey == "trash";
        ApplySurface();
        RebuildPaperShape();
    }

    private void ApplySurface()
    {
        if (_whiteboard)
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

    /// <summary>按当前尺寸重建纸轮廓：纸态手裁波浪 + 折角；日历/白板态圆角矩形。内容/噪点同形裁剪。</summary>
    private void RebuildPaperShape()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        Geometry geo;
        if (_calendar || _whiteboard)
        {
            geo = new RectangleGeometry(new Rect(0, 0, w, h), 4, 4);
            DogEar.Visibility = Visibility.Collapsed;
            DogEarShadow.Visibility = Visibility.Collapsed;
            PaperShade.Visibility = Visibility.Collapsed;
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
        }
        geo.Freeze();
        PaperBorder.Data = geo;
        FullPanel.Clip = geo;
        PreviewPanel.Clip = geo;
        NoiseLayer.Clip = geo;
        PaperShade.Clip = geo;
        _paperGeo = geo;
        _shadowShapeKey = _calendar || _whiteboard ? "#rect" : $"#out-{ViewIndex * 97 + 13}-{_trashTone}";
        UpdateShadow();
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
        _shadowVariant = "pileHover";
        UpdateShadow();
    }

    private void OnHoverLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HoverRing.Visibility = Visibility.Collapsed;
        if (!IsCenter)
        {
            _shadowVariant = "pile";
            UpdateShadow();
        }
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
