using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using easyTodo.App.Services;
using Path = System.Windows.Shapes.Path;

namespace easyTodo.App.Views;

public sealed class NotificationEnvelope : UserControl
{
    private const double CollapsedHeight = 196;
    private const double ExpandedHeight = 212;
    internal const double StackOverlap = 108;

    private readonly Border _shadow;
    private readonly Border _depth;
    private readonly Border _paper;
    private readonly Border _edge;
    private readonly Border _headerDepth;
    private readonly Border _headerPanel;
    private readonly Border _typeStrip;
    private readonly TextBlock _typeText;
    private readonly TextBlock _tag;
    private readonly TextBlock _title;
    private readonly TextBlock _message;
    private readonly TextBlock _time;
    private readonly Border _stamp;
    private readonly Canvas _stampArt;
    private readonly Border _unreadDot;
    private readonly Button _actionButton;
    private readonly Button _closeButton;
    private readonly Line _actionRule;
    private readonly Line _bottomShade;
    private readonly Path _flap;

    public event Action<AppNotification>? Activated;
    public event Action<AppNotification>? ActionRequested;
    public event Action<AppNotification>? CloseRequested;

    public AppNotification Notification { get; private set; } = null!;
    public bool ShowCloseButton { get; private set; }
    public bool IsExpanded { get; private set; } = true;
    public bool IsLastInStack { get; set; }

    public NotificationEnvelope()
    {
        Width = 386;
        Height = ExpandedHeight;
        Focusable = false;
        ClipToBounds = false;

        var root = new Grid();
        Content = root;

        _shadow = new Border
        {
            Margin = new Thickness(8, 10, 0, 0),
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromArgb(0x46, 0x2E, 0x1D, 0x12)),
            Tag = "notification-shadow",
        };
        root.Children.Add(_shadow);

        _depth = new Border
        {
            Margin = new Thickness(4, 5, 0, 0),
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            Tag = "notification-depth",
        };
        root.Children.Add(_depth);

        _paper = new Border
        {
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1, 1, 2, 3),
            Tag = "notification-paper",
        };
        root.Children.Add(_paper);
        _edge = new Border { Margin = new Thickness(5), CornerRadius = new CornerRadius(1.5), Tag = "notification-edge" };
        _paper.Child = _edge;
        var canvas = new Canvas();
        _edge.Child = canvas;

        _flap = new Path
        {
            Data = Geometry.Parse("M5,5 L369,5 L187,62 Z"),
            StrokeThickness = 0,
        };
        canvas.Children.Add(_flap);

        _headerDepth = new Border
        {
            Width = 342,
            Height = 78,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0x35, 0x28, 0x1C)),
            Tag = "notification-header-depth",
        };
        Canvas.SetLeft(_headerDepth, 33);
        Canvas.SetTop(_headerDepth, 11);
        canvas.Children.Add(_headerDepth);

        _headerPanel = new Border
        {
            Width = 342,
            Height = 78,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Tag = "notification-header",
        };
        Canvas.SetLeft(_headerPanel, 30);
        Canvas.SetTop(_headerPanel, 8);
        canvas.Children.Add(_headerPanel);

        _typeStrip = new Border { Width = 22, HorizontalAlignment = HorizontalAlignment.Left, Tag = "notification-type-strip" };
        canvas.Children.Add(_typeStrip);
        _typeText = new TextBlock
        {
            Width = 96,
            Height = 16,
            FontSize = 9,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new RotateTransform(-90),
        };
        Canvas.SetLeft(_typeText, -36);
        Canvas.SetTop(_typeText, 36);
        canvas.Children.Add(_typeText);

        _tag = new TextBlock
        {
            FontFamily = new FontFamily("Consolas, Courier New"),
            FontSize = 8.5,
            FontWeight = FontWeights.SemiBold,
        };
        Canvas.SetLeft(_tag, 41);
        Canvas.SetTop(_tag, 15);
        canvas.Children.Add(_tag);

        _unreadDot = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Canvas.SetLeft(_unreadDot, 157);
        Canvas.SetTop(_unreadDot, 17);
        canvas.Children.Add(_unreadDot);

        _stamp = new Border
        {
            Width = 50,
            Height = 58,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
        };
        Canvas.SetLeft(_stamp, 314);
        Canvas.SetTop(_stamp, 10);
        canvas.Children.Add(_stamp);
        _stampArt = new Canvas { Width = 50, Height = 58 };
        _stamp.Child = _stampArt;

        _title = new TextBlock
        {
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, SimSun"),
            FontSize = 16.5,
            FontWeight = FontWeights.Bold,
            Width = 258,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 36,
            LineHeight = 18,
        };
        Canvas.SetLeft(_title, 41);
        Canvas.SetTop(_title, 35);
        canvas.Children.Add(_title);

        _time = new TextBlock
        {
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, SimSun"),
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Canvas.SetLeft(_time, 41);
        Canvas.SetTop(_time, 75);
        canvas.Children.Add(_time);

        _message = new TextBlock
        {
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, SimSun"),
            FontSize = 12.5,
            Width = 286,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 40,
            LineHeight = 18,
        };
        Canvas.SetLeft(_message, 41);
        Canvas.SetTop(_message, 99);
        canvas.Children.Add(_message);

        _actionRule = new Line { X1 = 0, Y1 = 0, X2 = 326, Y2 = 0, StrokeThickness = 1 };
        Canvas.SetLeft(_actionRule, 41);
        Canvas.SetTop(_actionRule, 148);
        canvas.Children.Add(_actionRule);

        _bottomShade = new Line { X1 = 0, Y1 = 0, X2 = 366, Y2 = 0, StrokeThickness = 2, Opacity = .18 };
        Canvas.SetLeft(_bottomShade, 5);
        Canvas.SetTop(_bottomShade, 184);
        canvas.Children.Add(_bottomShade);

        _actionButton = new Button
        {
            Height = 28,
            Padding = new Thickness(12, 0, 12, 0),
            Cursor = Cursors.Hand,
            Focusable = false,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Tag = "notification-action",
            VerticalAlignment = VerticalAlignment.Center,
        };
        _actionButton.SetResourceReference(Button.ForegroundProperty, "WhiteBrush");
        Canvas.SetTop(_actionButton, 156);
        canvas.Children.Add(_actionButton);

        _closeButton = new Button
        {
            Content = "关闭",
            Height = 28,
            Padding = new Thickness(7, 0, 7, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Focusable = false,
            FontSize = 12.5,
            Tag = "notification-close",
        };
        Canvas.SetTop(_closeButton, 156);
        canvas.Children.Add(_closeButton);

        _paper.MouseLeftButtonDown += OnCardClick;
        _actionButton.Click += (_, e) =>
        {
            e.Handled = true;
            ActionRequested?.Invoke(Notification);
        };
        _closeButton.Click += (_, e) =>
        {
            e.Handled = true;
            CloseRequested?.Invoke(Notification);
        };
        SetExpanded(true);
    }

    public void SetNotification(AppNotification notification, bool showCloseButton)
    {
        Notification = notification;
        ShowCloseButton = showCloseButton;
        var theme = NotificationTheme.For(notification.Kind);

        _shadow.Background = new SolidColorBrush(Color.FromArgb(0x46, 0x2E, 0x1D, 0x12));
        _depth.Background = theme.DepthBrush;
        _depth.BorderBrush = theme.LineBrush;
        _paper.Background = theme.PaperBrush;
        _paper.BorderBrush = theme.LineBrush;
        _edge.Background = theme.EdgeBrush;
        _headerPanel.Background = theme.HeaderBrush;
        _headerPanel.BorderBrush = theme.LineBrush;
        _typeStrip.Background = theme.AccentBrush;
        _typeText.Text = notification.TypeLabel;
        _typeText.Foreground = theme.OnAccentBrush;
        _tag.Text = $"{theme.Code} / {notification.OccurredAt:MMdd}";
        _tag.Foreground = theme.AccentBrush;
        _title.Text = notification.Title;
        _title.Foreground = theme.InkBrush;
        _message.Text = notification.Message;
        _message.Foreground = theme.MutedBrush;
        _time.Text = notification.OccurredAt.ToString("yyyy-MM-dd HH:mm");
        _time.Foreground = theme.MutedBrush;
        _stamp.Background = theme.StampBrush;
        _stamp.BorderBrush = theme.AccentBrush;
        _stamp.Tag = $"notification-stamp:{theme.Kind}";
        DrawStamp(theme);
        _flap.Fill = theme.FlapBrush;
        _unreadDot.Background = theme.AccentBrush;
        _unreadDot.Visibility = notification.IsRead ? Visibility.Collapsed : Visibility.Visible;
        _actionRule.Stroke = theme.LineBrush;
        _bottomShade.Stroke = theme.DepthBrush;
        _actionButton.Background = theme.AccentBrush;
        _actionButton.BorderThickness = new Thickness(0);
        _actionButton.Visibility = notification.Action is null ? Visibility.Collapsed : Visibility.Visible;
        _actionButton.Content = notification.Action?.Label ?? "";
        Canvas.SetRight(_actionButton, showCloseButton ? 52 : 9);
        _closeButton.Visibility = showCloseButton ? Visibility.Visible : Visibility.Collapsed;
        _closeButton.Foreground = theme.MutedBrush;
        Canvas.SetRight(_closeButton, 5);
        AutomationProperties.SetName(this, $"{notification.TypeLabel}：{notification.Title}");
    }

    public void SetExpanded(bool expanded)
    {
        IsExpanded = expanded;
        Height = expanded ? ExpandedHeight : CollapsedHeight;
        Margin = new Thickness(Margin.Left, Margin.Top, Margin.Right, expanded || IsLastInStack ? 0 : -StackOverlap);
        _message.MaxHeight = expanded ? 52 : 40;
        Canvas.SetTop(_actionRule, expanded ? 162 : 148);
        Canvas.SetTop(_actionButton, expanded ? 170 : 156);
        Canvas.SetTop(_closeButton, expanded ? 170 : 156);
    }

    private void DrawStamp(NotificationTheme theme)
    {
        _stampArt.Children.Clear();
        var ink = theme.AccentBrush;
        var postmark = new Ellipse
        {
            Width = 40,
            Height = 40,
            Stroke = ink,
            StrokeThickness = 1,
            Opacity = .28,
        };
        Canvas.SetLeft(postmark, 5);
        Canvas.SetTop(postmark, 3);
        _stampArt.Children.Add(postmark);
        var innerPostmark = new Ellipse
        {
            Width = 32,
            Height = 32,
            Stroke = ink,
            StrokeThickness = .8,
            StrokeDashArray = new DoubleCollection([2, 3]),
            Opacity = .22,
        };
        Canvas.SetLeft(innerPostmark, 9);
        Canvas.SetTop(innerPostmark, 7);
        _stampArt.Children.Add(innerPostmark);

        switch (theme.Kind)
        {
            case NotificationKind.TodoDue:
                AddStampShape(new Ellipse { Width = 20, Height = 20, Stroke = ink, StrokeThickness = 1.6 }, 15, 11);
                AddStampShape(new Path { Data = Geometry.Parse("M25,17 V25 H31"), Stroke = ink, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }, 0, 0);
                break;
            case NotificationKind.Overdue:
                AddStampShape(new Path { Data = Geometry.Parse("M17,12 H33 L28,24 L33,36 H17 L22,24 Z"), Stroke = ink, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round }, 0, 0);
                AddStampShape(new Path { Data = MGeometryHourglassSand(), Stroke = ink, StrokeThickness = 1, Fill = ink, Opacity = .55 }, 0, 0);
                break;
            case NotificationKind.SoftwareError:
                AddStampShape(new Path { Data = Geometry.Parse("M25,11 L39,37 H11 Z"), Stroke = ink, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round }, 0, 0);
                AddStampShape(new Path { Data = Geometry.Parse("M25,19 V27"), Stroke = ink, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round }, 0, 0);
                AddStampShape(new Ellipse { Width = 3, Height = 3, Fill = ink }, 23.5, 31);
                break;
            case NotificationKind.AiConfiguration:
                AddStampShape(new Border { Width = 20, Height = 20, BorderBrush = ink, BorderThickness = new Thickness(1.4), CornerRadius = new CornerRadius(3) }, 15, 13);
                AddStampShape(new Path { Data = Geometry.Parse("M19,9 V13 M25,9 V13 M31,9 V13 M19,33 V37 M25,33 V37 M31,33 V37 M11,19 H15 M11,25 H15 M35,19 H39 M35,25 H39"), Stroke = ink, StrokeThickness = 1.2, StrokeStartLineCap = PenLineCap.Round }, 0, 0);
                AddStampShape(new Ellipse { Width = 6, Height = 6, Stroke = ink, StrokeThickness = 1.2 }, 22, 20);
                break;
            case NotificationKind.ReminderScan:
                AddStampShape(new Path { Data = Geometry.Parse("M18,31 C19.5,29.5 20,28 20,26 C20,22.5 21.5,20.5 23,19.5 C23.2,17.5 24,16.5 25,16.5 C26,16.5 26.8,17.5 27,19.5 C28.5,20.5 30,22.5 30,26 C30,28 30.5,29.5 32,31 Z M22,34 C23.2,35.2 26.8,35.2 28,34"), Stroke = ink, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round }, 0, 0);
                AddStampShape(new Path { Data = Geometry.Parse("M14,21 C15,14 19,10 25,10"), Stroke = ink, StrokeThickness = 1, StrokeStartLineCap = PenLineCap.Round }, 0, 0);
                break;
        }

        _stampArt.Children.Add(new TextBlock
        {
            Text = theme.Code,
            FontFamily = new FontFamily("Consolas, Courier New"),
            FontSize = 6.5,
            FontWeight = FontWeights.Bold,
            Foreground = ink,
            Opacity = .8,
            TextAlignment = TextAlignment.Center,
            Width = 50,
        });
        Canvas.SetTop(_stampArt.Children[^1], 48);
    }

    private void AddStampShape(FrameworkElement shape, double left, double top)
    {
        Canvas.SetLeft(shape, left);
        Canvas.SetTop(shape, top);
        _stampArt.Children.Add(shape);
    }

    private static Geometry MGeometryHourglassSand() => Geometry.Parse("M20,16 H30 L25,24 Z");

    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        if (FindButton(e.OriginalSource as DependencyObject) is not null) return;
        e.Handled = true;
        Activated?.Invoke(Notification);
    }

    private static Button? FindButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button button) return button;
            source = VisualTreeHelper.GetParent(source);
        }
        return null;
    }
}

internal sealed record NotificationTheme(
    NotificationKind Kind,
    string Code,
    Brush PaperBrush,
    Brush EdgeBrush,
    Brush HeaderBrush,
    Brush FlapBrush,
    Brush AccentBrush,
    Brush InkBrush,
    Brush MutedBrush,
    Brush LineBrush,
    Brush DepthBrush,
    Brush StampBrush,
    Brush OnPaperBrush,
    Brush OnAccentBrush)
{
    public static NotificationTheme For(NotificationKind kind) => kind switch
    {
        NotificationKind.Overdue => Palette(kind, "#B77932", "#FFF9EE", "#F2E2C2", "#9A5F22"),
        NotificationKind.SoftwareError => Palette(kind, "#B35B55", "#FFF6F4", "#F1D5D1", "#963F3A"),
        NotificationKind.AiConfiguration => Palette(kind, "#5F7FA3", "#F5F8FC", "#D8E3F0", "#45678C"),
        NotificationKind.ReminderScan => Palette(kind, "#7B6A99", "#FAF7FC", "#E5DCEF", "#62507F"),
        _ => Palette(kind, "#6F9484", "#F7FBF8", "#D8E9E1", "#52755F"),
    };

    private static NotificationTheme Palette(NotificationKind kind, string accent, string paper, string edge, string ink) => new(
        kind,
        kind switch
        {
            NotificationKind.Overdue => "OVERDUE",
            NotificationKind.SoftwareError => "ERROR",
            NotificationKind.AiConfiguration => "AI",
            NotificationKind.ReminderScan => "REMINDER",
            _ => "TODO",
        },
        PaperGradient(paper),
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(edge)!),
        HeaderGradient(),
        FlapGradient(paper),
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent)!),
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(ink)!),
        new SolidColorBrush(Color.FromRgb(0x6F, 0x6A, 0x60)),
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(edge)!),
        new SolidColorBrush(Shade((Color)ColorConverter.ConvertFromString(edge)!, .22)),
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent)!),
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(paper)!),
        new SolidColorBrush(Colors.White));

    private static LinearGradientBrush PaperGradient(string paper)
    {
        var color = (Color)ColorConverter.ConvertFromString(paper)!;
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(.85, 1),
        };
        brush.GradientStops.Add(new GradientStop(Lighten(color, .16), 0));
        brush.GradientStops.Add(new GradientStop(color, .55));
        brush.GradientStops.Add(new GradientStop(Shade(color, .06), 1));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush HeaderGradient()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 1));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush FlapGradient(string paper)
    {
        var color = (Color)ColorConverter.ConvertFromString(paper)!;
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        brush.GradientStops.Add(new GradientStop(Lighten(color, .22), 0));
        brush.GradientStops.Add(new GradientStop(Shade(color, .04), 1));
        brush.Freeze();
        return brush;
    }

    private static Color Lighten(Color color, double amount) => Mix(color, Colors.White, amount);
    private static Color Shade(Color color, double amount) => Mix(color, Colors.Black, amount);

    private static Color Mix(Color from, Color to, double amount) => Color.FromRgb(
        (byte)(from.R + (to.R - from.R) * amount),
        (byte)(from.G + (to.G - from.G) * amount),
        (byte)(from.B + (to.B - from.B) * amount));
}
