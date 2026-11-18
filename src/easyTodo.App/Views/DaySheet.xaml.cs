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
        SizeChanged += (_, _) => UpdateShadow();
    }

    private void UpdateShadow()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var s = ArtBrushes.PaperShadow(ActualWidth, ActualHeight, "detail");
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