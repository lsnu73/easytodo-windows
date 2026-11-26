using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace easyTodo.App.Views;

public static class ToolTipHint
{
    private static readonly Brush Paper = FreezeBrush(0xF7, 0xF1, 0xE1);
    private static readonly Brush Ink = FreezeBrush(0x6B, 0x5B, 0x48);
    private static readonly Pen Border = CreateBorder();

    private static Brush FreezeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen CreateBorder()
    {
        var pen = new Pen(FreezeBrush(0xA5, 0x94, 0x7C), .8);
        pen.Freeze();
        return pen;
    }
    private static readonly ConditionalWeakTable<Button, ButtonHelpAdorner> Adorners = new();

    public static void Initialize()
    {
    }

    static ToolTipHint()
    {
        EventManager.RegisterClassHandler(typeof(Button), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => Attach((Button)sender)));
        EventManager.RegisterClassHandler(typeof(Button), ToolTipService.ToolTipOpeningEvent,
            new RoutedEventHandler((sender, _) => Attach((Button)sender)));
    }

    public static void Attach(Button button)
    {
        if (button.ToolTip is null)
        {
            button.Loaded -= OnButtonLoaded;
            if (Adorners.TryGetValue(button, out var existing))
            {
                existing.Visibility = Visibility.Collapsed;
                Adorners.Remove(button);
            }
            return;
        }

        if (Adorners.TryGetValue(button, out var adorner))
        {
            adorner.Visibility = Visibility.Visible;
            adorner.InvalidateVisual();
            return;
        }

        var layer = AdornerLayer.GetAdornerLayer(button);
        if (layer is null)
        {
            button.Loaded -= OnButtonLoaded;
            button.Loaded += OnButtonLoaded;
            return;
        }
        adorner = new ButtonHelpAdorner(button);
        Adorners.Add(button, adorner);
        layer.Add(adorner);
    }

    private static void OnButtonLoaded(object sender, RoutedEventArgs e) => Attach((Button)sender);

    private sealed class ButtonHelpAdorner : Adorner
    {
        public ButtonHelpAdorner(Button adornedElement) : base(adornedElement)
        {
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (AdornedElement is not Button button || button.ToolTip is null) return;
            var rect = new Rect(button.RenderSize.Width - 13, 2, 10, 10);
            if (rect.Right <= 0 || rect.Top >= button.RenderSize.Height) return;
            drawingContext.DrawRoundedRectangle(Paper, Border, rect, 2.5, 2.5);
            var text = new FormattedText("?", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                7.5, Ink, 1);
            drawingContext.DrawText(text, new Point(rect.Left + 2.6, rect.Top - .3));
        }
    }
}
