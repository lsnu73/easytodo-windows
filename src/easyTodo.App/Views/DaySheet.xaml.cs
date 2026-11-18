using System.Windows;
using System.Windows.Controls;
using easyTodo.App.Infrastructure;

namespace easyTodo.App.Views;

/// <summary>
/// 日历选中日的「当日纸」：任务行由主窗 BuildItemRow 注入（点击/勾选行为与列表纸一致）。
/// 控件只负责纸面外观与收回事件，不碰服务。
/// </summary>
public partial class DaySheet : UserControl
{
    public event Action? CloseRequested;

    public DaySheet()
    {
        InitializeComponent();
        NoiseLayer.Fill = ArtBrushes.Noise(0.09);
        Tape.Data = ArtBrushes.TornTape();
        PaperShade.Fill = ArtBrushes.PaperVignette;
        SizeChanged += (_, _) => RebuildPaperShape();
    }

    private void RebuildPaperShape()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 4 || h <= 4) return;
        const int index = 4; // 手裁参数沿用列表纸公式（seed/cut 由 ViewIndex 决定）
        var cut = 16 + index % 3 * 5;
        var geo = ArtBrushes.PaperOutline(w, h, index * 97 + 13, cut);
        geo.Freeze();
        PaperBorder.Data = geo;
        ContentPanel.Clip = geo;
        NoiseLayer.Clip = geo;
        PaperShade.Clip = geo;
        DogEar.Data = ArtBrushes.DogEarFold(w, h, cut);
        DogEarShadow.Data = DogEar.Data;
        var s = ArtBrushes.PaperShadow(w, h, "detail", geo, "#day-outline-4");
        ShadowImage.Source = s.Source;
        ShadowImage.Margin = new Thickness(-s.Pad, -s.Pad, -s.Pad, -(s.Pad + s.ExtraBottom));
    }

    public void SetHeader(string title, string sub)
    {
        DayTitle.Text = title;
        DaySub.Text = sub;
    }

    public StackPanel Body => BodyHost;

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke();
        e.Handled = true;
    }
}