using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;

namespace easyTodo.App.Views;

public sealed class NotificationCenter : UserControl
{
    public const double ClosedWidth = 428;
    public const double ExpandedGap = 55;
    private const double ListTop = 108;

    private readonly Canvas _root = new();
    private readonly Border _stage;
    private readonly Canvas _surface;
    private readonly Grid _topBar;
    private readonly TextBlock _summary;
    private readonly Grid _tabs;
    private readonly Button _allButton;
    private readonly Button _unreadButton;
    private readonly Button _markAllButton;
    private readonly Button _deleteAllButton;
    private readonly ScrollViewer _scroll;
    private readonly Canvas _stackCanvas;
    private readonly TextBlock _empty;
    private readonly Rectangle _noise;
    private readonly List<NotificationEnvelope> _cards = [];
    private IReadOnlyList<AppNotification> _notifications = [];
    private bool _unreadOnly;
    private int _hoverIndex = -1;
    private int _hoverCandidate = -1;
    private int _gapHoverIndex = -1;
    private NotificationEnvelope? _openCard;
    private DispatcherTimer? _hoverTimer;
    private DispatcherTimer? _hoverSettleTimer;
    private DispatcherTimer? _settleWatch;
    private long _settleDeadline;
    private DispatcherTimer? _letterTimer;

    public event Action<AppNotification>? NotificationActionRequested;
    public event Action<AppNotification, NotificationAction>? NotificationAdditionalActionRequested;
    public event Action<AppNotification>? NotificationReadRequested;
    public event Action<AppNotification, int, Rect>? NotificationLetterRequested;
    public event Action? MarkAllReadRequested;
    public event Action? DeleteAllRequested;
    public event Action? CloseRequested;

    public NotificationCenter()
    {
        Width = ClosedWidth;
        Height = 280;
        Focusable = false;
        ClipToBounds = false;
        Content = _root;

        _stage = new Border
        {
            Width = ClosedWidth,
            Height = 280,
            Background = AirMailArt.PaperBrush,
            BorderBrush = AirMailArt.HairlineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 8,
                Direction = 270,
                Opacity = .34,
                Color = Color.FromRgb(0x3A, 0x30, 0x20),
            },
            Tag = "notification-stage",
        };
        _root.Children.Add(_stage);
        _surface = new Canvas { Background = Brushes.Transparent, Margin = new Thickness(-1) };
        var stageContent = new Grid();
        _stage.Child = stageContent;

        var stageStripe = new Rectangle
        {
            Height = 5,
            VerticalAlignment = VerticalAlignment.Bottom,
            Fill = AirMailArt.StripeBrush,
            Tag = "notification-stage-stripe",
            Margin = new Thickness(-1),
        };
        stageContent.Children.Add(stageStripe);
        stageContent.Children.Add(_surface);

        _topBar = BuildTopBar(out _summary);
        _surface.Children.Add(_topBar);

        _tabs = new Grid { Height = 36 };
        _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _allButton = FilterButton("全部", true);
        _unreadButton = FilterButton("未读", false);
        _allButton.Click += (_, _) => SetFilter(false);
        _unreadButton.Click += (_, _) => SetFilter(true);
        _tabs.Children.Add(_allButton);
        Grid.SetColumn(_unreadButton, 1);
        _tabs.Children.Add(_unreadButton);
        _markAllButton = new Button
        {
            Content = "全部已读",
            Height = 28,
            Padding = new Thickness(6, 0, 6, 0),
            BorderThickness = new Thickness(0),
            FontFamily = AirMailArt.SansFont,
            FontSize = 10.5,
            Foreground = AirMailArt.TodoBrush,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Focusable = false,
            Tag = "notification-mark-all",
        };
        _markAllButton.Click += (_, e) =>
        {
            e.Handled = true;
            MarkAllReadRequested?.Invoke();
        };
        Grid.SetColumn(_markAllButton, 3);
        _tabs.Children.Add(_markAllButton);
        _deleteAllButton = new Button
        {
            Content = "删除全部",
            Height = 28,
            Padding = new Thickness(6, 0, 6, 0),
            Margin = new Thickness(4, 0, 0, 0),
            BorderThickness = new Thickness(0),
            FontFamily = AirMailArt.SansFont,
            FontSize = 10.5,
            Foreground = AirMailArt.Brush("#A32B2B"),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Focusable = false,
            Tag = "notification-delete-all",
        };
        _deleteAllButton.Click += (_, e) =>
        {
            e.Handled = true;
            DeleteAllRequested?.Invoke();
        };
        Grid.SetColumn(_deleteAllButton, 4);
        _tabs.Children.Add(_deleteAllButton);

        _stackCanvas = new Canvas
        {
            Width = NotificationEnvelope.CardWidth,
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _empty = new TextBlock
        {
            FontFamily = AirMailArt.SansFont,
            FontSize = 12,
            Foreground = AirMailArt.MutedBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = NotificationEnvelope.CardWidth,
            Height = 80,
            Visibility = Visibility.Collapsed,
            Tag = "notification-empty",
        };
        _stackCanvas.Children.Add(_empty);
        _scroll = new ScrollViewer
        {
            Content = _stackCanvas,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Tag = "notification-stack",
        };
        var pigeon = new Canvas { Width = NotificationEnvelope.CardWidth };
        pigeon.Children.Add(_tabs);
        pigeon.Children.Add(_scroll);
        Canvas.SetTop(_scroll, 44);
        Panel.SetZIndex(pigeon, 60);
        _surface.Children.Add(pigeon);

        _noise = new Rectangle
        {
            Fill = ArtBrushes.Noise(.04),
            IsHitTestVisible = false,
            Tag = "notification-noise",
        };
        Panel.SetZIndex(_noise, 9000);
        _root.Children.Add(_noise);

        PreviewKeyDown += HandleCenterKeyDown;
        Loaded += (_, _) => ApplyLayout();
        Unloaded += (_, _) => CancelHover();
        ApplyLayout();
    }

    public void FitToWorkArea() => UpdateSize();

    public void Refresh(IReadOnlyList<AppNotification> notifications)
    {
        CancelHover();
        _letterTimer?.Stop();
        _letterTimer = null;
        _openCard = null;
        _gapHoverIndex = -1;
        _notifications = notifications;
        foreach (var card in _cards) card.StopAnimations();
        _cards.Clear();
        _stackCanvas.Children.Clear();
        _stackCanvas.Children.Add(_empty);
        Canvas.SetTop(_empty, 40);
        _hoverIndex = -1;
        UpdateCounts();

        var visible = notifications
            .Where(item => !_unreadOnly || !item.IsRead)
            .OrderByDescending(item => item.OccurredAt)
            .ToList();
        _empty.Text = _unreadOnly ? "没有未读通知" : "近 7 天暂无通知";
        _empty.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (visible.Count == 0)
        {
            _stackCanvas.Height = 120;
            UpdateSize();
            ApplyLayout();
            _scroll.ScrollToTop();
            return;
        }

        for (var index = 0; index < visible.Count; index++)
        {
            var notification = visible[index];
            var card = new NotificationEnvelope
            {
                IsLastInStack = index == visible.Count - 1,
                Sequence = index + 1,
            };
            card.SetNotification(notification, showCloseButton: false);
            card.SetExpanded(false);
            card.MouseEnter += (_, _) => ScheduleHover(_cards.IndexOf(card));
            card.MouseLeave += (_, _) =>
            {
                var index = _cards.IndexOf(card);
                if (_hoverCandidate == index) CancelHover();
                if (_hoverIndex != index) return;
                if (_openCard is null && index + 1 < _cards.Count)
                {
                    var pointer = Mouse.GetPosition(_stackCanvas);
                    var bottom = Canvas.GetTop(card) + card.ActualHeight;
                    var nextTop = Canvas.GetTop(_cards[index + 1]);
                    if (pointer.Y >= bottom && pointer.Y <= nextTop) _gapHoverIndex = index + 1;
                }
                _hoverIndex = -1;
                LayoutCards(true);
            };
            card.Activated += RequestLetter;
            card.ActionRequested += item => NotificationActionRequested?.Invoke(item);
            card.AdditionalActionRequested += (item, action) =>
                NotificationAdditionalActionRequested?.Invoke(item, action);
            _cards.Add(card);
            _stackCanvas.Children.Add(card);
        }
        LayoutCards(false);
        UpdateSize();
        ApplyLayout();
        _scroll.ScrollToTop();
    }

    public void UpdateReadStates(IReadOnlyList<AppNotification> notifications)
    {
        _notifications = notifications;
        UpdateCounts();
        if (_unreadOnly && _cards.Any(card => notifications.FirstOrDefault(item => item.Id == card.Notification.Id)?.IsRead == true))
        {
            Refresh(notifications);
            return;
        }
        foreach (var card in _cards)
        {
            var updated = notifications.FirstOrDefault(item => item.Id == card.Notification.Id);
            if (updated is not null) card.UpdateNotification(updated);
        }
    }

    private void SetFilter(bool unreadOnly)
    {
        if (_unreadOnly == unreadOnly) return;
        _unreadOnly = unreadOnly;
        Refresh(_notifications);
        _scroll.ScrollToTop();
    }

    private void ScheduleHover(int index)
    {
        if (index < 0 || _openCard is not null) return;
        _gapHoverIndex = -1;
        CancelHover();
        _hoverCandidate = index;
        if (NotificationEnvelope.ReducedMotion)
        {
            _hoverIndex = index;
            _hoverCandidate = -1;
            LayoutCards(true);
            return;
        }
        _hoverTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = PaperMotion.Scale(TimeSpan.FromMilliseconds(160)),
        };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer?.Stop();
            _hoverTimer = null;
            if (_hoverCandidate != index) return;
            _hoverCandidate = -1;
            _hoverIndex = index;
            LayoutCards(true);
        };
        _hoverTimer.Start();
    }

    private void CancelHover()
    {
        _hoverTimer?.Stop();
        _hoverTimer = null;
        _hoverSettleTimer?.Stop();
        _hoverSettleTimer = null;
        _hoverCandidate = -1;
        StopSettleWatch();
    }

    private void UpdateCounts()
    {
        var unread = _notifications.Count(item => !item.IsRead);
        _summary.Text = $"近 7 天 · 仅本机 · {unread} 条未读";
        _allButton.Content = $"全部 {_notifications.Count}";
        _unreadButton.Content = $"未读 {unread}";
        _markAllButton.IsEnabled = unread > 0;
        _deleteAllButton.IsEnabled = _notifications.Count > 0;
        PaintFilter();
    }

    private void LayoutCards(bool animate)
    {
        if (_cards.Count == 0)
        {
            _stackCanvas.Height = 1;
            return;
        }
        var y = 0.0;
        var moveDuration = PaperMotion.Scale(TimeSpan.FromMilliseconds(380));
        for (var index = 0; index < _cards.Count; index++)
        {
            var card = _cards[index];
            var active = ReferenceEquals(card, _openCard) || (_openCard is null && index == _hoverIndex);
            card.SetExpanded(active);
            Panel.SetZIndex(card, index + 1);
            if (animate && !NotificationEnvelope.ReducedMotion)
                NotificationEnvelope.AnimateDouble(card, Canvas.TopProperty, y, moveDuration, CubicBezierEase.Paper);
            else
                card.SetValue(Canvas.TopProperty, y);
            y += active
                ? NotificationEnvelope.ExpandedHeight + (index < _cards.Count - 1 ? ExpandedGap : 0)
                : NotificationEnvelope.StackEar;
        }
        _stackCanvas.Height = Math.Max(1, y + (_cards[^1].IsExpanded ? 0 : NotificationEnvelope.CollapsedHeight - NotificationEnvelope.StackEar));
        if (animate && _hoverIndex < 0)
        {
            ScheduleHoverCheck();
            StartSettleWatch(moveDuration);
        }
        else
        {
            StopSettleWatch();
        }
    }

    /// <summary>卡片收起动画期间盯住鼠标：信封上移经过光标时立即展开它并打断上移，
    /// 避免动画结束才按当时坐标判定（那时鼠标可能已落到更下面的信封上）。</summary>
    private void StartSettleWatch(TimeSpan duration)
    {
        _settleDeadline = Environment.TickCount64 + (long)duration.TotalMilliseconds;
        if (_settleWatch is null)
        {
            _settleWatch = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(16),
            };
            _settleWatch.Tick += (_, _) => OnSettleWatchTick();
        }
        _settleWatch.Start();
    }

    private void StopSettleWatch()
    {
        _settleWatch?.Stop();
        _settleDeadline = 0;
    }

    private void OnSettleWatchTick()
    {
        if (_settleDeadline == 0 || Environment.TickCount64 > _settleDeadline || _openCard is not null)
        {
            StopSettleWatch();
            return;
        }
        if (_hoverIndex >= 0 || _hoverCandidate >= 0)
        {
            StopSettleWatch();
            return;
        }
        if (!IsMouseOver) return;
        var index = HitCardIndex(CardBounds(), Mouse.GetPosition(_stackCanvas));
        if (index < 0) return;
        CancelHover();
        StopSettleWatch();
        _hoverIndex = index;
        LayoutCards(true);
    }

    private (double Top, double Height)[] CardBounds()
    {
        var bounds = new (double, double)[_cards.Count];
        for (var index = 0; index < _cards.Count; index++)
            bounds[index] = (Canvas.GetTop(_cards[index]), _cards[index].ActualHeight);
        return bounds;
    }

    public static int HitCardIndex(IReadOnlyList<(double Top, double Height)> bounds, Point point)
    {
        if (point.X < 0 || point.X > NotificationEnvelope.CardWidth) return -1;
        for (var index = bounds.Count - 1; index >= 0; index--)
        {
            var (top, height) = bounds[index];
            if (point.Y >= top && point.Y <= top + height) return index;
        }
        return -1;
    }

    private void ScheduleHoverCheck()
    {
        _hoverSettleTimer?.Stop();
        if (NotificationEnvelope.ReducedMotion)
        {
            Dispatcher.BeginInvoke(ActivateCardUnderMouse, DispatcherPriority.Loaded);
            return;
        }
        _hoverSettleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = PaperMotion.Scale(TimeSpan.FromMilliseconds(380)) + TimeSpan.FromMilliseconds(50),
        };
        _hoverSettleTimer.Tick += (_, _) =>
        {
            _hoverSettleTimer?.Stop();
            _hoverSettleTimer = null;
            ActivateCardUnderMouse();
        };
        _hoverSettleTimer.Start();
    }

    private void ActivateCardUnderMouse()
    {
        if (_openCard is not null) return;
        if (_gapHoverIndex >= 0)
        {
            var next = _gapHoverIndex;
            _gapHoverIndex = -1;
            ScheduleHover(next);
            return;
        }
        var position = Mouse.GetPosition(this);
        if (!new Rect(0, 0, ActualWidth, ActualHeight).Contains(position)) return;
        ActivateCardAt(Mouse.GetPosition(_stackCanvas));
    }

    private void ActivateCardAt(Point point)
    {
        if (_openCard is not null) return;
        var index = HitCardIndex(CardBounds(), point);
        if (index >= 0 && _hoverIndex != index) ScheduleHover(index);
    }

    private void RequestLetter(AppNotification notification)
    {
        if (_openCard is not null) return;
        var card = _cards.FirstOrDefault(item => item.Notification.Id == notification.Id);
        if (card is null) return;
        CancelHover();
        _openCard = card;
        card.SetOpened(true);
        LayoutCards(true);
        var origin = PresentationSource.FromVisual(card) is null
            ? new Point(0, 0)
            : card.PointToScreen(new Point(0, 0));
        var letterBounds = new Rect(origin.X, origin.Y, card.ActualWidth, NotificationEnvelope.ExpandedHeight);
        _letterTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.Zero,
        };
        _letterTimer.Tick += (_, _) =>
        {
            _letterTimer?.Stop();
            _letterTimer = null;
            if (!ReferenceEquals(_openCard, card)) return;
            NotificationReadRequested?.Invoke(notification);
            NotificationLetterRequested?.Invoke(notification, card.Sequence, letterBounds);
        };
        _letterTimer.Start();
    }

    public void LetterClosed()
    {
        _letterTimer?.Stop();
        _letterTimer = null;
        if (_openCard is { } card) card.SetOpened(false);
        _openCard = null;
        _gapHoverIndex = -1;
        LayoutCards(false);
    }

    public void ResetLetter()
    {
        _letterTimer?.Stop();
        _letterTimer = null;
        if (_openCard is { } card) card.SetOpened(false);
        _openCard = null;
        _gapHoverIndex = -1;
        _hoverIndex = -1;
        LayoutCards(false);
        UpdateSize();
        ApplyLayout();
    }

    private void UpdateSize()
    {
        var work = SystemParameters.WorkArea;
        var width = Math.Min(ClosedWidth, Math.Max(320, work.Width - 32));
        var contentHeight = ListTop + _stackCanvas.Height + 20;
        Width = width;
        Height = Math.Min(Math.Max(220, work.Height - 64), Math.Max(240, contentHeight));
        UpdateLayout();
    }

    private void ApplyLayout()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : Height;
        _stage.Width = width;
        _stage.Height = height;
        _surface.Width = width;
        _surface.Height = height;
        _root.Width = width;
        _root.Height = height;
        _noise.Width = width;
        _noise.Height = height;

        SetPosition(_topBar, 24, 14, width - 48, 42);
        SetPosition(_tabs, 0, 0, NotificationEnvelope.CardWidth, 36);
        var pigeon = (FrameworkElement)_tabs.Parent;
        SetPosition(pigeon, 24, 64, NotificationEnvelope.CardWidth, Math.Max(120, height - 76));
        _scroll.Width = NotificationEnvelope.CardWidth;
        _scroll.Height = Math.Max(120, pigeon.Height - 52);
    }

    private void HandleCenterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CloseRequested?.Invoke();
    }

    private Grid BuildTopBar(out TextBlock summary)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = "通知中心",
            FontFamily = AirMailArt.SansFont,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = AirMailArt.InkBrush,
        });
        summary = new TextBlock
        {
            FontFamily = AirMailArt.SansFont,
            FontSize = 9.5,
            Foreground = AirMailArt.MutedBrush,
            Margin = new Thickness(0, 3, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "notification-summary-count",
        };
        titles.Children.Add(summary);
        grid.Children.Add(titles);
        var close = AirMailArt.CreateCloseButton();
        close.Width = 28;
        close.Height = 28;
        close.VerticalAlignment = VerticalAlignment.Center;
        close.Click += (_, e) =>
        {
            e.Handled = true;
            CloseRequested?.Invoke();
        };
        Grid.SetColumn(close, 1);
        grid.Children.Add(close);
        return grid;
    }

    private static Button FilterButton(string text, bool selected)
    {
        var button = new Button
        {
            Content = text,
            Height = 30,
            Padding = new Thickness(13, 7, 13, 7),
            Margin = new Thickness(0, 0, 8, 0),
            BorderThickness = new Thickness(1),
            FontFamily = AirMailArt.SansFont,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Cursor = Cursors.Hand,
            Focusable = false,
            Tag = "notification-filter",
        };
        var template = new ControlTemplate(typeof(Button));
        template.VisualTree = new FrameworkElementFactory(typeof(Border));
        var border = template.VisualTree;
        border.Name = "Chrome";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.PaddingProperty, new Thickness(13, 7, 13, 7));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, AirMailArt.PostmarkBrush));
        hover.Setters.Add(new Setter(Control.ForegroundProperty, AirMailArt.InkBrush));
        template.Triggers.Add(hover);
        button.Template = template;
        Paint(button, selected);
        return button;
    }

    private static void Paint(Button button, bool selected)
    {
        button.Background = selected ? AirMailArt.StampGreenBrush : Brushes.Transparent;
        button.Foreground = selected ? AirMailArt.Brush("#F2EBD8") : AirMailArt.MutedBrush;
        button.BorderBrush = selected ? AirMailArt.StampGreenBrush : AirMailArt.HairlineBrush;
    }

    private void PaintFilter()
    {
        Paint(_allButton, !_unreadOnly);
        Paint(_unreadButton, _unreadOnly);
    }

    private static void SetPosition(FrameworkElement element, double left, double top, double width, double height)
    {
        element.Width = width;
        element.Height = height;
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
    }

}

internal sealed class NotificationLetter : Border
{
    private readonly TextBlock _key;
    private readonly Border _badge;
    private readonly TextBlock _title;
    private readonly TextBlock _sub;
    private readonly TextBlock _registered;
    private readonly TextBlock _body;
    private readonly TextBlock _dueLabel;
    private readonly TextBlock _dueValue;
    private readonly TextBlock _dueDate;
    private readonly TextBlock _serial;
    private readonly Canvas _barcode;
    private readonly WrapPanel _buttons;
    private readonly Button _primary;
    private readonly Button _secondary;
    private readonly Button _close;
    private readonly Border _dueCard;
    private FrameworkElement _stamp;
    private readonly Rectangle _topRule;
    private AppNotification _notification = null!;

    public event Action<AppNotification>? PrimaryActionRequested;
    public event Action<AppNotification, NotificationAction>? AdditionalActionRequested;
    public event Action? CloseRequested;

    public NotificationLetter()
    {
        BorderBrush = AirMailArt.HairlineBrush;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(2);
        Background = AirMailArt.Brush("#EEF1E7");
        Tag = "notification-letter";
        ClipToBounds = true;

        var root = new Grid();
        Child = root;
        _topRule = new Rectangle { Height = 2, VerticalAlignment = VerticalAlignment.Top, Opacity = .5 };
        root.Children.Add(_topRule);
        var stripe = new Rectangle { Height = 8, VerticalAlignment = VerticalAlignment.Bottom, Fill = AirMailArt.StripeBrush };
        root.Children.Add(stripe);
        var content = new Grid { Margin = new Thickness(40, 34, 40, 42) };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(content);

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        var keys = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        _key = new TextBlock { FontFamily = AirMailArt.MonoFont, FontSize = 11, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
        keys.Children.Add(_key);
        _badge = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(12, 0, 0, 0),
        };
        _badge.Child = new TextBlock { FontFamily = AirMailArt.MonoFont, FontSize = 9, VerticalAlignment = VerticalAlignment.Center };
        keys.Children.Add(_badge);
        left.Children.Add(keys);
        _title = new TextBlock
        {
            FontFamily = AirMailArt.SerifFont,
            FontSize = 32,
            FontWeight = FontWeights.Bold,
            LineHeight = 39.68,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = AirMailArt.InkBrush,
        };
        left.Children.Add(_title);
        _sub = new TextBlock
        {
            FontFamily = AirMailArt.MonoFont,
            FontSize = 12,
            LineHeight = 20.4,
            TextWrapping = TextWrapping.Wrap,
            Foreground = AirMailArt.MutedBrush,
        };
        left.Children.Add(_sub);
        header.Children.Add(left);
        _stamp = AirMailArt.CreateStamp(72, 96, Background);
        _stamp.Margin = new Thickness(22, 0, 0, 0);
        _stamp.RenderTransformOrigin = new Point(.5, .5);
        _stamp.RenderTransform = new RotateTransform(-3);
        Grid.SetColumn(_stamp, 1);
        header.Children.Add(_stamp);
        content.Children.Add(header);

        var perforation = new Grid { Height = 14, Margin = new Thickness(0, 26, 0, 24) };
        var dots = new Rectangle { Height = 3, Fill = AirMailArt.PerforationBrush, VerticalAlignment = VerticalAlignment.Center };
        perforation.Children.Add(dots);
        _registered = new TextBlock
        {
            FontFamily = AirMailArt.MonoFont,
            FontSize = 10,
            Foreground = AirMailArt.PostmarkBrush,
            Opacity = .8,
            Background = Background,
            Padding = new Thickness(12, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        perforation.Children.Add(_registered);
        Grid.SetRow(perforation, 1);
        content.Children.Add(perforation);

        _body = new TextBlock
        {
            FontFamily = AirMailArt.SansFont,
            FontSize = 14,
            LineHeight = 25.9,
            Foreground = AirMailArt.Brush("#33302B"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
        };
        Grid.SetRow(_body, 2);
        content.Children.Add(_body);

        _dueCard = new Border
        {
            BorderBrush = AirMailArt.HairlineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(Color.FromArgb(0x9E, 0xFC, 0xFA, 0xF2)),
            Padding = new Thickness(20, 18, 20, 18),
            Margin = new Thickness(0, 26, 0, 0),
        };
        var dueGrid = new Grid();
        dueGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dueGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var dueLeft = new StackPanel();
        _dueLabel = new TextBlock { FontFamily = AirMailArt.MonoFont, FontSize = 10, Foreground = AirMailArt.MutedBrush, Margin = new Thickness(0, 0, 0, 8) };
        dueLeft.Children.Add(_dueLabel);
        _dueValue = new TextBlock { FontFamily = AirMailArt.MonoFont, FontSize = 32, FontWeight = FontWeights.Bold, Foreground = AirMailArt.InkBrush };
        dueLeft.Children.Add(_dueValue);
        _dueDate = new TextBlock { FontFamily = AirMailArt.MonoFont, FontSize = 11, Foreground = AirMailArt.MutedBrush, Margin = new Thickness(0, 8, 0, 0) };
        dueLeft.Children.Add(_dueDate);
        dueGrid.Children.Add(dueLeft);
        var dial = AirMailArt.CreateDial(62, AirMailArt.PostmarkBrush);
        dial.Opacity = .32;
        dial.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(dial, 1);
        dueGrid.Children.Add(dial);
        _dueCard.Child = dueGrid;
        Grid.SetRow(_dueCard, 3);
        content.Children.Add(_dueCard);

        var footer = new Grid { Margin = new Thickness(0, 26, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom };
        _primary = AirMailArt.CreateButton("", null, AirMailArt.ButtonStyle.Stamp, AirMailArt.TodoBrush, false);
        _primary.Tag = "letter-action";
        _primary.Click += (_, e) =>
        {
            e.Handled = true;
            AirMailArt.Punch(_primary);
            if (_notification.Action is null && _notification.Kind == NotificationKind.SoftwareError)
                AdditionalActionRequested?.Invoke(_notification, new NotificationAction("查看日志", NotificationActionKind.OpenLogs));
            else
                PrimaryActionRequested?.Invoke(_notification);
            CloseRequested?.Invoke();
        };
        _secondary = AirMailArt.CreateButton("", null, AirMailArt.ButtonStyle.Outline, AirMailArt.PostmarkBrush, true);
        _secondary.Tag = "letter-secondary-action";
        _secondary.Click += (_, e) =>
        {
            e.Handled = true;
            AdditionalActionRequested?.Invoke(_notification, BuildAdditionalAction(_notification));
        };
        _close = AirMailArt.CreateButton("关闭", "ESC", AirMailArt.ButtonStyle.Ghost, AirMailArt.PostmarkBrush, false);
        _close.Tag = "letter-close";
        _close.Click += (_, e) =>
        {
            e.Handled = true;
            CloseRequested?.Invoke();
        };
        _buttons.Children.Add(_primary);
        _buttons.Children.Add(_secondary);
        _buttons.Children.Add(_close);
        footer.Children.Add(_buttons);
        var code = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Opacity = .72 };
        _barcode = AirMailArt.CreateBarcode(120, 26, 9001);
        code.Children.Add(_barcode);
        _serial = new TextBlock
        {
            FontFamily = AirMailArt.MonoFont,
            FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0),
        };
        code.Children.Add(_serial);
        Grid.SetColumn(code, 1);
        footer.Children.Add(code);
        Grid.SetRow(footer, 4);
        content.Children.Add(footer);
    }

    public void SetNotification(AppNotification notification, NotificationTheme theme, int sequence)
    {
        _notification = notification;
        Background = theme.TintBrush;
        if (_stamp.Parent is Grid header)
        {
            header.Children.Remove(_stamp);
            _stamp = AirMailArt.CreateStamp(72, 96, Background);
            _stamp.Margin = new Thickness(22, 0, 0, 0);
            _stamp.RenderTransformOrigin = new Point(.5, .5);
            _stamp.RenderTransform = new RotateTransform(-3);
            Grid.SetColumn(_stamp, 1);
            header.Children.Add(_stamp);
        }
        _registered.Background = Background;
        _topRule.Fill = theme.AccentBrush;
        _key.Text = $"{theme.Code} / {sequence:00}";
        _key.Foreground = theme.AccentBrush;
        _badge.BorderBrush = theme.AccentBrush;
        ((TextBlock)_badge.Child).Text = notification.TypeLabel;
        ((TextBlock)_badge.Child).Foreground = theme.AccentBrush;
        _title.Text = notification.Title;
        _sub.Text = NotificationEnvelope.BuildMeta(notification);
        _registered.Text = $"REGISTERED · {notification.OccurredAt:yyyy-MM-dd} · {sequence:0000}";
        _body.Inlines.Clear();
        _body.Inlines.Add(notification.Message);
        _body.Inlines.Add(new System.Windows.Documents.LineBreak());
        _body.Inlines.Add(new System.Windows.Documents.LineBreak());
        _body.Inlines.Add(SupportingCopy(notification.Kind));

        var due = DueCopy(notification);
        _dueLabel.Text = due.Label;
        _dueValue.Text = due.Value;
        _dueDate.Text = due.Date;
        _serial.Text = $"N-{sequence:0000}";
        _barcode.Children.Clear();
        var bars = AirMailArt.CreateBarcode(120, 26, 9001 + sequence * 37);
        foreach (var child in bars.Children.OfType<UIElement>().ToArray())
        {
            bars.Children.Remove(child);
            _barcode.Children.Add(child);
        }

        _primary.Visibility = Visibility.Collapsed;
        _secondary.Visibility = Visibility.Collapsed;
        if (notification.Action is { } action)
        {
            AirMailArt.ConfigureButton(_primary, action.Label, ActionKey(action.Kind), AirMailArt.ButtonStyle.Stamp, theme.AccentBrush, false);
            _primary.Visibility = Visibility.Visible;
        }
        else if (notification.Kind == NotificationKind.SoftwareError)
        {
            AirMailArt.ConfigureButton(_primary, "查看日志", "LOG", AirMailArt.ButtonStyle.Stamp, theme.AccentBrush, false);
            _primary.Visibility = Visibility.Visible;
        }
        if (notification.TaskId is not null && notification.Kind is NotificationKind.TodoDue or NotificationKind.Overdue)
        {
            AirMailArt.ConfigureButton(_secondary, notification.Kind == NotificationKind.Overdue ? "延期到明天" : "延期 15 分钟", null,
                AirMailArt.ButtonStyle.Outline, AirMailArt.PostmarkBrush, true);
            _secondary.Visibility = Visibility.Visible;
        }
        else if (notification.Kind is NotificationKind.SoftwareError or NotificationKind.ReminderScan)
        {
            AirMailArt.ConfigureButton(_secondary, "查看日志", "LOG", AirMailArt.ButtonStyle.Outline, AirMailArt.PostmarkBrush, false);
            _secondary.Visibility = Visibility.Visible;
        }
        AirMailArt.ConfigureButton(_close, notification.Kind == NotificationKind.Milestone ? "知道了" : "关闭",
            notification.Kind == NotificationKind.Milestone ? "OK" : "ESC", AirMailArt.ButtonStyle.Ghost, AirMailArt.PostmarkBrush, false);
    }

    private static NotificationAction BuildAdditionalAction(AppNotification notification) =>
        notification.TaskId is not null && notification.Kind is NotificationKind.TodoDue or NotificationKind.Overdue
            ? new NotificationAction(notification.Kind == NotificationKind.Overdue ? "延期到明天" : "延期 15 分钟",
                NotificationActionKind.SnoozeTask, notification.Kind == NotificationKind.Overdue ? "1440" : "15")
            : new NotificationAction("查看日志", NotificationActionKind.OpenLogs);

    private static string ActionKey(NotificationActionKind kind) => kind switch
    {
        NotificationActionKind.CompleteTask => "DONE",
        NotificationActionKind.OpenTask => "OPEN",
        NotificationActionKind.OpenAiSettings => "SETTINGS",
        NotificationActionKind.RescanReminders => "RETRY",
        _ => "",
    };

    private static (string Label, string Value, string Date) DueCopy(AppNotification notification)
    {
        var date = $"{notification.OccurredAt:yyyy-MM-dd} 周{NotificationEnvelope.Weekday(notification.OccurredAt)}";
        return notification.Kind switch
        {
            NotificationKind.TodoDue or NotificationKind.Overdue => ("截止时间 / DUE", notification.OccurredAt.ToString("HH:mm"), date),
            NotificationKind.SoftwareError => ("上报时间 / REPORTED", notification.OccurredAt.ToString("HH:mm"), date),
            NotificationKind.AiConfiguration => ("发生时间 / REPORTED", notification.OccurredAt.ToString("HH:mm"), date),
            NotificationKind.ReminderScan => ("扫描时间 / REPORTED", notification.OccurredAt.ToString("HH:mm"), date),
            NotificationKind.Milestone => ("统计时间 / REPORTED", notification.OccurredAt.ToString("HH:mm"), date),
            _ => ("通知时间 / REPORTED", notification.OccurredAt.ToString("HH:mm"), date),
        };
    }

    private static string SupportingCopy(NotificationKind kind) => kind switch
    {
        NotificationKind.TodoDue => "这封提醒只保存在本机。打开信纸后可在下方操作栏完成或延期代办。",
        NotificationKind.Overdue => "完成后通知会留在近 7 天记录中；再次打开仍可查看当时的截止信息。",
        NotificationKind.SoftwareError => "本地通知不会上传云端。若问题持续，请打开运行日志后反馈。",
        NotificationKind.AiConfiguration => "可打开模型设置检查厂商、模型与凭据配置；本地任务数据不会受到影响。",
        NotificationKind.ReminderScan => "可重新扫描提醒，或打开运行日志查看本次扫描异常。",
        NotificationKind.Milestone => "继续保持节奏，下一封里程碑会在本地记录中送达。",
        _ => "该通知仅保存在本机。",
    };
}
