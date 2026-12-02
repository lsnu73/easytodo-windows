using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;

namespace easyTodo.App.Views;

public sealed class NotificationLetterWindow : Window
{
    private const double LetterWidth = 560;
    private const double LetterHeight = 620;
    private const double ContentPadding = 12;
    private readonly NotificationLetter _letter = new();
    private readonly Window _owner;
    private readonly Border _surface;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new();
    private readonly DropShadowEffect _shadow = new()
    {
        BlurRadius = 32,
        ShadowDepth = 12,
        Direction = 270,
        Opacity = .24,
        Color = Color.FromRgb(0x2D, 0x26, 0x1A),
    };
    private DispatcherTimer? _openTimer;
    private DispatcherTimer? _closeTimer;
    private Rect _fromRect;
    private Rect _toRect;
    private double _startScaleX = 1;
    private double _startScaleY = 1;
    private double _startX;
    private double _startY;
    private bool _intentionalClose;
    private long _openedAt;

    public event Action<AppNotification>? PrimaryActionRequested;
    public event Action<AppNotification, NotificationAction>? AdditionalActionRequested;
    public event Action? AppDeactivated;
    public event Action? LetterClosed;

    public NotificationLetterWindow(Window owner)
    {
        _owner = owner;
        Width = LetterWidth + ContentPadding * 2;
        Height = LetterHeight + ContentPadding * 2;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        _surface = new Border
        {
            Padding = new Thickness(ContentPadding),
            Background = Brushes.Transparent,
            Child = _letter,
            RenderTransformOrigin = new Point(0, 0),
            RenderTransform = new TransformGroup { Children = { _scale, _translate } },
        };
        Content = _surface;
        _letter.HorizontalAlignment = HorizontalAlignment.Left;
        _letter.VerticalAlignment = VerticalAlignment.Top;
        _letter.PrimaryActionRequested += notification => PrimaryActionRequested?.Invoke(notification);
        _letter.AdditionalActionRequested += (notification, action) =>
            AdditionalActionRequested?.Invoke(notification, action);
        _letter.CloseRequested += () => CloseLetter();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CloseLetter();
        };
        Deactivated += (_, _) =>
        {
            if (_intentionalClose)
            {
                _intentionalClose = false;
                return;
            }
            if (IsOwnerForeground()) return;
            if (Environment.TickCount64 - _openedAt < 500) return;
            AppDeactivated?.Invoke();
        };
        Closed += (_, _) =>
        {
            _generation++;
            _openTimer?.Stop();
            _closeTimer?.Stop();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowTaskViewSupport.FollowOwner(this, _owner);
    }

    public void Open(AppNotification notification, int sequence, Rect envelopeBounds, Rect? hostBounds = null)
    {
        _generation++;
        _intentionalClose = false;
        _openedAt = Environment.TickCount64;
        _openTimer?.Stop();
        _closeTimer?.Stop();
        _openTimer = null;
        _closeTimer = null;
        ClearAnimations();
        _letter.SetNotification(notification, NotificationTheme.For(notification.Kind), sequence);

        var work = SystemParameters.WorkArea;
        _letter.Width = Math.Min(LetterWidth, work.Width - 32);
        _letter.Height = Math.Min(LetterHeight, work.Height - 32);
        var windowWidth = _letter.Width + ContentPadding * 2;
        var windowHeight = _letter.Height + ContentPadding * 2;
        Width = windowWidth;
        Height = windowHeight;

        var finalLeft = hostBounds?.Right + 8 ?? envelopeBounds.Right + 12;
        if (hostBounds is null && finalLeft + windowWidth > work.Right - 8)
            finalLeft = envelopeBounds.Left - windowWidth - 12;
        finalLeft = Clamp(finalLeft, work.Left + 8, Math.Max(work.Left + 8, work.Right - windowWidth - 8));
        var finalTop = Clamp(hostBounds?.Top + 12 ?? envelopeBounds.Top - 12,
            work.Top + 8, Math.Max(work.Top + 8, work.Bottom - windowHeight - 8));

        // 抽出信 = 内容从信封矩形向右下扩到最终窗口矩形；放回信按相反方向缩回同一矩形。
        // 窗口保持最终大小，只缩放/移动内容，避免 WPF 对 Window.Width/Height 动画处理不一致。
        _fromRect = envelopeBounds;
        _toRect = new Rect(finalLeft, finalTop, windowWidth, windowHeight);
        _startScaleX = windowWidth > 0 ? _fromRect.Width / windowWidth : 1;
        _startScaleY = windowHeight > 0 ? _fromRect.Height / windowHeight : 1;
        _startX = _fromRect.Left - finalLeft;
        _startY = _fromRect.Top - finalTop;

        Left = finalLeft;
        Top = finalTop;
        _letter.Opacity = 1;
        _letter.IsHitTestVisible = false;
        _letter.Effect = null;
        Opacity = 1;
        SetSurfaceToStart();
        if (Owner is null && _owner.IsVisible) Owner = _owner;
        if (!IsVisible) Show();
        PlaceAboveNotificationCenter();

        if (NotificationEnvelope.ReducedMotion)
        {
            FinishOpen();
            return;
        }

        var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(300));
        AnimateSurface(true, duration);
        var generation = _generation;
        _openTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = duration + TimeSpan.FromMilliseconds(60),
        };
        _openTimer.Tick += (_, _) =>
        {
            _openTimer?.Stop();
            _openTimer = null;
            if (generation != _generation || !IsVisible) return;
            FinishOpen();
        };
        _openTimer.Start();
    }

    private void FinishOpen()
    {
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _translate.BeginAnimation(TranslateTransform.XProperty, null);
        _translate.BeginAnimation(TranslateTransform.YProperty, null);
        _scale.ScaleX = 1;
        _scale.ScaleY = 1;
        _translate.X = 0;
        _translate.Y = 0;
        _letter.IsHitTestVisible = true;
        _letter.Effect = _shadow;
    }

    private void SetSurfaceToStart()
    {
        _scale.ScaleX = _startScaleX;
        _scale.ScaleY = _startScaleY;
        _translate.X = _startX;
        _translate.Y = _startY;
    }

    private void AnimateSurface(bool opening, TimeSpan duration)
    {
        var easing = CubicBezierEase.Css(.2, .8, .2, 1);
        AnimateDouble(_scale, ScaleTransform.ScaleXProperty, _scale.ScaleX, opening ? 1 : _startScaleX, duration, easing);
        AnimateDouble(_scale, ScaleTransform.ScaleYProperty, _scale.ScaleY, opening ? 1 : _startScaleY, duration, easing);
        AnimateDouble(_translate, TranslateTransform.XProperty, _translate.X, opening ? 0 : _startX, duration, easing);
        AnimateDouble(_translate, TranslateTransform.YProperty, _translate.Y, opening ? 0 : _startY, duration, easing);
    }

    public void CloseLetter(bool animate = true)
    {
        if (!IsVisible) return;
        _intentionalClose = true;
        var generation = ++_generation;
        _openTimer?.Stop();
        _openTimer = null;
        _closeTimer?.Stop();
        _closeTimer = null;
        if (!animate || NotificationEnvelope.ReducedMotion || _toRect.Width <= 0)
        {
            HideInstant();
            if (_owner.IsVisible) _owner.Activate();
            return;
        }

        _letter.IsHitTestVisible = false;
        _letter.Effect = null;
        var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(280));
        AnimateSurface(false, duration);
        _closeTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = duration + TimeSpan.FromMilliseconds(60),
        };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer?.Stop();
            _closeTimer = null;
            if (generation != _generation) return;
            HideInstant();
            if (_owner.IsVisible) _owner.Activate();
        };
        _closeTimer.Start();
    }

    public void HideInstant()
    {
        _generation++;
        _intentionalClose = true;
        _openTimer?.Stop();
        _closeTimer?.Stop();
        _openTimer = null;
        _closeTimer = null;
        ClearAnimations();
        if (_toRect.Width > 0)
        {
            Left = _toRect.Left;
            Top = _toRect.Top;
            Width = _toRect.Width;
            Height = _toRect.Height;
        }
        Opacity = 1;
        _letter.Opacity = 1;
        _letter.IsHitTestVisible = true;
        _letter.Effect = _shadow;
        _scale.ScaleX = 1;
        _scale.ScaleY = 1;
        _translate.X = 0;
        _translate.Y = 0;
        Hide();
        LetterClosed?.Invoke();
    }

    private void ClearAnimations()
    {
        BeginAnimation(UIElement.OpacityProperty, null);
        _letter.BeginAnimation(UIElement.OpacityProperty, null);
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _translate.BeginAnimation(TranslateTransform.XProperty, null);
        _translate.BeginAnimation(TranslateTransform.YProperty, null);
    }

    private void PlaceAboveNotificationCenter()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    private static void AnimateDouble(IAnimatable target, DependencyProperty property, double from, double to,
        TimeSpan duration, IEasingFunction? easing = null)
    {
        var element = (DependencyObject)target;
        element.SetValue(property, to);
        var animation = new DoubleAnimation(from, to, duration)
        {
            EasingFunction = easing,
            FillBehavior = FillBehavior.Stop,
        };
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private bool IsOwnerForeground()
    {
        var foreground = GetForegroundWindow();
        return foreground == new WindowInteropHelper(_owner).Handle ||
               foreground == new WindowInteropHelper(this).Handle;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;

    private int _generation;

    private static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
}