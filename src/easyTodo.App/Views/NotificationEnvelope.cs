using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;
using Path = System.Windows.Shapes.Path;

namespace easyTodo.App.Views;

public sealed class NotificationEnvelope : UserControl
{
    internal const double CardWidth = 380;
    internal const double CollapsedHeight = 152;
    internal const double ExpandedHeight = 224;
    internal const double StackEar = 55;
    internal const double StackOverlap = CollapsedHeight - StackEar;

    private readonly Border _paper;
    private readonly Rectangle _stripe;
    private readonly Path _flap;
    private readonly Border _typeStrip;
    private readonly TextBlock _typeText;
    private readonly TextBlock _key;
    private readonly TextBlock _time;
    private readonly TextBlock _title;
    private readonly TextBlock _subtitle;
    private readonly TextBlock _summary;
    private readonly TextBlock _meta;
    private readonly StackPanel _actions;
    private readonly Border _unread;
    private readonly FrameworkElement _dial;
    private readonly Border _smallStamp;
    private readonly Border _drawn;
    private readonly TranslateTransform _summaryShift = new();
    private readonly TranslateTransform _metaShift = new();
    private readonly TranslateTransform _actionsShift = new();
    private readonly RotateTransform _dialRotate = new() { Angle = -8 };
    private readonly ScaleTransform _dialScale = new() { ScaleX = .9, ScaleY = .9 };
    private readonly ScaleTransform _smallStampScale = new() { ScaleX = 1, ScaleY = 1 };
    private readonly ScaleTransform _drawnScale = new() { ScaleX = 1.25, ScaleY = 1.25 };
    private readonly Button _primaryButton;
    private readonly Button _secondaryButton;
    private readonly Button _closeButton;
    private bool _detailEnabled = true;

    public event Action<AppNotification>? Activated;
    public event Action<AppNotification>? ActionRequested;
    public event Action<AppNotification, NotificationAction>? AdditionalActionRequested;
    public event Action<AppNotification>? CloseRequested;

    public AppNotification Notification { get; private set; } = null!;
    internal NotificationTheme Theme { get; private set; } = null!;
    public bool ShowCloseButton { get; private set; }
    public bool IsExpanded { get; private set; }
    public bool IsOpen { get; private set; }
    public bool IsLastInStack { get; set; }
    public int Sequence { get; internal set; }

    public NotificationEnvelope()
    {
        Width = CardWidth;
        Height = CollapsedHeight;
        Focusable = false;
        Cursor = Cursors.Hand;
        Background = Brushes.Transparent;
        ClipToBounds = true;

        var root = new Grid();
        Content = root;
        _paper = new Border
        {
            Background = AirMailArt.PaperBrush,
            BorderBrush = AirMailArt.HairlineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Tag = "notification-paper",
        };
        root.Children.Add(_paper);

        var canvas = new Canvas { Background = Brushes.Transparent };
        _paper.Child = canvas;

        _stripe = new Rectangle
        {
            Width = CardWidth,
            Height = 5,
            Fill = AirMailArt.StripeBrush,
            Opacity = .9,
            Tag = "notification-stripe",
        };
        canvas.Children.Add(_stripe);

        _flap = new Path
        {
            Data = Geometry.Parse("M0,4 L190,112 L380,4 M0,220 L190,112 L380,220"),
            Width = CardWidth,
            Height = ExpandedHeight,
            Stretch = Stretch.Fill,
            Stroke = AirMailArt.HairlineBrush,
            StrokeThickness = 2,
            Opacity = .7,
            Tag = "notification-flap",
        };
        canvas.Children.Add(_flap);

        _typeStrip = new Border
        {
            Width = 44,
            Tag = "notification-type-strip",
        };
        Canvas.SetLeft(_typeStrip, 0);
        Canvas.SetTop(_typeStrip, 5);
        canvas.Children.Add(_typeStrip);

        _typeText = new TextBlock
        {
            FontFamily = AirMailArt.SansFont,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = AirMailArt.OnPaperBrush,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new RotateTransform(-90),
            Tag = "notification-type-label",
        };
        canvas.Children.Add(_typeText);

        var head = new Grid { Width = 294, Height = 15 };
        Canvas.SetLeft(head, 66);
        Canvas.SetTop(head, 12);
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _key = new TextBlock
        {
            FontFamily = AirMailArt.MonoFont,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "notification-key",
        };
        head.Children.Add(_key);
        _time = new TextBlock
        {
            FontFamily = AirMailArt.MonoFont,
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            Foreground = AirMailArt.MutedBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "notification-time",
        };
        Grid.SetColumn(_time, 1);
        head.Children.Add(_time);
        canvas.Children.Add(head);

        _title = new TextBlock
        {
            FontFamily = AirMailArt.SerifFont,
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = AirMailArt.InkBrush,
            Width = 292,
            Height = 64,
            LineHeight = 32,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Tag = "notification-title",
        };
        Canvas.SetLeft(_title, 66);
        Canvas.SetTop(_title, 29);
        canvas.Children.Add(_title);

        _subtitle = new TextBlock
        {
            FontFamily = AirMailArt.SansFont,
            FontSize = 11.5,
            Foreground = AirMailArt.Brush("#8A8478"),
            Width = 292,
            Height = 18,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = Visibility.Collapsed,
            Tag = "notification-subtitle",
        };
        Canvas.SetLeft(_subtitle, 66);
        Canvas.SetTop(_subtitle, 64);
        canvas.Children.Add(_subtitle);

        _summary = new TextBlock
        {
            FontFamily = AirMailArt.SansFont,
            FontSize = 13,
            LineHeight = 22,
            Foreground = AirMailArt.MutedBrush,
            Width = 292,
            Height = 22,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = 0,
            RenderTransform = _summaryShift,
            Tag = "notification-summary",
        };
        Canvas.SetLeft(_summary, 66);
        Canvas.SetTop(_summary, 101);
        canvas.Children.Add(_summary);

        _meta = new TextBlock
        {
            FontFamily = AirMailArt.MonoFont,
            FontSize = 11,
            Foreground = AirMailArt.MutedBrush,
            Width = 292,
            Height = 18,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = 0,
            RenderTransform = _metaShift,
            Tag = "notification-meta",
        };
        Canvas.SetLeft(_meta, 66);
        Canvas.SetTop(_meta, 131);
        canvas.Children.Add(_meta);

        _actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Width = 298,
            Height = 44,
            Opacity = 0,
            IsHitTestVisible = false,
            RenderTransform = _actionsShift,
            Tag = "notification-actions",
        };
        Canvas.SetLeft(_actions, 66);
        Canvas.SetTop(_actions, 164);
        canvas.Children.Add(_actions);

        _primaryButton = AirMailArt.CreateButton("", null, AirMailArt.ButtonStyle.Stamp, AirMailArt.TodoBrush, false);
        _primaryButton.Tag = "notification-action";
        _primaryButton.Click += OnPrimaryClick;
        _secondaryButton = AirMailArt.CreateButton("", null, AirMailArt.ButtonStyle.Outline, AirMailArt.PostmarkBrush, true);
        _secondaryButton.Tag = "notification-secondary-action";
        _secondaryButton.Margin = new Thickness(12, 0, 0, 0);
        _secondaryButton.Click += OnSecondaryClick;
        _closeButton = AirMailArt.CreateButton("关闭", "ESC", AirMailArt.ButtonStyle.Ghost, AirMailArt.PostmarkBrush, false);
        _closeButton.Tag = "notification-close";
        _closeButton.Margin = new Thickness(12, 0, 0, 0);
        _closeButton.Click += (_, e) =>
        {
            e.Handled = true;
            CloseRequested?.Invoke(Notification);
        };
        _actions.Children.Add(_primaryButton);
        _actions.Children.Add(_secondaryButton);
        _actions.Children.Add(_closeButton);

        _dial = AirMailArt.CreateDial(48, AirMailArt.PostmarkBrush);
        Canvas.SetRight(_dial, 18);
        Canvas.SetTop(_dial, 12);
        _dial.Opacity = 0;
        _dial.RenderTransformOrigin = new Point(.5, .5);
        _dial.RenderTransform = new TransformGroup { Children = { _dialRotate, _dialScale } };
        _dial.Tag = "notification-dial";
        canvas.Children.Add(_dial);

        _smallStamp = AirMailArt.CreatePerforatedStamp(44, 58, 2.4, 6,
            new SolidColorBrush(Color.FromArgb(0x24, 0x2B, 0x26, 0x1E)), AirMailArt.PaperBrush);
        Canvas.SetRight(_smallStamp, 18);
        Canvas.SetTop(_smallStamp, 92);
        _smallStamp.Opacity = .62;
        _smallStamp.RenderTransformOrigin = new Point(.5, .5);
        _smallStamp.RenderTransform = _smallStampScale;
        _smallStamp.Tag = "notification-small-stamp";
        canvas.Children.Add(_smallStamp);

        _drawn = new Border
        {
            BorderBrush = AirMailArt.TodoBrush,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(Color.FromArgb(0x80, 0xFC, 0xFA, 0xF2)),
            Padding = new Thickness(12, 7, 12, 7),
            Opacity = 0,
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new TransformGroup
            {
                Children = { new RotateTransform(-8), _drawnScale },
            },
            IsHitTestVisible = false,
            Tag = "notification-drawn",
        };
        _drawn.Child = new TextBlock
        {
            Text = "已取走 / DRAWN",
            FontFamily = AirMailArt.MonoFont,
            FontSize = 11,
            Foreground = AirMailArt.TodoBrush,
        };
        Canvas.SetRight(_drawn, 30);
        canvas.Children.Add(_drawn);

        _unread = new Border
        {
            Width = 3,
            Background = AirMailArt.StripeBlueBrush,
            Opacity = .35,
            IsHitTestVisible = false,
            Tag = "notification-unread",
        };
        Canvas.SetLeft(_unread, 0);
        Canvas.SetTop(_unread, 5);
        canvas.Children.Add(_unread);

        MouseLeftButtonDown += OnCardClick;
        Unloaded += (_, _) => StopAnimations();
        SetExpanded(false);
    }

    public void SetNotification(AppNotification notification, bool showCloseButton)
    {
        Notification = notification;
        ShowCloseButton = showCloseButton;
        _detailEnabled = !showCloseButton;
        Theme = NotificationTheme.For(notification.Kind);

        if (Sequence <= 0) Sequence = 1;
        _paper.Background = AirMailArt.PaperBrush;
        _paper.BorderBrush = AirMailArt.HairlineBrush;
        _typeStrip.Background = Theme.AccentBrush;
        _typeText.Text = Theme.TabLabel;
        _typeText.Foreground = AirMailArt.OnPaperBrush;
        _key.Text = $"{Theme.Code} / {Sequence:00}";
        _key.Foreground = Theme.AccentBrush;
        _time.Text = (notification.PublishedAt ?? notification.OccurredAt).ToString("MM-dd HH:mm");
        _title.Text = notification.Title;
        var isError = notification.Kind == NotificationKind.SoftwareError;
        _subtitle.Text = isError ? notification.Message : "";
        _subtitle.Visibility = isError ? Visibility.Visible : Visibility.Collapsed;
        _summary.Text = isError ? BuildErrorSummary(notification) : notification.Message;
        if (isError)
        {
            Canvas.SetTop(_summary, 92);
            _summary.Height = 44;
            _summary.TextWrapping = TextWrapping.Wrap;
        }
        else
        {
            Canvas.SetTop(_summary, 101);
            _summary.Height = 22;
            _summary.TextWrapping = TextWrapping.NoWrap;
        }
        _meta.Text = BuildMeta(notification);
        _meta.Visibility = _meta.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (notification.Kind == NotificationKind.Overdue) ApplyOverdueEmphasis(notification);
        _drawn.BorderBrush = Theme.AccentBrush;
        ((TextBlock)_drawn.Child).Foreground = Theme.AccentBrush;

        ConfigureActions(notification);
        UpdateUnread(notification.IsRead);
        AutomationProperties.SetName(this, $"{notification.TypeLabel}：{notification.Title}");
        if (showCloseButton) SetExpanded(true);
    }

    public void UpdateNotification(AppNotification notification)
    {
        if (Notification.Id != notification.Id) return;
        Notification = notification;
        UpdateUnread(notification.IsRead);
    }

    public void SetExpanded(bool expanded)
    {
        if (!_detailEnabled) expanded = true;
        if (IsExpanded == expanded && Height == (expanded ? ExpandedHeight : CollapsedHeight) &&
            Math.Abs(_typeStrip.Height - (expanded ? ExpandedHeight - 5 : CollapsedHeight - 5)) < .1) return;
        IsExpanded = expanded;
        var target = expanded ? ExpandedHeight : CollapsedHeight;
        // 展开/压缩时长统一取 HTML 模型的 1/2。
        var duration = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(140));
        var ease = CubicBezierEase.Css(.2, .8, .2, 1);
        AnimateDouble(this, HeightProperty, target, duration, ease);
        AnimateDouble(_typeStrip, Border.HeightProperty, target - 5, duration, ease);
        AnimateDouble(_unread, Border.HeightProperty, target - 5, duration, ease);
        PositionTypeLabel(target);

        var titleDuration = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(130));
        AnimateDouble(_title, TextBlock.FontSizeProperty, expanded ? 24 : 19, titleDuration, ease);

        var reveal = expanded && !IsOpen;
        var revealEase = CubicBezierEase.Css(.25, .1, .25, 1);
        var delaySummary = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(expanded ? 110 : 0));
        var delayActions = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(expanded ? 130 : 0));
        var fadeDuration = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(expanded ? 90 : 60));
        var actionsDuration = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(expanded ? 100 : 60));
        AnimateReveal(_summary, _summaryShift, reveal, fadeDuration, delaySummary, 6, revealEase);
        AnimateReveal(_meta, _metaShift, reveal, fadeDuration, delaySummary, 6, revealEase);
        AnimateReveal(_actions, _actionsShift, reveal, actionsDuration, delayActions, 8, revealEase);
        _actions.IsHitTestVisible = reveal;

        var dialDuration = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(110));
        var dialDelay = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(expanded ? 90 : 0));
        AnimateDouble(_dial, UIElement.OpacityProperty, reveal ? .24 : 0, dialDuration, revealEase, dialDelay);
        AnimateDouble(_dialRotate, RotateTransform.AngleProperty, reveal ? 0 : -8, dialDuration, revealEase, dialDelay);
        AnimateDouble(_dialScale, ScaleTransform.ScaleXProperty, reveal ? 1 : .9, dialDuration, revealEase, dialDelay);
        AnimateDouble(_dialScale, ScaleTransform.ScaleYProperty, reveal ? 1 : .9, dialDuration, revealEase, dialDelay);
        var stampDuration = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(110));
        AnimateDouble(_smallStampScale, ScaleTransform.ScaleXProperty, reveal ? 1.06 : 1, stampDuration, revealEase);
        AnimateDouble(_smallStampScale, ScaleTransform.ScaleYProperty, reveal ? 1.06 : 1, stampDuration, revealEase);
    }

    public void SetOpened(bool opened)
    {
        IsOpen = opened;
        if (opened) SetExpanded(true);
        _actions.IsHitTestVisible = !opened && IsExpanded;
        AnimateDouble(_actions, UIElement.OpacityProperty, 0, ReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(120));
        var duration = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(opened ? 250 : 120));
        AnimateDouble(_drawn, UIElement.OpacityProperty, opened ? .62 : 0, duration);
        var scaleDuration = ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(opened ? 320 : 120));
        var ease = new CubicBezierEase { X1 = .34, Y1 = 1.56, X2 = .64, Y2 = 1 };
        AnimateDouble(_drawnScale, ScaleTransform.ScaleXProperty, opened ? 1 : 1.25, scaleDuration, ease);
        AnimateDouble(_drawnScale, ScaleTransform.ScaleYProperty, opened ? 1 : 1.25, scaleDuration, ease);
        Canvas.SetTop(_drawn, (ExpandedHeight * .52) - 16);
    }

    private void ConfigureActions(AppNotification notification)
    {
        _primaryButton.Visibility = Visibility.Collapsed;
        _secondaryButton.Visibility = Visibility.Collapsed;
        _closeButton.Visibility = ShowCloseButton ? Visibility.Visible : Visibility.Collapsed;

        if (notification.Action is { } action)
        {
            AirMailArt.ConfigureButton(_primaryButton, action.Label, ActionKey(action.Kind),
                AirMailArt.ButtonStyle.Stamp, Theme.AccentBrush, false);
            _primaryButton.Visibility = Visibility.Visible;
        }
        else if (notification.Kind == NotificationKind.SoftwareError)
        {
            AirMailArt.ConfigureButton(_primaryButton, "查看日志", "LOG",
                AirMailArt.ButtonStyle.Stamp, Theme.AccentBrush, false);
            _primaryButton.Visibility = Visibility.Visible;
        }

        if (notification.TaskId is not null && notification.Kind is NotificationKind.TodoDue or NotificationKind.Overdue)
        {
            AirMailArt.ConfigureButton(_secondaryButton,
                notification.Kind == NotificationKind.Overdue ? "延期到明天" : "延期 15 分钟", null,
                AirMailArt.ButtonStyle.Outline, AirMailArt.PostmarkBrush, true);
            _secondaryButton.Visibility = Visibility.Visible;
        }
        else if (notification.Kind == NotificationKind.SoftwareError)
        {
            AirMailArt.ConfigureButton(_secondaryButton, "复制报错信息", "COPY",
                AirMailArt.ButtonStyle.Outline, AirMailArt.PostmarkBrush, false);
            _secondaryButton.Visibility = Visibility.Visible;
        }
        else if (notification.Kind == NotificationKind.ReminderScan)
        {
            AirMailArt.ConfigureButton(_secondaryButton, "查看日志", "LOG",
                AirMailArt.ButtonStyle.Outline, AirMailArt.PostmarkBrush, false);
            _secondaryButton.Visibility = Visibility.Visible;
        }
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        AirMailArt.Punch(_primaryButton);
        if (Notification.Action is null && Notification.Kind == NotificationKind.SoftwareError)
            AdditionalActionRequested?.Invoke(Notification, new NotificationAction("查看日志", NotificationActionKind.OpenLogs));
        else
            ActionRequested?.Invoke(Notification);
    }

    private void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var action = Notification.TaskId is not null && Notification.Kind is NotificationKind.TodoDue or NotificationKind.Overdue
            ? new NotificationAction(Notification.Kind == NotificationKind.Overdue ? "延期到明天" : "延期 15 分钟",
                NotificationActionKind.SnoozeTask, Notification.Kind == NotificationKind.Overdue ? "1440" : "15")
            : Notification.Kind == NotificationKind.SoftwareError
                ? new NotificationAction("复制报错信息", NotificationActionKind.CopyErrorInfo)
                : new NotificationAction("查看日志", NotificationActionKind.OpenLogs);
        AdditionalActionRequested?.Invoke(Notification, action);
    }

    private void PositionTypeLabel(double height)
    {
        _typeText.Width = Math.Max(16, height - 33);
        _typeText.Height = 16;
        Canvas.SetLeft(_typeText, 14);
        Canvas.SetTop(_typeText, 5 + height / 2 - 8);
        Canvas.SetTop(_drawn, height * .52 - 16);
    }

    internal void StopAnimations()
    {
        BeginAnimation(HeightProperty, null);
        BeginAnimation(Canvas.TopProperty, null);
        _typeStrip.BeginAnimation(Border.HeightProperty, null);
        _unread.BeginAnimation(Border.HeightProperty, null);
        _unread.BeginAnimation(UIElement.OpacityProperty, null);
        _title.BeginAnimation(TextBlock.FontSizeProperty, null);
        _summary.BeginAnimation(UIElement.OpacityProperty, null);
        _meta.BeginAnimation(UIElement.OpacityProperty, null);
        _actions.BeginAnimation(UIElement.OpacityProperty, null);
        _summaryShift.BeginAnimation(TranslateTransform.YProperty, null);
        _metaShift.BeginAnimation(TranslateTransform.YProperty, null);
        _actionsShift.BeginAnimation(TranslateTransform.YProperty, null);
        _dial.BeginAnimation(UIElement.OpacityProperty, null);
        _dialRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        _dialScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _dialScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _smallStampScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _smallStampScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _drawn.BeginAnimation(UIElement.OpacityProperty, null);
        _drawnScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _drawnScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    private void UpdateUnread(bool isRead)
    {
        _unread.BeginAnimation(UIElement.OpacityProperty, null);
        _unread.Visibility = isRead ? Visibility.Collapsed : Visibility.Visible;
        if (isRead || ReducedMotion)
        {
            _unread.Opacity = .35;
            return;
        }
        _unread.Opacity = .35;
        var animation = new DoubleAnimation(.35, 1, TimeSpan.FromMilliseconds(1200))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        _unread.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    public const string OverdueMessageTail = " 已过截止时间，仍未完成。";
    internal const string OverdueMetaTail = " · 仍未完成";

    // 逾期信封：待办标题与截止时间是真正的消息，用下划线与装饰性的邮政文字区分
    private void ApplyOverdueEmphasis(AppNotification notification)
    {
        if (notification.Message.EndsWith(OverdueMessageTail, StringComparison.Ordinal))
        {
            var taskTitle = notification.Message[..^OverdueMessageTail.Length];
            if (taskTitle.Length > 0)
            {
                _summary.Inlines.Clear();
                _summary.Inlines.Add(new System.Windows.Documents.Underline(new System.Windows.Documents.Run(taskTitle)));
                _summary.Inlines.Add(new System.Windows.Documents.Run(OverdueMessageTail.TrimStart()));
            }
        }
        _meta.Inlines.Clear();
        _meta.Inlines.Add(new System.Windows.Documents.Run("截止 "));
        _meta.Inlines.Add(new System.Windows.Documents.Underline(new System.Windows.Documents.Run(
            $"{notification.OccurredAt:MM-dd} 周{Weekday(notification.OccurredAt)} {notification.OccurredAt:HH:mm}")));
        _meta.Inlines.Add(new System.Windows.Documents.Run(OverdueMetaTail));
    }

    public static string BuildMeta(AppNotification notification) => notification.Kind switch
    {
        NotificationKind.TodoDue => $"设置时间 {notification.OccurredAt:MM-dd} 周{Weekday(notification.OccurredAt)} {notification.OccurredAt:HH:mm} · 提醒 · 准时",
        NotificationKind.Overdue => $"截止 {notification.OccurredAt:MM-dd} 周{Weekday(notification.OccurredAt)} {notification.OccurredAt:HH:mm} · 仍未完成",
        NotificationKind.SoftwareError => "",
        NotificationKind.AiConfiguration => "AI 模型配置 · 可在模型设置中检查",
        NotificationKind.ReminderScan => "提醒扫描异常 · 可重新扫描",
        NotificationKind.Milestone => $"统计时间 {notification.OccurredAt:yyyy-MM-dd}",
        _ => notification.OccurredAt.ToString("yyyy-MM-dd HH:mm"),
    };

    internal static string Weekday(DateTimeOffset value) => "日一二三四五六"[(int)value.DayOfWeek].ToString();

    /// <summary>错误通知摘要 = 异常全文首行（类型+消息）；无异常详情时为空，副标题已承载说明文字。</summary>
    public static string BuildErrorSummary(AppNotification notification)
    {
        if (notification.Detail is not { Length: > 0 } detail) return "";
        var firstLine = detail.Split('\n')[0].TrimEnd('\r');
        return firstLine.Trim();
    }

    private static string ActionKey(NotificationActionKind kind) => kind switch
    {
        NotificationActionKind.CompleteTask => "DONE",
        NotificationActionKind.OpenTask => "OPEN",
        NotificationActionKind.OpenAiSettings => "SETTINGS",
        NotificationActionKind.RescanReminders => "RETRY",
        NotificationActionKind.SnoozeTask => "LATER",
        NotificationActionKind.OpenLogs => "LOG",
        NotificationActionKind.CopyErrorInfo => "COPY",
        _ => "",
    };

    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || FindButton(e.OriginalSource as DependencyObject) is not null) return;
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

    internal static bool ReducedMotion => !SystemParameters.ClientAreaAnimation || PaperMotion.Speed == AnimationSpeed.Off;

    internal static void AnimateDouble(IAnimatable target, DependencyProperty property, double value,
        TimeSpan duration, IEasingFunction? easing = null, TimeSpan? delay = null)
    {
        var element = (DependencyObject)target;
        if (duration <= TimeSpan.Zero)
        {
            element.SetValue(property, value);
            return;
        }
        var from = element.GetValue(property) is double current && double.IsFinite(current) ? current : value;
        element.SetValue(property, value);
        var begin = delay ?? TimeSpan.Zero;
        if (begin <= TimeSpan.Zero)
        {
            var animation = new DoubleAnimation(from, value, duration)
            {
                EasingFunction = easing,
                FillBehavior = FillBehavior.Stop,
            };
            target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
            return;
        }
        var total = duration + begin;
        var frames = new DoubleAnimationUsingKeyFrames
        {
            Duration = total,
            FillBehavior = FillBehavior.Stop,
        };
        frames.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromPercent(begin.TotalMilliseconds / total.TotalMilliseconds)));
        frames.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromPercent(1)) { EasingFunction = easing });
        target.BeginAnimation(property, frames, HandoffBehavior.SnapshotAndReplace);
    }

    private static void AnimateReveal(FrameworkElement element, TranslateTransform shift, bool visible,
        TimeSpan duration, TimeSpan delay, double distance, IEasingFunction? easing = null)
    {
        AnimateDouble(element, UIElement.OpacityProperty, visible ? 1 : 0, duration, easing, delay);
        AnimateDouble(shift, TranslateTransform.YProperty, visible ? 0 : distance, duration, easing, delay);
    }
}

internal sealed record NotificationTheme(
    NotificationKind Kind,
    string Code,
    string TabLabel,
    Color Accent,
    Color Tint,
    Brush AccentBrush,
    Brush TintBrush,
    Brush PaperBrush,
    Brush InkBrush,
    Brush MutedBrush,
    Brush HairlineBrush,
    Brush OnPaperBrush)
{
    private static readonly IReadOnlyDictionary<NotificationKind, NotificationTheme> Themes = CreateThemes();

    public static NotificationTheme For(NotificationKind kind) => Themes.TryGetValue(kind, out var theme)
        ? theme
        : Themes[NotificationKind.TodoDue];

    private static IReadOnlyDictionary<NotificationKind, NotificationTheme> CreateThemes()
    {
        NotificationTheme Create(NotificationKind kind, string code, string tab, string accent, string tint) => new(
            kind, code, tab, AirMailArt.ParseColor(accent), AirMailArt.ParseColor(tint),
            AirMailArt.Brush(accent), AirMailArt.Brush(tint), AirMailArt.PaperBrush,
            AirMailArt.InkBrush, AirMailArt.MutedBrush, AirMailArt.HairlineBrush, AirMailArt.OnPaperBrush);
        return new Dictionary<NotificationKind, NotificationTheme>
        {
            [NotificationKind.TodoDue] = Create(NotificationKind.TodoDue, "TODO", "任务类型", "#2B5A4C", "#EEF1E7"),
            [NotificationKind.Overdue] = Create(NotificationKind.Overdue, "OVERDUE", "待办逾期", "#B07522", "#F6EAD6"),
            [NotificationKind.SoftwareError] = Create(NotificationKind.SoftwareError, "ERROR", "系统错误", "#A32B2B", "#F6E2E0"),
            [NotificationKind.Milestone] = Create(NotificationKind.Milestone, "MILESTONE", "里程碑", "#2F4FA2", "#E6EBF6"),
            [NotificationKind.AiConfiguration] = Create(NotificationKind.AiConfiguration, "AI", "AI 配置", "#65558C", "#EEE9F6"),
            [NotificationKind.ReminderScan] = Create(NotificationKind.ReminderScan, "REMINDER", "扫描异常", "#4D4740", "#EFEAE0"),
        };
    }
}

internal static class AirMailArt
{
    public static readonly FontFamily SerifFont = new("Noto Serif SC, Songti SC, SimSun");
    public static readonly FontFamily SansFont = new("Noto Sans SC, Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
    public static readonly FontFamily MonoFont = new("JetBrains Mono, Consolas, Courier New");

    public static readonly Brush PaperBrush = Brush("#FCFAF2");
    public static readonly Brush PaperBackBrush = Brush("#F5EFE0");
    public static readonly Brush HairlineBrush = Brush("#D9CDB0");
    public static readonly Brush InkBrush = Brush("#221F1C");
    public static readonly Brush MutedBrush = Brush("#6B655C");
    public static readonly Brush PostmarkBrush = Brush("#4D4740");
    public static readonly Brush OnPaperBrush = Brush("#FCFAF2");
    public static readonly Brush StripeBlueBrush = Brush("#2F4FA2");
    public static readonly Brush StripeRedBrush = Brush("#B5322F");
    public static readonly Brush StampDeepBrush = Brush("#0F4C45");
    public static readonly Brush StampGreenBrush = Brush("#165049");
    public static readonly Brush TodoBrush = Brush("#2B5A4C");
    public static readonly Brush PerfBrush = Brush("#C7B894");

    public static Brush StripeBrush { get; } = CreateStripe();
    public static Brush PerforationBrush { get; } = CreatePerforation();

    public static Color ParseColor(string value) => (Color)ColorConverter.ConvertFromString(value);

    public static Brush Brush(string value)
    {
        var brush = new SolidColorBrush(ParseColor(value));
        brush.Freeze();
        return brush;
    }

    public static FrameworkElement CreatePlane(double size, Brush stroke)
    {
        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = new Path
            {
                Data = Geometry.Parse("M20,4 L22.2,17 L36,24 L36,27.4 L21,23.2 L21,30 L26,34 L26,36 L20,34 L14,36 L14,34 L19,30 L19,23.2 L4,27.4 L4,24 L17.8,17 Z"),
                Stroke = stroke,
                StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
            },
        };
    }

    public static FrameworkElement CreateDial(double size, Brush stroke)
    {
        var canvas = new Canvas { Width = 64, Height = 64 };
        canvas.Children.Add(new Ellipse { Width = 52, Height = 52, Stroke = stroke, StrokeThickness = 1 });
        Canvas.SetLeft(canvas.Children[^1], 6);
        Canvas.SetTop(canvas.Children[^1], 6);
        canvas.Children.Add(new Ellipse
        {
            Width = 38,
            Height = 38,
            Stroke = stroke,
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection([2, 4]),
        });
        Canvas.SetLeft(canvas.Children[^1], 13);
        Canvas.SetTop(canvas.Children[^1], 13);
        canvas.Children.Add(new Line { X1 = 32, Y1 = 3, X2 = 32, Y2 = 61, Stroke = stroke, StrokeThickness = .8, Opacity = .7 });
        canvas.Children.Add(new Line { X1 = 3, Y1 = 32, X2 = 61, Y2 = 32, Stroke = stroke, StrokeThickness = .8, Opacity = .7 });
        canvas.Children.Add(new Ellipse { Width = 16, Height = 16, Stroke = stroke, StrokeThickness = 1 });
        Canvas.SetLeft(canvas.Children[^1], 24);
        Canvas.SetTop(canvas.Children[^1], 24);
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M32,26 L34.2,32 L32,38 L29.8,32 Z"),
            Stroke = stroke,
            StrokeThickness = .9,
        });
        return new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, Child = canvas };
    }

    public static Border CreateStamp(double width, double height, Brush surface)
    {
        var stamp = CreatePerforatedStamp(width, height, 3, 8, StampDeepBrush, surface);
        var content = new Grid();
        var plane = CreatePlane(34, Brush("#E8EFE9"));
        content.Children.Add(plane);
        var label = new TextBlock
        {
            Text = "AIR MAIL",
            FontFamily = MonoFont,
            FontSize = 8,
            Foreground = Brush("#CDD9D2"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 13),
        };
        content.Children.Add(label);
        stamp.Child = content;
        return stamp;
    }

    public static Border CreatePerforatedStamp(double width, double height, double radius, double spacing,
        Brush fill, Brush surface)
    {
        var canvas = new Canvas { Width = width, Height = height, Background = fill, ClipToBounds = true };
        var diameter = radius * 2;
        for (var x = 4.0; x < width; x += spacing)
        {
            canvas.Children.Add(Hole(x, 4, diameter, surface));
            canvas.Children.Add(Hole(x, height - 4, diameter, surface));
        }
        for (var y = 4.0; y < height; y += spacing)
        {
            canvas.Children.Add(Hole(4, y, diameter, surface));
            canvas.Children.Add(Hole(width - 4, y, diameter, surface));
        }
        return new Border
        {
            Width = width,
            Height = height,
            Background = fill,
            Child = canvas,
            Tag = "perforated-stamp",
        };
    }

    private static Ellipse Hole(double centerX, double centerY, double diameter, Brush surface)
    {
        var hole = new Ellipse { Width = diameter, Height = diameter, Fill = surface };
        Canvas.SetLeft(hole, centerX - diameter / 2);
        Canvas.SetTop(hole, centerY - diameter / 2);
        return hole;
    }

    public static Canvas CreateBarcode(double width, double height, int seed)
    {
        var canvas = new Canvas { Width = width, Height = height };
        var state = seed;
        var x = 0.0;
        while (x < width - 2)
        {
            state = (int)((state * 1103515245L + 12345) % 2147483648);
            var random = state / 2147483648.0;
            var bar = 1 + (int)Math.Round(random * 3);
            state = (int)((state * 1103515245L + 12345) % 2147483648);
            random = state / 2147483648.0;
            var gap = 1 + (int)Math.Round(random * 3);
            canvas.Children.Add(new Rectangle
            {
                Width = bar,
                Height = height,
                Fill = InkBrush,
            });
            Canvas.SetLeft(canvas.Children[^1], x);
            x += bar + gap;
        }
        return canvas;
    }

    public static Button CreateButton(string label, string? key, ButtonStyle style, Brush accent, bool chevron)
    {
        var button = new Button
        {
            Height = 44,
            Padding = new Thickness(13, 0, 13, 0),
            BorderThickness = style == ButtonStyle.Outline ? new Thickness(1.5) : new Thickness(0),
            FontFamily = SansFont,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = style == ButtonStyle.Stamp ? OnPaperBrush : style == ButtonStyle.Outline ? PostmarkBrush : MutedBrush,
            Background = style == ButtonStyle.Stamp ? accent : Brushes.Transparent,
            BorderBrush = style == ButtonStyle.Outline ? PostmarkBrush : Brushes.Transparent,
            Cursor = Cursors.Hand,
            Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new ScaleTransform(1, 1),
        };
        button.MouseEnter += (_, _) =>
        {
            if (button.Resources["airmail-style"] is ButtonStyle current && current == ButtonStyle.Stamp &&
                button.Resources["airmail-accent"] is Brush currentAccent)
                button.Background = Lighten(currentAccent, .12);
        };
        button.MouseLeave += (_, _) =>
        {
            if (button.Resources["airmail-style"] is ButtonStyle current && current == ButtonStyle.Stamp &&
                button.Resources["airmail-accent"] is Brush currentAccent)
                button.Background = currentAccent;
        };
        var chrome = new Border
        {
            CornerRadius = new CornerRadius(2),
            Background = button.Background,
            BorderBrush = button.BorderBrush,
            BorderThickness = button.BorderThickness,
            Padding = button.Padding,
        };
        if (style == ButtonStyle.Stamp)
            chrome.Effect = new DropShadowEffect { BlurRadius = 0, ShadowDepth = 2, Direction = 270, Opacity = .18, Color = Colors.Black };
        else if (style == ButtonStyle.Outline)
            chrome.Effect = new DropShadowEffect { BlurRadius = 0, ShadowDepth = 2, Direction = 315, Opacity = .14, Color = ParseColor("#4D4740") };
        var presenter = new ContentPresenter { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        chrome.Child = presenter;
        var template = new ControlTemplate(typeof(Button));
        template.VisualTree = new FrameworkElementFactory(typeof(Border));
        var visual = template.VisualTree;
        visual.Name = "Chrome";
        visual.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        visual.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        visual.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        visual.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        visual.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        visual.SetValue(Border.EffectProperty, chrome.Effect);
        visual.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        if (style == ButtonStyle.Outline)
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x12, 0x4D, 0x47, 0x40))));
        else if (style == ButtonStyle.Ghost)
            hover.Setters.Add(new Setter(Control.ForegroundProperty, InkBrush));
        template.Triggers.Add(hover);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        if (style == ButtonStyle.Ghost)
            pressed.Setters.Add(new Setter(Control.RenderTransformProperty, new ScaleTransform(.97, .97)));
        else if (style == ButtonStyle.Outline)
        {
            pressed.Setters.Add(new Setter(Border.RenderTransformProperty, new TranslateTransform(1, 1)));
            pressed.Setters.Add(new Setter(Border.EffectProperty, null));
        }
        template.Triggers.Add(pressed);
        button.Template = template;
        ConfigureButton(button, label, key, style, accent, chevron);
        return button;
    }

    public static void ConfigureButton(Button button, string label, string? key, ButtonStyle style, Brush accent, bool chevron)
    {
        button.Resources["airmail-style"] = style;
        button.Resources["airmail-accent"] = accent;
        button.Background = style == ButtonStyle.Stamp ? accent : Brushes.Transparent;
        button.BorderBrush = style == ButtonStyle.Outline ? PostmarkBrush : Brushes.Transparent;
        button.BorderThickness = style == ButtonStyle.Outline ? new Thickness(1.5) : new Thickness(0);
        button.Foreground = style == ButtonStyle.Stamp ? OnPaperBrush : style == ButtonStyle.Outline ? PostmarkBrush : MutedBrush;
        button.Padding = style == ButtonStyle.Ghost ? new Thickness(8, 0, 8, 0) : new Thickness(13, 0, 13, 0);
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new TextBlock { Text = label, FontFamily = SansFont, FontSize = 14, FontWeight = FontWeights.Bold });
        if (!string.IsNullOrEmpty(key))
        {
            content.Children.Add(new TextBlock
            {
                Text = key,
                FontFamily = MonoFont,
                FontSize = 9,
                FontWeight = FontWeights.Medium,
                Opacity = .72,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        if (chevron)
        {
            content.Children.Add(new Path
            {
                Data = Geometry.Parse("M2,4.5 L6,8.5 L10,4.5"),
                Width = 11,
                Height = 11,
                Stroke = button.Foreground,
                StrokeThickness = 2.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Opacity = .75,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        button.Content = content;
    }

    public static void Punch(Button button)
    {
        if (NotificationEnvelope.ReducedMotion) return;
        if (button.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform(1, 1);
            button.RenderTransform = scale;
        }
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, CreatePunchAnimation());
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, CreatePunchAnimation());
    }

    private static DoubleAnimationUsingKeyFrames CreatePunchAnimation()
    {
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(320)),
        };
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(.965, KeyTime.FromPercent(.3)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1.01, KeyTime.FromPercent(.65)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(1)));
        return animation;
    }

    public static Button CreateCloseButton()
    {
        var button = new Button
        {
            Content = "✕",
            Width = 34,
            Height = 34,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = SansFont,
            FontSize = 17,
            Foreground = MutedBrush,
            Cursor = Cursors.Hand,
            Focusable = false,
            RenderTransformOrigin = new Point(.5, .5),
            Tag = "notification-center-close",
        };
        var template = new ControlTemplate(typeof(Button));
        template.VisualTree = new FrameworkElementFactory(typeof(Border));
        var border = template.VisualTree;
        border.Name = "Chrome";
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(0));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, PaperBackBrush));
        hover.Setters.Add(new Setter(Control.ForegroundProperty, InkBrush));
        template.Triggers.Add(hover);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, PerfBrush));
        pressed.Setters.Add(new Setter(UIElement.RenderTransformProperty, new ScaleTransform(.9, .9)));
        template.Triggers.Add(pressed);
        button.Template = template;
        return button;
    }

    public static Brush Lighten(Brush brush, double amount)
    {
        if (brush is not SolidColorBrush solid) return brush;
        var color = solid.Color;
        return new SolidColorBrush(Color.FromRgb(
            (byte)Math.Min(255, color.R + (255 - color.R) * amount),
            (byte)Math.Min(255, color.G + (255 - color.G) * amount),
            (byte)Math.Min(255, color.B + (255 - color.B) * amount)));
    }

    private static LinearGradientBrush CreateStripe()
    {
        var side = 36 / Math.Sqrt(2);
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 36),
            EndPoint = new Point(side, 36 - side),
            SpreadMethod = GradientSpreadMethod.Repeat,
        };
        brush.GradientStops.Add(new GradientStop(ParseColor("#2F4FA2"), 0));
        brush.GradientStops.Add(new GradientStop(ParseColor("#2F4FA2"), 12 / 36.0));
        brush.GradientStops.Add(new GradientStop(ParseColor("#FCFAF2"), 12 / 36.0));
        brush.GradientStops.Add(new GradientStop(ParseColor("#FCFAF2"), 18 / 36.0));
        brush.GradientStops.Add(new GradientStop(ParseColor("#B5322F"), 18 / 36.0));
        brush.GradientStops.Add(new GradientStop(ParseColor("#B5322F"), 30 / 36.0));
        brush.GradientStops.Add(new GradientStop(ParseColor("#FCFAF2"), 30 / 36.0));
        brush.GradientStops.Add(new GradientStop(ParseColor("#FCFAF2"), 1));
        brush.Freeze();
        return brush;
    }

    private static DrawingBrush CreatePerforation()
    {
        var brush = new DrawingBrush
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 6, 3),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
            Drawing = new GeometryDrawing(PerfBrush, null, new EllipseGeometry(new Point(2, 1.5), 1.5, 1.5)),
        };
        brush.Freeze();
        return brush;
    }

    public enum ButtonStyle
    {
        Stamp,
        Outline,
        Ghost,
    }
}
