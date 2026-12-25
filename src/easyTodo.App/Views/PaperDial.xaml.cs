using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using easyTodo.App.Infrastructure;

namespace easyTodo.App.Views;

public partial class PaperDial : UserControl
{
    private static readonly Brush TickBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xB3, 0xA8, 0x8E)));
    private static readonly Brush MajorTickBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x8A, 0x7C, 0x62)));
    private static readonly Brush NumberBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x5A, 0x4F, 0x3F)));
    private static readonly Brush FocusBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x59, 0xC2, 0x3B, 0x2E)));

    private int _total;
    private int _labelEvery;
    private readonly RotateTransform _needleRotation = new(0, 110, 110);
    private bool _dragging;
    private int _dragStartValue;

    public PaperDial()
    {
        InitializeComponent();
        PreviewMouseDown += OnMouseDown;
        PreviewMouseMove += OnMouseMove;
        PreviewMouseUp += OnMouseUp;
        PreviewMouseWheel += OnMouseWheel;
        LostMouseCapture += OnLostMouseCapture;
        KeyDown += OnKeyDown;
        GotKeyboardFocus += (_, _) => FocusRing.BorderBrush = FocusBrush;
        LostKeyboardFocus += (_, _) => FocusRing.BorderBrush = Brushes.Transparent;
    }

    public void Initialize(int total, int labelEvery, string tag)
    {
        _total = total;
        _labelEvery = labelEvery;
        TagText.Text = tag;
        NeedleRoot.RenderTransform = _needleRotation;
        BuildTicksAndNumbers();
    }

    public int Value { get; private set; }
    public event EventHandler? ValueChanged;

    private void BuildTicksAndNumbers()
    {
        for (var value = 0; value < _total; value += _labelEvery)
        {
            var angle = value * 360d / _total - 90;
            var radians = angle * Math.PI / 180;
            var label = new TextBlock
            {
                Text = value.ToString(CultureInfo.CurrentCulture),
                Width = 30,
                Height = 20,
                FontFamily = new FontFamily("Georgia, Songti SC, STSong, SimSun"),
                FontSize = 14,
                Foreground = NumberBrush,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Canvas.SetLeft(label, 110 + 97 * Math.Cos(radians) - 15);
            Canvas.SetTop(label, 110 + 97 * Math.Sin(radians) - 8);
            DialCanvas.Children.Add(label);
        }

        var majorEvery = _total == 24 ? 6 : 5;
        for (var value = 0; value < _total; value++)
        {
            var major = value % majorEvery == 0;
            var radians = (value * 360d / _total - 90) * Math.PI / 180;
            var innerRadius = major ? 78 : 82;
            DialCanvas.Children.Add(new Line
            {
                X1 = 110 + innerRadius * Math.Cos(radians),
                Y1 = 110 + innerRadius * Math.Sin(radians),
                X2 = 110 + 88 * Math.Cos(radians),
                Y2 = 110 + 88 * Math.Sin(radians),
                Stroke = major ? MajorTickBrush : TickBrush,
                StrokeThickness = major ? 2 : 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });
        }
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        Focus();
        _dragStartValue = Value;
        _dragging = true;
        CaptureMouse();
        UpdateFromPoint(e);
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        UpdateFromPoint(e);
        e.Handled = true;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging || e.ChangedButton != MouseButton.Left) return;
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (Value != _dragStartValue) AnimateSettle(Direction(_dragStartValue, Value));
        e.Handled = true;
    }

    private void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        AnimateSettle(Direction(_dragStartValue, Value));
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        var delta = e.Key switch
        {
            Key.Up or Key.Right => 1,
            Key.Down or Key.Left => -1,
            _ => 0,
        };
        if (delta == 0) return;
        SetValue(Value + delta, animate: true);
        e.Handled = true;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        SetValue(DialWheel.NextValue(Value, _total, e.Delta), animate: true);
        e.Handled = true;
    }

    private void UpdateFromPoint(MouseEventArgs e) => SetValue(SnapValue(e.GetPosition(DialCanvas), _total), animate: false);

    private static int SnapValue(Point point, int total)
    {
        var angle = Math.Atan2(point.Y - 110, point.X - 110) * 180 / Math.PI + 90;
        if (angle < 0) angle += 360;
        var step = 360d / total;
        return (int)Math.Round(angle / step, MidpointRounding.AwayFromZero) % total;
    }

    public void SetValue(int value, bool animate)
    {
        var oldValue = Value;
        Value = (value % _total + _total) % _total;
        ValueText.Text = Value.ToString(CultureInfo.CurrentCulture);
        _needleRotation.BeginAnimation(RotateTransform.AngleProperty, null);
        _needleRotation.Angle = Value * 360d / _total;
        ValueChanged?.Invoke(this, EventArgs.Empty);
        if (animate && oldValue != Value && MainWindow.AnimationsEnabled)
            AnimateFrom(oldValue * 360d / _total, Value * 360d / _total, Direction(oldValue, Value));
    }

    private int Direction(int from, int to)
    {
        var forward = (to - from + _total) % _total;
        var backward = (from - to + _total) % _total;
        return forward <= backward ? 1 : -1;
    }

    private void AnimateSettle(int direction)
    {
        if (!MainWindow.AnimationsEnabled) return;
        var target = Value * 360d / _total;
        Animate(target - direction * 7, target + direction * 2.5, target - direction * .6, target);
    }

    private void AnimateFrom(double from, double target, int direction) =>
        Animate(from, target + direction * 2.5, target - direction * .6, target);

    private void Animate(double from, double overshoot, double undershoot, double target)
    {
        var duration = PaperMotion.Scale(TimeSpan.FromMilliseconds(380));
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = duration,
            FillBehavior = FillBehavior.HoldEnd,
            KeyFrames =
            {
                new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new LinearDoubleKeyFrame(overshoot, KeyTime.FromTimeSpan(duration * .62)),
                new LinearDoubleKeyFrame(undershoot, KeyTime.FromTimeSpan(duration * .84)),
                new LinearDoubleKeyFrame(target, KeyTime.FromTimeSpan(duration)),
            },
        };
        _needleRotation.BeginAnimation(RotateTransform.AngleProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
