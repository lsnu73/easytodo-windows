using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using easyTodo.Core.TimeParsing;

namespace easyTodo.App.Views;

/// <summary>
/// 带解析高亮的输入框：用 Adorner 在文字上层画半透明底色框（时间 / 提醒 / 重复各一色）。
/// 不在 TextBox.OnRender 里画——模板 Border 的背景会盖在它上面；也不改写 Text，
/// 输入法组合期间改写文本会让 WPF 文本存储 FailFast。
/// </summary>
public sealed class HighlightTextBox : TextBox
{
    private static readonly (Brush Fill, Brush Line) TimeColors = Create(
        Color.FromArgb(0x38, 0x2F, 0x5D, 0x8A), Color.FromArgb(0xB4, 0x2F, 0x5D, 0x8A));
    private static readonly (Brush Fill, Brush Line) ReminderColors = Create(
        Color.FromArgb(0x38, 0x3E, 0x7A, 0x5E), Color.FromArgb(0xB4, 0x3E, 0x7A, 0x5E));
    private static readonly (Brush Fill, Brush Line) RecurrenceColors = Create(
        Color.FromArgb(0x44, 0xC9, 0xA2, 0x27), Color.FromArgb(0xB4, 0xC9, 0xA2, 0x27));

    private TokenHighlighter? _highlighter;
    private ScrollViewer? _contentHost;

    public HighlightTextBox()
    {
        Loaded += (_, _) => AttachHighlighter();
        Unloaded += (_, _) => DetachHighlighter();
        IsVisibleChanged += (_, _) => SyncHighlighterVisibility();
        TextChanged += (_, _) => _highlighter?.InvalidateVisual();
        SizeChanged += (_, _) => _highlighter?.InvalidateVisual();
    }

    /// <summary>清空解析命中词（关闭输入区时调用，避免高亮框残留在屏幕上）。</summary>
    public void ClearTokens() => Tokens = Array.Empty<NaturalTokenSpan>();

    /// <summary>命中词在 <see cref="TextBox.Text"/> 中的位置；空表示不高亮。</summary>
    public IReadOnlyList<NaturalTokenSpan> Tokens
    {
        get => (IReadOnlyList<NaturalTokenSpan>)GetValue(TokensProperty);
        set => SetValue(TokensProperty, value);
    }

    public static readonly DependencyProperty TokensProperty = DependencyProperty.Register(
        nameof(Tokens),
        typeof(IReadOnlyList<NaturalTokenSpan>),
        typeof(HighlightTextBox),
        new PropertyMetadata(Array.Empty<NaturalTokenSpan>(), OnTokensChanged));

    public override void OnApplyTemplate()
    {
        if (_contentHost is not null) _contentHost.ScrollChanged -= OnContentScrolled;
        base.OnApplyTemplate();
        _contentHost = GetTemplateChild("PART_ContentHost") as ScrollViewer;
        if (_contentHost is not null) _contentHost.ScrollChanged += OnContentScrolled;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == TokensProperty || e.Property == PaddingProperty || e.Property == BorderThicknessProperty)
            _highlighter?.InvalidateVisual();
    }

    internal void RenderTokens(DrawingContext drawingContext)
    {
        var tokens = Tokens;
        if (tokens is null || tokens.Count == 0 || Text.Length == 0) return;
        foreach (var token in tokens)
        {
            if (token.Length <= 0 || token.Start >= Text.Length) continue;
            var (fill, line) = token.Kind switch
            {
                NaturalTokenKind.Reminder => ReminderColors,
                NaturalTokenKind.Recurrence => RecurrenceColors,
                _ => TimeColors,
            };
            var pen = new Pen(line, 1.2);
            pen.Freeze();
            foreach (var rect in CharacterRects(token.Start, Math.Min(token.End, Text.Length)))
                drawingContext.DrawRoundedRectangle(fill, pen, rect, 1.5, 1.5);
        }
    }

    /// <summary>按行合并字符矩形：折行时一个词可能跨多行，逐行取并集避免把整段包成一个大框。</summary>
    private IEnumerable<Rect> CharacterRects(int start, int end)
    {
        Rect? current = null;
        double? lineTop = null;
        for (var i = start; i < end; i++)
        {
            var rect = CharacterRect(i);
            if (rect is not { } r) continue;
            if (current is { } open && lineTop is { } top && Math.Abs(r.Top - top) < 1)
            {
                current = Rect.Union(open, r);
            }
            else
            {
                if (current is { } finished) yield return finished;
                current = r;
                lineTop = r.Top;
            }
        }
        if (current is { } last) yield return last;
    }

    private Rect? CharacterRect(int index)
    {
        try
        {
            // TextBox 主题下 GetRectFromCharacterIndex 返回的是插入符矩形（宽 0），
            // 要用首/尾两个插入点合成字符的实际宽度。
            var lead = GetRectFromCharacterIndex(index);
            if (lead.IsEmpty) return null;
            var trail = GetRectFromCharacterIndex(index, true);
            if (!trail.IsEmpty && trail.Left > lead.Left)
                return new Rect(lead.Left, lead.Top, trail.Left - lead.Left, Math.Max(lead.Height, trail.Height));
            return lead.Width > 0 ? lead : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void OnContentScrolled(object sender, ScrollChangedEventArgs e)
        => _highlighter?.InvalidateVisual();

    private void AttachHighlighter()
    {
        if (_highlighter is not null) return;
        var layer = AdornerLayer.GetAdornerLayer(this);
        if (layer is null) return;
        _highlighter = new TokenHighlighter(this);
        layer.Add(_highlighter);
        SyncHighlighterVisibility();
    }

    private void SyncHighlighterVisibility()
    {
        if (_highlighter is not null)
            _highlighter.Visibility = IsVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DetachHighlighter()
    {
        if (_highlighter is null) return;
        AdornerLayer.GetAdornerLayer(this)?.Remove(_highlighter);
        _highlighter = null;
    }

    private static void OnTokensChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => ((HighlightTextBox)sender)._highlighter?.InvalidateVisual();

    private static (Brush Fill, Brush Line) Create(Color fill, Color line)
    {
        var fillBrush = new SolidColorBrush(fill);
        var lineBrush = new SolidColorBrush(line);
        fillBrush.Freeze();
        lineBrush.Freeze();
        return (fillBrush, lineBrush);
    }

    /// <summary>高亮层：不参与命中测试，鼠标/键盘仍落到下面的输入框。</summary>
    private sealed class TokenHighlighter : Adorner
    {
        public TokenHighlighter(HighlightTextBox box) : base(box)
        {
            IsHitTestVisible = false;
            IsClipEnabled = true;
        }

        protected override void OnRender(DrawingContext drawingContext)
            => ((HighlightTextBox)AdornedElement).RenderTokens(drawingContext);
    }
}
