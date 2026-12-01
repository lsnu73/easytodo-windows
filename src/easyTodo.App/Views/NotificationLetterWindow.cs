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
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly RotateTransform _rotate = new();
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
    private ExtractionGeometry? _geometry;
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
        Content = new Border
        {
            Padding = new Thickness(ContentPadding),
            Background = Brushes.Transparent,
            Child = _letter,
        };
        _letter.RenderTransformOrigin = new Point(.5, .5);
        _letter.RenderTransform = new TransformGroup { Children = { _rotate, _scale } };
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
        Width = _letter.Width + ContentPadding * 2;
        Height = _letter.Height + ContentPadding * 2;

        var finalLeft = hostBounds?.Right + 8 ?? envelopeBounds.Right + 12;
        var opensRight = true;
        if (hostBounds is null && finalLeft + Width > work.Right - 8)
        {
            finalLeft = envelopeBounds.Left - Width - 12;
            opensRight = false;
        }
        finalLeft = Clamp(finalLeft, work.Left + 8, Math.Max(work.Left + 8, work.Right - Width - 8));
        var finalTop = Clamp(hostBounds?.Top + 12 ?? envelopeBounds.Top - 12,
            work.Top + 8, Math.Max(work.Top + 8, work.Bottom - Height - 8));
        var scale = Math.Min(Math.Min(envelopeBounds.Width * .82 / _letter.Width, envelopeBounds.Height * .86 / _letter.Height), .5);
        var initialLeft = envelopeBounds.Left + envelopeBounds.Width / 2 - ContentPadding - _letter.Width / 2;
        var initialTop = envelopeBounds.Top + envelopeBounds.Height / 2 - ContentPadding - _letter.Height / 2;
        var middleLeft = opensRight
            ? envelopeBounds.Right + 46 - ContentPadding - _letter.Width / 2 - _letter.Width * scale * 1.06 / 2
            : envelopeBounds.Left - 46 - ContentPadding - _letter.Width / 2 + _letter.Width * scale * 1.06 / 2;
        var middleTop = initialTop - 6;
        _geometry = new ExtractionGeometry(initialLeft, initialTop, middleLeft, middleTop, finalLeft, finalTop, scale);

        Left = initialLeft;
        Top = initialTop;
        _scale.ScaleX = scale;
        _scale.ScaleY = scale;
        _rotate.Angle = 0;
        _letter.Opacity = 0;
        _letter.IsHitTestVisible = false;
        _letter.Effect = null;
        Opacity = 0;
        if (Owner is null && _owner.IsVisible) Owner = _owner;
        if (!IsVisible) Show();

        if (NotificationEnvelope.ReducedMotion)
        {
            Left = finalLeft;
            Top = finalTop;
            _scale.ScaleX = 1;
            _scale.ScaleY = 1;
            _letter.Opacity = 1;
            _letter.IsHitTestVisible = true;
            _letter.Effect = _shadow;
            Opacity = 1;
            return;
        }

        var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(300));
        var first = new CubicBezierEase { X1 = .3, Y1 = .7, X2 = .35, Y2 = 1 };
        var second = CubicBezierEase.Paper;
        AnimatePath(this, Window.LeftProperty, initialLeft, middleLeft, finalLeft, duration, .32, first, second);
        AnimatePath(this, Window.TopProperty, initialTop, middleTop, finalTop, duration, .32, first, second);
        AnimatePath(_scale, ScaleTransform.ScaleXProperty, scale, scale * 1.06, 1, duration, .32, first, second);
        AnimatePath(_scale, ScaleTransform.ScaleYProperty, scale, scale * 1.06, 1, duration, .32, first, second);
        AnimatePath(_rotate, RotateTransform.AngleProperty, 0, -1.5, 0, duration, .32, first, second);
        AnimateDouble(_letter, UIElement.OpacityProperty, 0, 1, PaperMotion.Scale(TimeSpan.FromMilliseconds(240)));
        AnimateDouble(this, UIElement.OpacityProperty, 0, 1, PaperMotion.Scale(TimeSpan.FromMilliseconds(180)));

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
            _letter.IsHitTestVisible = true;
            _letter.Effect = _shadow;
            Opacity = 1;
        };
        _openTimer.Start();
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
        if (!animate || NotificationEnvelope.ReducedMotion || _geometry is null)
        {
            HideInstant();
            if (_owner.IsVisible) _owner.Activate();
            return;
        }

        _letter.IsHitTestVisible = false;
        _letter.Effect = null;
        var geometry = _geometry;
        var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(300));
        var first = new CubicBezierEase { X1 = .4, Y1 = 0, X2 = .7, Y2 = 1 };
        var second = new CubicBezierEase { X1 = .45, Y1 = 0, X2 = .6, Y2 = 1 };
        AnimatePath(this, Window.LeftProperty, Left, geometry.MiddleLeft, geometry.InitialLeft, duration, .5, first, second);
        AnimatePath(this, Window.TopProperty, Top, geometry.MiddleTop, geometry.InitialTop, duration, .5, first, second);
        AnimatePath(_scale, ScaleTransform.ScaleXProperty, _scale.ScaleX, geometry.Scale * 1.06, geometry.Scale, duration, .5, first, second);
        AnimatePath(_scale, ScaleTransform.ScaleYProperty, _scale.ScaleY, geometry.Scale * 1.06, geometry.Scale, duration, .5, first, second);
        AnimatePath(_rotate, RotateTransform.AngleProperty, _rotate.Angle, -1.5, 0, duration, .5, first, second);
        AnimatePath(this, UIElement.OpacityProperty, Opacity, 1, 0, duration, .5, first, second);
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
        if (_geometry is { } geometry)
        {
            Left = geometry.FinalLeft;
            Top = geometry.FinalTop;
        }
        Opacity = 1;
        _letter.Opacity = 1;
        _scale.ScaleX = 1;
        _scale.ScaleY = 1;
        _rotate.Angle = 0;
        _letter.IsHitTestVisible = true;
        _letter.Effect = _shadow;
        Hide();
        LetterClosed?.Invoke();
    }

    private void ClearAnimations()
    {
        BeginAnimation(Window.LeftProperty, null);
        BeginAnimation(Window.TopProperty, null);
        BeginAnimation(UIElement.OpacityProperty, null);
        _letter.BeginAnimation(UIElement.OpacityProperty, null);
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _rotate.BeginAnimation(RotateTransform.AngleProperty, null);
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

    private static void AnimatePath(IAnimatable target, DependencyProperty property, double from, double middle,
        double to, TimeSpan duration, double middlePercent, IEasingFunction first, IEasingFunction second)
    {
        var element = (DependencyObject)target;
        element.SetValue(property, to);
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = duration,
            FillBehavior = FillBehavior.Stop,
        };
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(from, KeyTime.FromPercent(0)) { EasingFunction = first });
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(middle, KeyTime.FromPercent(middlePercent)) { EasingFunction = second });
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromPercent(1)));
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

    private int _generation;

    private static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));

    private sealed record ExtractionGeometry(
        double InitialLeft,
        double InitialTop,
        double MiddleLeft,
        double MiddleTop,
        double FinalLeft,
        double FinalTop,
        double Scale);
}
