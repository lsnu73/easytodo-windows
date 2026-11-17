using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using easyTodo.App.ViewModels;

namespace easyTodo.App.Views;

/// <summary>
/// 一张纸（交互模型 .sheet）：纸堆态露预览，中央态展示完整视图。
/// 头部/预览文案由 MainWindow 按视图注入；页身/页脚由外部注入 ContentControl。
/// </summary>
public partial class SheetView : UserControl, INotifyPropertyChanged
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
        ["done"] = "走过的路都算数。",
        ["trash"] = "揉掉的纸，也留三十天。",
    };

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["today"] = "今天", ["tomorrow"] = "明天", ["week"] = "近7天", ["calendar"] = "日历",
        ["canvas"] = "画布", ["done"] = "已完成", ["trash"] = "已删除",
    };

    public SheetView()
    {
        InitializeComponent();
        DataContext = this;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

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
        var center = (bool)e.NewValue;
        s.FullPanel.Visibility = center ? Visibility.Visible : Visibility.Collapsed;
        s.PreviewPanel.Visibility = center ? Visibility.Collapsed : Visibility.Visible;
        s.Tape.Visibility = center ? Visibility.Visible : Visibility.Collapsed;
        s.PaperBorder.Effect = center
            ? Application.Current.Resources["SheetShadow"] as System.Windows.Media.Effects.Effect
            : Application.Current.Resources["PileShadow"] as System.Windows.Media.Effects.Effect;
    }

    /// <summary>设置预览与头部文案（MainWindow 调用）。</summary>
    public void ApplyTexts(int count, string countSuffix, (string Num, string Title, string Sub, string Count)? head, bool greenNum)
    {
        PreviewIndex.Text = $" {ViewIndex:00}";
        PreviewTitle.Text = Labels.GetValueOrDefault(ViewKey, ViewKey);
        PreviewCount.Text = $"{count} {countSuffix}";
        PreviewScribble.Text = Scribbles.GetValueOrDefault(ViewKey, "");

        if (head is { } h)
        {
            HeadNum.Text = h.Num;
            HeadTitle.Text = h.Title;
            HeadSub.Text = h.Sub;
            HeadCount.Text = h.Count;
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

    /// <summary>台历形态（.sheet[data-view=calendar]）：红头白字；非日历视图恢复默认。</summary>
    public void ApplyCalendarHead(bool on)
    {
        if (on)
        {
            HeaderBand.Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops = { new GradientStop(Color.FromRgb(0xb0, 0x3a, 0x3a), 0), new GradientStop(Color.FromRgb(0x8f, 0x27, 0x29), 1) },
            };
            HeadNum.Foreground = Brushes.White;
            HeadTitle.Foreground = Brushes.White;
            HeadSub.Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
            HeadCount.Foreground = Brushes.White;
            HeadNum.Margin = new Thickness(0, 0, 0, 0);
        }
        else
        {
            HeaderBand.Background = null;
            HeadNum.Foreground = (Brush)Application.Current.Resources["RedBrush"];
            HeadTitle.Foreground = (Brush)Application.Current.Resources["InkBrush"];
            HeadSub.Foreground = (Brush)Application.Current.Resources["Ink2Brush"];
            HeadCount.Foreground = (Brush)Application.Current.Resources["Ink3Brush"];
        }
    }
}
