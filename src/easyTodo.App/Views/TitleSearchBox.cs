using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace easyTodo.App.Views;

/// <summary>搜索结果行（搜索框为哑 UI，数据由主窗供给）：分组（纸张名/设置项名）+ 标题 + 明细。</summary>
public sealed record SearchRow(string Group, string Title, string Detail);

/// <summary>
/// 标题栏中央搜索框（easytodo.md 任务1）：纯代码构建（无 XAML，避免视图私有资源作用域坑）。
/// 平时驻留自绘标题栏中央；档案袋打开时由主窗移宿到封口处（同一实例，INV-009 先断旧宿主再挂新宿主）。
/// 行为分模式：代办清单态搜代办项、档案袋态搜设置条目——检索逻辑在 MainWindow，本控件只负责输入/结果列表/键盘。
/// 结果弹层 StaysOpen=True + 外部点击自收：按「可视树根非 Window」放行弹层子树（同 INV-012 模式，判定在 MainWindow）。
/// </summary>
public sealed class TitleSearchBox : Border
{
    private readonly TextBox _input;
    private readonly TextBlock _placeholder;
    private readonly Button _clearBtn;
    private readonly Popup _popup;
    private readonly StackPanel _resultsHost;
    private readonly TextBlock _emptyHint;

    /// <summary>输入变化（已 trim，可为空串 = 清空）。</summary>
    public event Action<string>? QueryChanged;

    /// <summary>用户激活某条结果（Enter = 第 0 条；鼠标点击 = 对应行）。</summary>
    public event Action<int>? ResultActivated;

    /// <summary>输入框内按 Esc：主窗用来收弹层而不触发全局 Esc 链。</summary>
    public event Action? EscapePressed;

    public TitleSearchBox()
    {
        Width = 320;
        Height = 26;
        CornerRadius = new CornerRadius(13);
        Background = new SolidColorBrush(Color.FromArgb(0x59, 0x00, 0x00, 0x00));
        BorderBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x55, 0x43, 0x2A));
        BorderThickness = new Thickness(1);
        VerticalAlignment = VerticalAlignment.Center;
        // 标题栏宿主时整框都在 Caption 拖拽带内：本体也必须声明可命中，否则点框内空白处会拖动窗口
        WindowChrome.SetIsHitTestVisibleInChrome(this, true);

        var grid = new Grid { Margin = new Thickness(9, 0, 6, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Child = grid;

        // 放大镜图标（程序化三段：圆环 + 柄）
        var lens = new Path
        {
            Data = Geometry.Parse("M 1,6 A 5,5 0 1 1 11,6 A 5,5 0 1 1 1,6 M 9.4,10.4 L 13,14"),
            Stroke = new SolidColorBrush(Color.FromArgb(0xFF, 0xCB, 0xB6, 0x84)),
            StrokeThickness = 1.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };
        Grid.SetColumn(lens, 0);
        grid.Children.Add(lens);

        _placeholder = new TextBlock
        {
            Text = "搜索代办或设置…",
            FontFamily = TryRes<FontFamily>("SerifFont"),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0xCB, 0xB6, 0x84)),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        _placeholder.SetValue(Grid.ColumnProperty, 1);
        grid.Children.Add(_placeholder);

        _input = new TextBox
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF0, 0xE4, 0xC8)),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            CaretBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xE8, 0xC9, 0x5A)),
            MaxLength = 40,
        };
        _input.SetValue(Grid.ColumnProperty, 1);
        // 标题栏宿主时必须显式声明可命中，否则点击被 Caption 拖拽带吞掉（architecture 编码约定）
        WindowChrome.SetIsHitTestVisibleInChrome(_input, true);
        _input.TextChanged += (_, _) =>
        {
            _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _clearBtn.Visibility = _input.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            QueryChanged?.Invoke(_input.Text.Trim());
        };
        _input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (_input.Text.Length > 0)
                {
                    _input.Clear();
                }
                else
                {
                    CloseResults();
                }
                EscapePressed?.Invoke();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && HasResults)
            {
                ResultActivated?.Invoke(0);
                e.Handled = true;
            }
            else if (e.Key is Key.Down or Key.Up)
            {
                e.Handled = true; // 预留：多行键盘导航，当前 Enter=首条
            }
        };
        _input.PreviewMouseLeftButtonDown += (_, e) => e.Handled = false;
        grid.Children.Add(_input);

        _clearBtn = new Button
        {
            Content = "✕",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xCB, 0xB6, 0x84)),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        WindowChrome.SetIsHitTestVisibleInChrome(_clearBtn, true);
        _clearBtn.Click += (_, _) => { _input.Clear(); _input.Focus(); };
        _clearBtn.SetValue(Grid.ColumnProperty, 2);
        grid.Children.Add(_clearBtn);

        // ===== 结果弹层 =====
        _resultsHost = new StackPanel();
        _emptyHint = new TextBlock
        {
            Text = "（无匹配结果）",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x9C, 0x85, 0x60)),
            Margin = new Thickness(10, 8, 10, 8),
        };
        var popupBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xFF, 0xFB, 0xF6, 0xE8)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xC9, 0xA2, 0x27)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            MaxHeight = 340,
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new StackPanel { Children = { _resultsHost } } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 16,
                ShadowDepth = 5,
                Direction = 270,
                Opacity = 0.4,
            },
        };
        // 弹层宽度与搜索框一致（320/212 随宿主自动跟）：绑 ActualWidth，移宿改宽后弹层同宽
        popupBorder.SetBinding(WidthProperty, new System.Windows.Data.Binding(nameof(ActualWidth)) { Source = this });
        _popup = new Popup
        {
            Child = popupBorder,
            Placement = PlacementMode.Bottom,
            PlacementTarget = this,
            StaysOpen = true,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
        };
    }

    private static T? TryRes<T>(string key) where T : class => Application.Current?.TryFindResource(key) as T;

    public TextBox InputBox => _input;

    public bool PopupOpen => _popup.IsOpen;

    public bool HasResults => _resultsHost.Children.Count > 0;

    public new void Focus() => _input.Focus();

    /// <summary>聚焦输入框并全选（重按打开时不丢字）。</summary>
    public void FocusSelectAll()
    {
        _input.Focus();
        _input.SelectAll();
    }

    /// <summary>供给结果行并展示弹层；空列表时展示「无匹配」占位。</summary>
    public void SetResults(IReadOnlyList<SearchRow> rows)
    {
        _resultsHost.Children.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var index = i;
            _resultsHost.Children.Add(BuildRow(row, index));
        }
        if (rows.Count == 0)
        {
            _resultsHost.Children.Add(_emptyHint);
        }
        if (!_popup.IsOpen) OpenResults();
    }

    private Border BuildRow(SearchRow row, int index)
    {
        var grid = new Grid { Margin = new Thickness(8, 4, 8, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var group = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xC9, 0xA2, 0x27)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 1, 7, 2),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = row.Group,
                FontSize = 9,
                FontFamily = TryRes<FontFamily>("SerifFont"),
                Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x8A, 0x6A, 0x3F)),
            },
        };
        Grid.SetColumn(group, 0);
        grid.Children.Add(group);

        var title = new TextBlock
        {
            Text = row.Title,
            FontSize = 13,
            FontFamily = TryRes<FontFamily>("HandFont"),
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x33, 0x29, 0x1F)),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);

        var detail = new TextBlock
        {
            Text = row.Detail,
            FontSize = 10,
            FontFamily = TryRes<FontFamily>("SerifFont"),
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x9C, 0x85, 0x60)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        Grid.SetColumn(detail, 2);
        grid.Children.Add(detail);

        var border = new Border
        {
            Child = grid,
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(4, 0, 4, 0),
            Cursor = Cursors.Hand,
            Tag = index,
        };
        border.MouseEnter += (_, _) => border.Background = new SolidColorBrush(Color.FromArgb(0x55, 0xC9, 0xA2, 0x27));
        border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        border.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            ResultActivated?.Invoke(index);
        };
        return border;
    }

    public void OpenResults()
    {
        _popup.IsOpen = true;
    }

    public void CloseResults()
    {
        _popup.IsOpen = false;
    }

    public void ClearQuery()
    {
        _input.Clear();
        CloseResults();
    }
}
