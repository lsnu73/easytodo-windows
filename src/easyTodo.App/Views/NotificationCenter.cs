using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;

namespace easyTodo.App.Views;

public sealed class NotificationCenter : UserControl
{
    private enum CenterState
    {
        Idle,
        Busy,
        Open,
    }

    private readonly Canvas _root = new();
    private readonly Border _stage;
    private readonly Canvas _surface;
    private readonly Grid _topBar;
    private readonly TextBlock _summary;
    private readonly Rectangle _rule;
    private readonly Canvas _rail;
    private readonly TextBlock _railStats;
    private readonly TextBlock _railDate;
    private readonly Grid _tabs;
    private readonly Button _allButton;
    private readonly Button _unreadButton;
    private readonly TextBlock _hoverHint;
    private readonly ScrollViewer _scroll;
    private readonly Canvas _stackCanvas;
    private readonly TextBlock _empty;
    private readonly Grid _footer;
    private readonly Button _markAllButton;
    private readonly Canvas _letterHost;
    private readonly Border _letterShadow;
    private readonly NotificationLetter _letter;
    private readonly Rectangle _noise;
    private readonly List<NotificationEnvelope> _cards = [];
    private readonly TimeProvider _clock;
    private IReadOnlyList<AppNotification> _notifications = [];
    private bool _unreadOnly;
    private int _todayTaskCount;
    private int _hoverIndex = -1;
    private int _openIndex = -1;
    private CenterState _state = CenterState.Idle;
    private DispatcherTimer? _extractionTimer;
    private DispatcherTimer? _settleTimer;
    private Storyboard? _storyboard;
    private int _generation;
    private ExtractionGeometry? _saved;

    public event Action<AppNotification>? NotificationActionRequested;
    public event Action<AppNotification, NotificationAction>? NotificationAdditionalActionRequested;
    public event Action<AppNotification>? NotificationReadRequested;
    public event Action? MarkAllReadRequested;
    public event Action? CloseRequested;

    public NotificationCenter(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        Width = 1220;
        Height = 720;
        Focusable = false;
        ClipToBounds = false;
        Content = _root;

        _stage = new Border
        {
            Width = 1180,
            Height = 720,
            Background = AirMailArt.PaperBrush,
            BorderBrush = AirMailArt.HairlineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Effect = new DropShadowEffect
            {
                BlurRadius = 60,
                ShadowDepth = 24,
                Direction = 270,
                Opacity = .28,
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
            Height = 8,
            VerticalAlignment = VerticalAlignment.Bottom,
            Fill = AirMailArt.StripeBrush,
            Tag = "notification-stage-stripe",
            Margin = new Thickness(-1),
        };
        stageContent.Children.Add(stageStripe);
        stageContent.Children.Add(_surface);

        _topBar = BuildTopBar(out _summary);
        _surface.Children.Add(_topBar);
        _rule = new Rectangle { Height = 1, Fill = AirMailArt.HairlineBrush };
        _surface.Children.Add(_rule);
        _rail = BuildRail(out _railStats, out _railDate);
        _surface.Children.Add(_rail);

        _tabs = new Grid { Height = 36 };
        _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _allButton = FilterButton("全部", true);
        _unreadButton = FilterButton("未读", false);
        _allButton.Click += (_, _) => SetFilter(false);
        _unreadButton.Click += (_, _) => SetFilter(true);
        _tabs.Children.Add(_allButton);
        Grid.SetColumn(_unreadButton, 1);
        _tabs.Children.Add(_unreadButton);
        _hoverHint = new TextBlock
        {
            Text = "HOVER / CLICK",
            FontFamily = AirMailArt.MonoFont,
            FontSize = 11,
            Foreground = AirMailArt.MutedBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_hoverHint, 2);
        _tabs.Children.Add(_hoverHint);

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
        };
        _stackCanvas.Children.Add(_empty);
        _scroll = new ScrollViewer
        {
            Content = _stackCanvas,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Tag = "notification-stack",
        };
        var pigeon = new Canvas { Width = NotificationEnvelope.CardWidth };
        pigeon.Children.Add(_tabs);
        pigeon.Children.Add(_scroll);
        Canvas.SetTop(_scroll, 56);
        Panel.SetZIndex(pigeon, 60);
        _surface.Children.Add(pigeon);

        _footer = BuildFooter(out _markAllButton);
        _surface.Children.Add(_footer);

        _letterHost = new Canvas { Background = Brushes.Transparent, IsHitTestVisible = false };
        Panel.SetZIndex(_letterHost, 50);
        _surface.Children.Add(_letterHost);
        _letterShadow = new Border
        {
            Background = AirMailArt.TodoBrush,
            BorderThickness = new Thickness(0),
            Opacity = 0,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                BlurRadius = 64,
                ShadowDepth = 32,
                Direction = 270,
                Opacity = .22,
                Color = Color.FromRgb(0x2D, 0x26, 0x1A),
            },
            Tag = "notification-letter-shadow",
        };
        _letterHost.Children.Add(_letterShadow);
        _letter = new NotificationLetter { Visibility = Visibility.Hidden, IsHitTestVisible = false };
        _letter.PrimaryActionRequested += notification => NotificationActionRequested?.Invoke(notification);
        _letter.AdditionalActionRequested += (notification, action) =>
            NotificationAdditionalActionRequested?.Invoke(notification, action);
        _letter.CloseRequested += () => CloseLetter(false);
        _letterHost.Children.Add(_letter);

        _noise = new Rectangle
        {
            Fill = ArtBrushes.Noise(.055),
            IsHitTestVisible = false,
            Tag = "notification-noise",
        };
        Panel.SetZIndex(_noise, 9000);
        _root.Children.Add(_noise);

        PreviewKeyDown += HandleCenterKeyDown;
        PreviewMouseLeftButtonDown += OnBlankClick;
        SizeChanged += (_, _) =>
        {
            CloseLetter(true);
            ApplyLayout();
        };
        Loaded += (_, _) => ApplyLayout();
        ApplyLayout();
    }

    public void FitToWorkArea()
    {
        var work = SystemParameters.WorkArea;
        Width = work.Width >= 1212 ? 1220 : Math.Max(320, work.Width - 32);
        Height = Math.Clamp(work.Height - 64, 620, 720);
    }

    public void SetTodayTaskCount(int count)
    {
        _todayTaskCount = count;
        UpdateCounts();
    }

    public void Refresh(IReadOnlyList<AppNotification> notifications)
    {
        CloseLetter(true);
        _notifications = notifications;
        foreach (var card in _cards) card.StopAnimations();
        _cards.Clear();
        _stackCanvas.Children.Clear();
        _stackCanvas.Children.Add(_empty);
        Canvas.SetTop(_empty, 40);
        _hoverIndex = -1;
        _openIndex = -1;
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
            card.MouseEnter += (_, _) =>
            {
                if (_state != CenterState.Idle) return;
                _hoverIndex = _cards.IndexOf(card);
                LayoutCards(true);
            };
            card.MouseLeave += (_, _) =>
            {
                if (_hoverIndex != _cards.IndexOf(card)) return;
                _hoverIndex = -1;
                LayoutCards(true);
            };
            card.Activated += OpenLetter;
            card.ActionRequested += item => NotificationActionRequested?.Invoke(item);
            card.AdditionalActionRequested += (item, action) =>
                NotificationAdditionalActionRequested?.Invoke(item, action);
            card.CloseRequested += _ => CloseLetter(false);
            _cards.Add(card);
            _stackCanvas.Children.Add(card);
        }
        LayoutCards(false);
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

    private void UpdateCounts()
    {
        var unread = _notifications.Count(item => !item.IsRead);
        _summary.Text = $"仅保留近 7 天 · 仅存于本机 · {unread} 条未读";
        _allButton.Content = $"全部 {_notifications.Count}";
        _unreadButton.Content = $"未读 {unread}";
        _markAllButton.IsEnabled = unread > 0;
        _railStats.Text = $"今日待办 {_todayTaskCount} · 未读 {unread}";
        _railDate.Text = _clock.GetLocalNow().ToString("yyyy-MM-dd");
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
        for (var index = 0; index < _cards.Count; index++)
        {
            var card = _cards[index];
            var active = index == _openIndex || (_openIndex == -1 && index == _hoverIndex && _state == CenterState.Idle);
            card.SetExpanded(active);
            Panel.SetZIndex(card, index + 1);
            if (animate && !NotificationEnvelope.ReducedMotion)
                NotificationEnvelope.AnimateDouble(card, Canvas.TopProperty, y,
                    PaperMotion.Scale(TimeSpan.FromMilliseconds(380)), CubicBezierEase.Paper);
            else
                card.SetValue(Canvas.TopProperty, y);
            y += active ? NotificationEnvelope.ExpandedHeight : NotificationEnvelope.StackEar;
        }
        _stackCanvas.Height = Math.Max(1, y + (_cards[^1].IsExpanded ? 0 : NotificationEnvelope.CollapsedHeight - NotificationEnvelope.StackEar));
    }

    private void OpenLetter(AppNotification notification)
    {
        if (_state != CenterState.Idle) return;
        var index = _cards.FindIndex(card => card.Notification.Id == notification.Id);
        if (index < 0) return;
        _state = CenterState.Busy;
        _openIndex = index;
        _hoverIndex = -1;
        var card = _cards[index];
        card.SetOpened(true);
        LayoutCards(true);
        NotificationReadRequested?.Invoke(notification);
        _letter.SetNotification(notification, card.Theme, index + 1);

        if (PaperMotion.Speed == AnimationSpeed.Off)
        {
            _letter.Visibility = Visibility.Visible;
            _letter.IsHitTestVisible = true;
            _letterShadow.Opacity = 1;
            _state = CenterState.Open;
            return;
        }

        var generation = ++_generation;
        _extractionTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = NotificationEnvelope.ReducedMotion ? TimeSpan.Zero : PaperMotion.Scale(TimeSpan.FromMilliseconds(280)),
        };
        _extractionTimer.Tick += (_, _) =>
        {
            _extractionTimer?.Stop();
            _extractionTimer = null;
            if (generation == _generation && _state == CenterState.Busy && _openIndex >= 0)
                BeginExtraction(_cards[_openIndex], generation);
        };
        _extractionTimer.Start();
    }

    private void BeginExtraction(NotificationEnvelope card, int generation)
    {
        try
        {
            card.UpdateLayout();
            _letter.UpdateLayout();
            var envelope = card.TransformToVisual(this).TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));
            var resting = _letter.TransformToVisual(this).TransformBounds(new Rect(0, 0, _letter.ActualWidth, _letter.ActualHeight));
            var scale = Math.Min(Math.Min(envelope.Width * .82 / resting.Width, envelope.Height * .86 / resting.Height), .5);
            var dx0 = envelope.Left + envelope.Width / 2 - (resting.Left + resting.Width / 2);
            var dy0 = envelope.Top + envelope.Height / 2 - (resting.Top + resting.Height / 2);
            var tx1 = envelope.Right + 46 - resting.Left - resting.Width / 2 - (resting.Width * scale * 1.06) / 2;
            var ty1 = dy0 - 6;
            _saved = new ExtractionGeometry(dx0, dy0, tx1, ty1, scale);

            _letter.Visibility = Visibility.Visible;
            _letter.IsHitTestVisible = false;
            _letterShadow.Opacity = 0;
            SetLetterTransform(dx0, dy0, scale, 0);
            if (NotificationEnvelope.ReducedMotion)
            {
                var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));
                _letter.BeginAnimation(UIElement.OpacityProperty, fade);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    if (generation != _generation) return;
                    FinishOpen();
                };
                timer.Start();
                return;
            }

            _storyboard?.Stop();
            _storyboard = new Storyboard();
            var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(740));
            AddExtractionFrame(_storyboard, _letterShift, TranslateTransform.XProperty, dx0, tx1, 0, duration,
                new CubicBezierEase { X1 = .3, Y1 = .7, X2 = .35, Y2 = 1 }, CubicBezierEase.Paper);
            AddExtractionFrame(_storyboard, _letterShift, TranslateTransform.YProperty, dy0, ty1, 0, duration,
                new CubicBezierEase { X1 = .3, Y1 = .7, X2 = .35, Y2 = 1 }, CubicBezierEase.Paper);
            AddExtractionFrame(_storyboard, _letterScale, ScaleTransform.ScaleXProperty, scale, scale * 1.06, 1, duration,
                new CubicBezierEase { X1 = .3, Y1 = .7, X2 = .35, Y2 = 1 }, CubicBezierEase.Paper);
            AddExtractionFrame(_storyboard, _letterScale, ScaleTransform.ScaleYProperty, scale, scale * 1.06, 1, duration,
                new CubicBezierEase { X1 = .3, Y1 = .7, X2 = .35, Y2 = 1 }, CubicBezierEase.Paper);
            AddExtractionFrame(_storyboard, _letterRotate, RotateTransform.AngleProperty, 0, -1.5, 0, duration,
                new CubicBezierEase { X1 = .3, Y1 = .7, X2 = .35, Y2 = 1 }, CubicBezierEase.Paper);
            var shadow = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350))
            {
                BeginTime = TimeSpan.FromMilliseconds(320),
            };
            Storyboard.SetTarget(shadow, _letterShadow);
            Storyboard.SetTargetProperty(shadow, new PropertyPath(UIElement.OpacityProperty));
            _storyboard.Children.Add(shadow);
            _storyboard.Completed += (_, _) =>
            {
                if (generation != _generation) return;
                FinishOpen();
            };
            _storyboard.Begin(this, false);
        }
        catch (InvalidOperationException)
        {
            FinishOpen();
        }
    }

    private void FinishOpen()
    {
        _storyboard?.Stop();
        _storyboard = null;
        ClearLetterAnimations();
        _letter.BeginAnimation(UIElement.OpacityProperty, null);
        _letter.Opacity = 1;
        SetLetterTransform(0, 0, 1, 0);
        _letter.IsHitTestVisible = true;
        _letterShadow.Opacity = 1;
        _state = CenterState.Open;
    }

    private void CloseLetter(bool instant)
    {
        if (_state == CenterState.Idle) return;
        _generation++;
        _extractionTimer?.Stop();
        _extractionTimer = null;
        _settleTimer?.Stop();
        _settleTimer = null;
        _storyboard?.Stop();
        _storyboard = null;
        if (instant || _saved is null || PaperMotion.Speed == AnimationSpeed.Off)
        {
            SettleLetter();
            return;
        }
        _state = CenterState.Busy;
        _letter.IsHitTestVisible = false;
        _letterShadow.Opacity = 0;
        if (NotificationEnvelope.ReducedMotion)
        {
            ScheduleSettle(TimeSpan.FromMilliseconds(200));
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(120));
            fade.Completed += (_, _) => SettleLetter();
            _letter.BeginAnimation(UIElement.OpacityProperty, fade);
            return;
        }

        var geometry = _saved;
        _storyboard = new Storyboard();
        var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(420));
        AddExtractionFrame(_storyboard, _letterShift, TranslateTransform.XProperty, 0, geometry.Tx1, geometry.Dx0, duration,
            new CubicBezierEase { X1 = .4, Y1 = 0, X2 = .7, Y2 = 1 }, new CubicBezierEase { X1 = .45, Y1 = 0, X2 = .6, Y2 = 1 }, .5);
        AddExtractionFrame(_storyboard, _letterShift, TranslateTransform.YProperty, 0, geometry.Ty1, geometry.Dy0, duration,
            new CubicBezierEase { X1 = .4, Y1 = 0, X2 = .7, Y2 = 1 }, new CubicBezierEase { X1 = .45, Y1 = 0, X2 = .6, Y2 = 1 }, .5);
        AddExtractionFrame(_storyboard, _letterScale, ScaleTransform.ScaleXProperty, 1, geometry.Scale * 1.06, geometry.Scale, duration,
            new CubicBezierEase { X1 = .4, Y1 = 0, X2 = .7, Y2 = 1 }, new CubicBezierEase { X1 = .45, Y1 = 0, X2 = .6, Y2 = 1 }, .5);
        AddExtractionFrame(_storyboard, _letterScale, ScaleTransform.ScaleYProperty, 1, geometry.Scale * 1.06, geometry.Scale, duration,
            new CubicBezierEase { X1 = .4, Y1 = 0, X2 = .7, Y2 = 1 }, new CubicBezierEase { X1 = .45, Y1 = 0, X2 = .6, Y2 = 1 }, .5);
        AddExtractionFrame(_storyboard, _letterRotate, RotateTransform.AngleProperty, 0, -1.5, 0, duration,
            new CubicBezierEase { X1 = .4, Y1 = 0, X2 = .7, Y2 = 1 }, new CubicBezierEase { X1 = .45, Y1 = 0, X2 = .6, Y2 = 1 }, .5);
        _storyboard.Completed += (_, _) => SettleLetter();
        ScheduleSettle(duration + TimeSpan.FromMilliseconds(80));
        _storyboard.Begin(this, false);
    }

    private void SettleLetter()
    {
        _settleTimer?.Stop();
        _settleTimer = null;
        _storyboard?.Stop();
        _storyboard = null;
        ClearLetterAnimations();
        _letter.BeginAnimation(UIElement.OpacityProperty, null);
        _letter.Opacity = 1;
        _letter.Visibility = Visibility.Hidden;
        _letter.IsHitTestVisible = false;
        _letterShadow.Opacity = 0;
        SetLetterTransform(0, 0, 1, 0);
        if (_openIndex >= 0 && _openIndex < _cards.Count) _cards[_openIndex].SetOpened(false);
        _openIndex = -1;
        _saved = null;
        _state = CenterState.Idle;
        LayoutCards(true);
    }

    private void ScheduleSettle(TimeSpan delay)
    {
        _settleTimer?.Stop();
        var generation = _generation;
        _settleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = delay };
        _settleTimer.Tick += (_, _) =>
        {
            _settleTimer?.Stop();
            _settleTimer = null;
            if (generation == _generation && _state == CenterState.Busy) SettleLetter();
        };
        _settleTimer.Start();
    }

    private void ApplyLayout()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : Height;
        var wide = width >= 1212;
        var stageWidth = wide ? 1180 : width;
        _stage.Width = stageWidth;
        _stage.Height = height;
        _surface.Width = stageWidth;
        _surface.Height = height;
        _root.Width = width;
        _root.Height = height;
        _noise.Width = width;
        _noise.Height = height;

        var innerWidth = stageWidth - 56;
        SetPosition(_topBar, 28, 28, innerWidth, 72);
        SetPosition(_rule, 28, 106, innerWidth, 1);
        SetPosition(_rail, 28, 100, 96, Math.Max(200, height - 172));
        SetPosition(_tabs, wide ? 140 : 0, 0, wide ? 380 : Math.Max(280, stageWidth - 56), 36);
        var pigeonTop = wide ? 116 : 146;
        var pigeonWidth = wide ? 380 : Math.Max(280, stageWidth - 56);
        SetPosition((FrameworkElement)_tabs.Parent, wide ? 168 : 28, pigeonTop, pigeonWidth, Math.Max(280, height - pigeonTop - 84));
        _scroll.Width = pigeonWidth;
        _scroll.Height = Math.Max(220, height - pigeonTop - 140);
        _footer.Margin = new Thickness(0);
        if (wide)
        {
            SetPosition(_footer, 28, height - 72, innerWidth, 44);
            _footer.Visibility = Visibility.Visible;
        }
        else
        {
            SetPosition(_footer, 28, Math.Max(height - 72, pigeonTop + 520 + 16), innerWidth, 60);
            _footer.Visibility = Visibility.Visible;
        }

        if (wide)
        {
            SetPosition(_letterHost, stageWidth - 520, 28, 560, height - 56);
            Panel.SetZIndex(_letterHost, 50);
            SetPosition(_letter, 0, 14, 560, Math.Max(320, height - 84));
            _letter.RenderTransformOrigin = new Point(.5, .5);
        }
        else
        {
            SetPosition(_letterHost, 0, 0, stageWidth, height);
            Panel.SetZIndex(_letterHost, 80);
            var letterWidth = Math.Min(560, stageWidth - 48);
            SetPosition(_letter, (stageWidth - letterWidth) / 2, 24, letterWidth, Math.Max(320, height - 48));
            _letter.RenderTransformOrigin = new Point(.5, .3);
        }
        SetPosition(_letterShadow, Canvas.GetLeft(_letter), Canvas.GetTop(_letter), _letter.Width, _letter.Height);
        LayoutCards(false);
    }

    private void HandleCenterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CloseTopLayer();
    }

    private void CloseTopLayer()
    {
        if (_state != CenterState.Idle) CloseLetter(false);
        else CloseRequested?.Invoke();
    }

    private void OnBlankClick(object sender, MouseButtonEventArgs e)
    {
        if (_state != CenterState.Open || e.ChangedButton != MouseButton.Left) return;
        var source = e.OriginalSource as DependencyObject;
        if (source is null) return;
        if (IsDescendantOf(source, _letter) || _cards.Any(card => IsDescendantOf(source, card)) ||
            IsDescendantOf(source, _tabs) || IsDescendantOf(source, _topBar)) return;
        e.Handled = true;
        CloseLetter(false);
    }

    private Grid BuildTopBar(out TextBlock summary)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        titles.Children.Add(new TextBlock
        {
            Text = "通知中心",
            FontFamily = AirMailArt.SerifFont,
            FontSize = 40,
            FontWeight = FontWeights.Bold,
            Foreground = AirMailArt.InkBrush,
        });
        var sub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        summary = new TextBlock
        {
            FontFamily = AirMailArt.MonoFont,
            FontSize = 10,
            Foreground = AirMailArt.MutedBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "notification-summary-count",
        };
        sub.Children.Add(summary);
        sub.Children.Add(new TextBlock
        {
            Text = "/ AIR MAIL · REGISTERED",
            FontFamily = AirMailArt.MonoFont,
            FontSize = 10,
            Foreground = AirMailArt.MutedBrush,
            Opacity = .5,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        titles.Children.Add(sub);
        grid.Children.Add(titles);
        var close = AirMailArt.CreateCloseButton();
        close.Click += (_, e) =>
        {
            e.Handled = true;
            CloseTopLayer();
        };
        Grid.SetColumn(close, 1);
        grid.Children.Add(close);
        return grid;
    }

    private Canvas BuildRail(out TextBlock stats, out TextBlock date)
    {
        var rail = new Canvas { Width = 96 };
        Panel.SetZIndex(rail, 20);
        var stamp = AirMailArt.CreateStamp(72, 96, AirMailArt.PaperBrush);
        Canvas.SetLeft(stamp, 12);
        Canvas.SetTop(stamp, -40);
        stamp.RenderTransformOrigin = new Point(.5, .5);
        stamp.RenderTransform = new RotateTransform(-3);
        stamp.Effect = new DropShadowEffect { BlurRadius = 0, ShadowDepth = 2, Direction = 270, Opacity = .18, Color = Colors.Black };
        rail.Children.Add(stamp);
        stats = new TextBlock
        {
            FontFamily = AirMailArt.SansFont,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = AirMailArt.MutedBrush,
            Width = 150,
            Height = 16,
            TextAlignment = TextAlignment.Center,
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new RotateTransform(-90),
            Tag = "notification-rail-stats",
        };
        Canvas.SetLeft(stats, -43);
        Canvas.SetTop(stats, 85);
        rail.Children.Add(stats);
        date = new TextBlock
        {
            FontFamily = AirMailArt.MonoFont,
            FontSize = 11,
            Foreground = AirMailArt.PostmarkBrush,
            Opacity = .75,
            Width = 90,
            Height = 14,
            TextAlignment = TextAlignment.Center,
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new RotateTransform(-90),
            Tag = "notification-rail-date",
        };
        Canvas.SetLeft(date, -23);
        Canvas.SetTop(date, 149);
        rail.Children.Add(date);
        return rail;
    }

    private Grid BuildFooter(out Button markAll)
    {
        var grid = new Grid { Height = 44, Background = AirMailArt.PaperBrush };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var border = new Border
        {
            BorderBrush = AirMailArt.HairlineBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
        };
        grid.Children.Add(border);
        var content = new Grid();
        border.Child = content;
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = "仅保留近 7 天 · 仅存于本机",
            FontFamily = AirMailArt.MonoFont,
            FontSize = 10,
            Foreground = AirMailArt.PostmarkBrush,
            Opacity = .72,
            VerticalAlignment = VerticalAlignment.Center,
        });
        left.Children.Add(new TextBlock
        {
            Text = "此通知内容不会上传云端",
            FontFamily = AirMailArt.MonoFont,
            FontSize = 10,
            Foreground = AirMailArt.PostmarkBrush,
            Opacity = .55,
            Margin = new Thickness(18, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        markAll = new Button
        {
            Content = "全部已读",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = AirMailArt.SansFont,
            FontSize = 10,
            Foreground = AirMailArt.TodoBrush,
            Cursor = Cursors.Hand,
            Focusable = false,
            Margin = new Thickness(18, 0, 0, 0),
            Padding = new Thickness(4, 2, 4, 2),
            Tag = "notification-mark-all",
        };
        markAll.Click += (_, e) =>
        {
            e.Handled = true;
            MarkAllReadRequested?.Invoke();
        };
        left.Children.Add(markAll);
        content.Children.Add(left);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(AirMailArt.CreateBarcode(160, 22, 20261128));
        right.Children.Add(new TextBlock
        {
            Text = "REGISTERED · 0001",
            FontFamily = AirMailArt.MonoFont,
            FontSize = 10,
            Foreground = AirMailArt.PostmarkBrush,
            Opacity = .72,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(right, 1);
        content.Children.Add(right);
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

    private static bool IsDescendantOf(DependencyObject source, DependencyObject target)
    {
        for (var current = source; current is not null; current = VisualTreeHelper.GetParent(current))
            if (ReferenceEquals(current, target)) return true;
        return false;
    }

    private static void AddExtractionFrame(Storyboard storyboard, DependencyObject target, DependencyProperty property,
        double from, double middle, double to, TimeSpan duration, IEasingFunction first, IEasingFunction second,
        double middlePercent = .32)
    {
        var animation = new DoubleAnimationUsingKeyFrames { Duration = duration };
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(from, KeyTime.FromPercent(0)) { EasingFunction = first });
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(middle, KeyTime.FromPercent(middlePercent)) { EasingFunction = second });
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromPercent(1)));
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        storyboard.Children.Add(animation);
    }

    private readonly TranslateTransform _letterShift = new();
    private readonly ScaleTransform _letterScale = new() { ScaleX = 1, ScaleY = 1 };
    private readonly RotateTransform _letterRotate = new();

    private void ClearLetterAnimations()
    {
        _letterShift.BeginAnimation(TranslateTransform.XProperty, null);
        _letterShift.BeginAnimation(TranslateTransform.YProperty, null);
        _letterScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _letterScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _letterRotate.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    private void SetLetterTransform(double x, double y, double scale, double angle)
    {
        _letterShift.X = x;
        _letterShift.Y = y;
        _letterScale.ScaleX = scale;
        _letterScale.ScaleY = scale;
        _letterRotate.Angle = angle;
        if (_letter.RenderTransform is not TransformGroup)
            _letter.RenderTransform = new TransformGroup { Children = { _letterShift, _letterRotate, _letterScale } };
    }

    private sealed record ExtractionGeometry(double Dx0, double Dy0, double Tx1, double Ty1, double Scale);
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
        NotificationKind.TodoDue => "这封提醒只保存在本机。打开信纸后可在左侧操作栏完成或延期代办。",
        NotificationKind.Overdue => "完成后通知会留在近 7 天记录中；再次打开仍可查看当时的截止信息。",
        NotificationKind.SoftwareError => "本地通知不会上传云端。若问题持续，请打开运行日志后反馈。",
        NotificationKind.AiConfiguration => "可打开模型设置检查厂商、模型与凭据配置；本地任务数据不会受到影响。",
        NotificationKind.ReminderScan => "可重新扫描提醒，或打开运行日志查看本次扫描异常。",
        NotificationKind.Milestone => "继续保持节奏，下一封里程碑会在本地记录中送达。",
        _ => "该通知仅保存在本机。",
    };
}
