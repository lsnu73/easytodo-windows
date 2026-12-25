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

/// <summary>结果弹层底部的提示行：不参与 ↑/↓ 高亮与 Enter 激活；OnClick 非 null 时可点击。</summary>
public sealed record SearchFooter(string Text, Action? OnClick = null);

/// <summary>
/// 标题栏中央搜索框（easytodo.md 任务1）：纯代码构建（无 XAML，避免视图私有资源作用域坑）。
/// 常驻标题栏（2026-11-23 设置资料卷重构后不再移宿封口）。
/// 行为分模式：待办清单态搜待办项、设置资料卷摊开时搜设置条目——检索逻辑在 MainWindow，本控件只负责输入/结果列表/键盘。
/// 结果弹层 StaysOpen=True + 外部点击自收：按「可视树根非 Window」放行弹层子树（同 INV-012 模式，判定在 MainWindow）。
/// 键盘：↑/↓ 逐条移动高亮、Enter 激活当前高亮项（点击与鼠标悬停同步高亮）——导航键统一走 HandleNavKey，
/// 主窗窗级隧道与弹层隧道都调它，因此焦点不在输入框里也能选；Esc 仍由输入框自己处理（先清字再收弹层）。
/// </summary>
public sealed class TitleSearchBox : Border
{
    private readonly TextBox _input;
    private readonly TextBlock _placeholder;
    private readonly Button _clearBtn;
    private readonly Popup _popup;
    private readonly StackPanel _resultsHost;
    private readonly ScrollViewer _resultsScroll;
    private readonly TextBlock _emptyHint;
    private readonly Border _popupBorder;
    private readonly List<Border> _rowViews = [];
    private double _contentScale = 1;
    private int _selectedIndex = -1;
    private static readonly Brush SelectedRowBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xC9, 0xA2, 0x27));

    /// <summary>输入变化（已 trim，可为空串 = 清空）。</summary>
    public event Action<string>? QueryChanged;

    /// <summary>用户激活某条结果（Enter = 第 0 条；鼠标点击 = 对应行）。</summary>
    public event Action<int>? ResultActivated;

    /// <summary>输入框内按 Esc：主窗用来收弹层而不触发全局 Esc 链。</summary>
    public event Action? EscapePressed;

    public TitleSearchBox()
    {
        Width = 320;
        Height = 28;
        CornerRadius = new CornerRadius(4);
        Background = new SolidColorBrush(Color.FromArgb(0x73, 0x00, 0x00, 0x00));
        BorderBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x8C, 0x6B, 0x3D));
        BorderThickness = new Thickness(1);
        VerticalAlignment = VerticalAlignment.Center;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        // 标题栏宿主时整框都在 Caption 拖拽带内：本体也必须声明可命中，否则点框内空白处会拖动窗口
        WindowChrome.SetIsHitTestVisibleInChrome(this, true);

        var grid = new Grid { Margin = new Thickness(10, 0, 8, 0) };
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
            Text = "搜索待办或设置…",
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
            // ↑/↓ 与 Enter 走 HandleNavKey（窗级隧道 + 弹层隧道），不在这里重复处理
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

        _input.TextChanged += (_, _) =>
        {
            _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _clearBtn.Visibility = _input.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            QueryChanged?.Invoke(_input.Text.Trim());
        };

        // ===== 结果弹层 =====
        _resultsHost = new StackPanel();
        _emptyHint = new TextBlock
        {
            Text = "（无匹配结果）",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x9C, 0x85, 0x60)),
            Margin = new Thickness(10, 8, 10, 8),
        };
        _resultsScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Children = { _resultsHost } },
        };
        var popupBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xFF, 0xFB, 0xF6, 0xE8)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xC9, 0xA2, 0x27)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            MaxHeight = 340,
            Child = _resultsScroll,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 16,
                ShadowDepth = 5,
                Direction = 270,
                Opacity = 0.4,
            },
        };
        _popupBorder = popupBorder;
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
        // 弹层是独立 HWND：键盘焦点一旦落进弹层，主窗的窗级隧道就够不到，这里自挂一份导航处理
        popupBorder.PreviewKeyDown += (_, e) =>
        {
            if (HandleNavKey(e.Key)) e.Handled = true;
        };
    }

    /// <summary>↑/↓ 逐条移动高亮、Enter 激活当前高亮项；命中返回 true。
    /// 由主窗窗级 PreviewKeyDown 与弹层隧道共同调用，所以焦点在输入框、弹层或别处都能导航。</summary>
    public bool HandleNavKey(Key key)
    {
        if (!_popup.IsOpen || _rowViews.Count == 0) return false;
        if (key is Key.Down or Key.Up)
        {
            var dir = key == Key.Down ? 1 : -1;
            _selectedIndex = _selectedIndex < 0
                ? (dir > 0 ? 0 : _rowViews.Count - 1)
                : Math.Clamp(_selectedIndex + dir, 0, _rowViews.Count - 1);
            RepaintSelection();
            return true;
        }
        if (key == Key.Enter)
        {
            ResultActivated?.Invoke(Math.Clamp(_selectedIndex, 0, _rowViews.Count - 1));
            return true;
        }
        return false;
    }

    private static T? TryRes<T>(string key) where T : class => Application.Current?.TryFindResource(key) as T;

    /// <summary>切换占位文案（设置资料卷打开时主窗把提示切为「搜设置项…」）。</summary>
    public void SetPlaceholder(string text) => _placeholder.Text = text;

    public TextBox InputBox => _input;

    /// <summary>弹层随主窗界面缩放（Popup 是独立 HWND，不继承主窗 LayoutTransform）。</summary>
    public double ContentScale
    {
        get => _contentScale;
        set
        {
            _contentScale = value > 0 ? value : 1;
            _popupBorder.LayoutTransform = new ScaleTransform(_contentScale, _contentScale);
        }
    }

    public bool PopupOpen => _popup.IsOpen;

    public bool HasResults => _resultsHost.Children.Count > 0;

    public new void Focus() => _input.Focus();

    /// <summary>聚焦输入框并全选（重按打开时不丢字）。</summary>
    public void FocusSelectAll()
    {
        _input.Focus();
        _input.SelectAll();
    }

    /// <summary>供给结果行并展示弹层；空列表时展示「无匹配」占位；footers 渲染在结果下方且不可被键盘选中。</summary>
    public void SetResults(IReadOnlyList<SearchRow> rows, IReadOnlyList<SearchFooter>? footers = null)
    {
        _resultsHost.Children.Clear();
        _rowViews.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var index = i;
            var view = BuildRow(row, index);
            _rowViews.Add(view);
            _resultsHost.Children.Add(view);
        }
        if (rows.Count == 0)
        {
            _resultsHost.Children.Add(_emptyHint);
        }
        if (footers is not null)
        {
            foreach (var footer in footers) _resultsHost.Children.Add(BuildFooter(footer));
        }
        _selectedIndex = rows.Count > 0 ? 0 : -1;
        RepaintSelection();
        if (!_popup.IsOpen) OpenResults();
    }

    /// <summary>高亮当前选中行并滚到可视区（↑/↓ 与鼠标悬停共用）。</summary>
    private void RepaintSelection()
    {
        for (var i = 0; i < _rowViews.Count; i++)
            _rowViews[i].Background = i == _selectedIndex ? SelectedRowBrush : Brushes.Transparent;
        if (_selectedIndex >= 0 && _selectedIndex < _rowViews.Count)
            _rowViews[_selectedIndex].BringIntoView();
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
            FontFamily = TryRes<FontFamily>("ReadableFont"),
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
        border.MouseEnter += (_, _) =>
        {
            if (!_popup.IsOpen) return;
            _selectedIndex = index;
            RepaintSelection();
        };
        border.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            ResultActivated?.Invoke(index);
        };
        return border;
    }

    private static Border BuildFooter(SearchFooter footer)
    {
        var border = new Border
        {
            Background = Brushes.Transparent,
            Margin = new Thickness(10, 2, 10, 6),
            Child = new TextBlock
            {
                Text = footer.Text,
                FontSize = 10,
                FontFamily = TryRes<FontFamily>("SerifFont"),
                Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x9C, 0x85, 0x60)),
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
        };
        if (footer.OnClick is { } onClick)
        {
            border.Cursor = Cursors.Hand;
            border.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                onClick();
            };
        }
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
