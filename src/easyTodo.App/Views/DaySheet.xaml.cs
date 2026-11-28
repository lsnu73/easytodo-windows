using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using easyTodo.App.Infrastructure;

namespace easyTodo.App.Views;

/// <summary>
/// 日历选中日的「当日纸」：任务行由主窗 BuildItemRow 注入（点击/勾选行为与列表纸一致）。
/// 控件只负责纸面外观与收回事件，不碰服务。
/// 任务6：当日纸与四张列表纸同壳——横线活页纸（方正轮廓 + 42px 横格 + 朱红装订线 + 三枚打孔）。
/// </summary>
public partial class DaySheet : UserControl
{
    public event Action? CloseRequested;
    public event Action? LeftRequested;
    private string? _leftTarget;
    private bool _compact;
    private readonly PaperShadowUpdater _shadowUpdater = new();
    private Geometry? _paperGeo;

    public DaySheet()
    {
        InitializeComponent();
        NoiseLayer.Fill = ArtBrushes.Noise(0.09);
        // 任务6：活页纸面层画刷与三枚打孔（纵位在 RebuildPaperShape 随尺寸摆放）
        PaperBorder.Fill = ArtBrushes.LooseLeafSurface;
        LooseLeafSheen.Fill = ArtBrushes.LooseLeafSheen;
        LooseLeafMarginLine.Fill = ArtBrushes.LooseLeafMargin;
        // 静态横格层退场：横格挂注入的行容器背景上随滚动走（与四张列表纸同策略，行恒坐线）
        LooseLeafRules.Visibility = Visibility.Collapsed;
        BodyHost.Background = ArtBrushes.LooseLeafRuling;
        for (var i = 0; i < 3; i++)
        {
            var hole = ArtBrushes.LooseLeafHole();
            Canvas.SetLeft(hole, 16);
            LooseLeafHoles.Children.Add(hole);
        }
        // 横格相位锚定页身顶：红头日期栏高度动态（文案变化），挂 SizeChanged 跟随
        DayHeader.SizeChanged += (_, _) => UpdateLooseLeafPhase();
        SizeChanged += (_, _) => RebuildPaperShape();
    }

    private void RebuildPaperShape()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 4 || h <= 4) return;
        // 任务6：四边方正、无圆角无波浪、无折角/胶带/暗角，噪点保留；
        // INV-008：纸影 PaperShadow 的 shape 必须与投影同形——这里传同一方正轮廓
        var geo = new RectangleGeometry(new Rect(0, 0, w, h));
        geo.Freeze();
        PaperBorder.Data = geo;
        ContentPanel.Clip = geo;
        NoiseLayer.Clip = geo;
        LooseLeafOverlay.Clip = geo;
        _paperGeo = geo;
        ArtBrushes.PositionLooseLeafHoles(LooseLeafHoles, h);
        UpdateLooseLeafPhase();
        _shadowUpdater.Update(UpdateShadow, defer: true);
    }

    private void UpdateShadow()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var s = ArtBrushes.PaperShadow(ActualWidth, ActualHeight, "detail", _paperGeo, "#day-loose");
        ShadowImage.Source = s.Source;
        ShadowImage.Margin = new Thickness(-s.Pad, -s.Pad, -s.Pad, -(s.Pad + s.ExtraBottom));
    }

    /// <summary>活页纸横格相位：锚定页身顶（红头日期栏之下），行高对齐只需 LooseLeafPitch 的倍数偏移。</summary>
    private void UpdateLooseLeafPhase()
    {
        LooseLeafRules.Margin = new Thickness(0, ContentPanel.Margin.Top + DayHeader.ActualHeight, 0, 0);
    }

    public void SetHeader(string title, string sub)
    {
        DayTitle.Text = title;
        DaySub.Text = sub;
    }

    public StackPanel Body => BodyHost;

    public void SetLeftTarget(string? target)
    {
        _leftTarget = target;
        LeftBtn.Visibility = string.IsNullOrEmpty(target) ? Visibility.Collapsed : Visibility.Visible;
        LeftText.Text = target is null ? "" : _compact ? "←" : $"← {target}";
        LeftBtn.ToolTip = target is null ? null : $"跳转到{target}";
    }

    public void ApplyMob(bool mob)
    {
        _compact = mob;
        SetLeftTarget(_leftTarget);
    }

    private void OnLeftClick(object sender, RoutedEventArgs e)
    {
        LeftRequested?.Invoke();
        e.Handled = true;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke();
        e.Handled = true;
    }
}
