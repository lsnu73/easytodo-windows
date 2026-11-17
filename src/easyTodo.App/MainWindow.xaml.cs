using Path = System.Windows.Shapes.Path;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using easyTodo.App.ViewModels;
using easyTodo.Core.Models;
using easyTodo.Core.TimeParsing;
using easyTodo.App.Views;
using easyTodo.Core.Sync;
using CommunityToolkit.Mvvm.Messaging;

namespace easyTodo.App;

/// <summary>
/// 纸堆主窗（交互模型一比一复刻）：桌面 + 七张纸（纸堆/中央两态）+ 详情纸 + 铜牌/提示/撤销纸条。
/// 布局引擎 = 交互模型 layout() 的 WPF 移植（SLOTS 槽位 + 中央位移 + 详情联动）。
/// </summary>
public partial class MainWindow : Window
{
    private readonly TaskListViewModel _vm;
    private readonly CanvasViewModel _canvas;
    private static readonly (double X, double Y, double Rot, double Scale)[] Slots =
    [
        (-.36, -.20, -14, .60),
        (.34, -.30, 10, .57),
        (-.40, .10, -7, .62),
        (.40, .06, 13, .60),
        (-.34, .68, 7, .58),
        (.34, .68, -11, .59),
        (0, -.27, 4, .52),
    ];

    private Guid? _lastDeletedId;

    public MainWindow(TaskListViewModel vm, CanvasViewModel canvas)
    {
        InitializeComponent();
        _vm = vm;
        _canvas = canvas;
        _vm.LayoutInvalidated += ApplyLayout;
        _vm.ListRefreshed += OnListRefreshed;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TaskListViewModel.SnackText) or nameof(TaskListViewModel.SnackVisible))
                UpdateSnack();
        };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TaskListViewModel.AddInput))
                UpdateAddPreview();
        };
        DetailPaper.DetailRequested += OnDetailAction;
        Loaded += (_, _) => { ApplyLayout(); RefreshAllSheets(); };
        SizeChanged += (_, _) => ApplyLayout();
        RefreshAllSheets();
    }

    /// <summary>托盘常驻：关主窗 = 隐藏（除非应用正在退出）。</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.IsExiting)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private SheetView? SheetFor(SheetViewId id) => id switch
    {
        SheetViewId.Today => SheetToday,
        SheetViewId.Tomorrow => SheetTomorrow,
        SheetViewId.Week => SheetWeek,
        SheetViewId.Calendar => SheetCalendar,
        SheetViewId.Canvas => SheetCanvas,
        SheetViewId.Done => SheetDone,
        SheetViewId.Trash => SheetTrash,
        _ => null,
    };

    private static readonly SheetViewId[] ViewOrder =
        [SheetViewId.Today, SheetViewId.Tomorrow, SheetViewId.Week, SheetViewId.Calendar, SheetViewId.Canvas, SheetViewId.Done, SheetViewId.Trash];

    private static string KeyOf(SheetViewId id) => id switch
    {
        SheetViewId.Today => "today",
        SheetViewId.Tomorrow => "tomorrow",
        SheetViewId.Week => "week",
        SheetViewId.Calendar => "calendar",
        SheetViewId.Canvas => "canvas",
        SheetViewId.Done => "done",
        SheetViewId.Trash => "trash",
        _ => "",
    };

    // ===== 布局引擎（HTML layout() 移植） =====
    private void ApplyLayout()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var detailOpen = _vm.DetailOpen;

        // 桌面装饰（HTML .stain/.pencil 相对定位）
        Canvas.SetLeft(DecorStain1, w * 0.07);
        Canvas.SetTop(DecorStain1, h * 0.64);
        Canvas.SetLeft(DecorStain2, w * 0.90);
        Canvas.SetTop(DecorStain2, h * 0.14);
        Canvas.SetLeft(DecorPencil, w * 0.52);
        Canvas.SetTop(DecorPencil, h * 0.955);

        var sc = Math.Min(1, Math.Min((h - 190) / 521.0, (w - 320) / 620.0));
        if (sc < 0.1) sc = 0.1;

        for (var i = 0; i < ViewOrder.Length; i++)
        {
            var sheet = SheetFor(ViewOrder[i]);
            if (sheet is null) continue;
            var isCenter = ViewOrder[i] == _vm.CurrentView;
            sheet.IsCenter = isCenter;
            Panel.SetZIndex(sheet, isCenter ? 30 : 10 + i);

            double x, y, r, s;
            if (isCenter)
            {
                (x, y, r, s) = detailOpen ? (-w * .17, h * .01, -1.6, .95) : (0, 0, 0, sc);
            }
            else
            {
                var sl = Slots[i];
                x = sl.X * w;
                y = sl.Y * h;
                r = sl.Rot;
                s = sl.Scale;
                var cw = 620 * (detailOpen ? .95 : sc);
                var ch = 520 * (detailOpen ? .95 : sc);
                if (sl.Y <= -.15)
                    y = Math.Max(Math.Min(y, -(ch / 2 + 34)), -h / 2 + 30);
                else if (sl.Y >= .4)
                    y = Math.Min(Math.Max(y, ch / 2 + 34), h / 2 - 26);
                else
                    x = x < 0 ? Math.Min(x, -(cw / 2 + 46)) : Math.Max(x, cw / 2 + 46);
            }

            sheet.Width = 620;
            sheet.Height = 520;
            Canvas.SetLeft(sheet, w / 2 + x - 310);
            Canvas.SetTop(sheet, h / 2 + y - 260);
            sheet.RenderTransform = new TransformGroup
            {
                Children = [new RotateTransform(r), new ScaleTransform(s, s)],
            };
            sheet.RenderTransformOrigin = new Point(0.5, 0.5);
            sheet.Opacity = 1;
        }

        // 详情纸
        if (detailOpen)
        {
            Canvas.SetLeft(DetailPaper, w / 2 + w * .235 - 196);
            Canvas.SetTop(DetailPaper, h / 2 + h * .02 - 260);
            DetailPaper.RenderTransform = new TransformGroup { Children = [new RotateTransform(1.1)] };
            DetailPaper.RenderTransformOrigin = new Point(0.5, 0.5);
            DetailPaper.Opacity = 1;
            DetailPaper.IsHitTestVisible = true;
            Panel.SetZIndex(DetailPaper, 40);
        }
        else
        {
            Canvas.SetLeft(DetailPaper, w / 2 + w * .75 - 196);
            Canvas.SetTop(DetailPaper, h / 2 + h * .1 - 260);
            DetailPaper.RenderTransform = new TransformGroup { Children = [new RotateTransform(10)] };
            DetailPaper.RenderTransformOrigin = new Point(0.5, 0.5);
            DetailPaper.Opacity = 0;
            DetailPaper.IsHitTestVisible = false;
            Panel.SetZIndex(DetailPaper, 5);
        }
    }

    // ===== 页身构建（HTML body()/item()/listBody() 移植） =====
    private void OnListRefreshed() => Dispatcher.Invoke(RefreshAllSheets);

    private void RefreshAllSheets()
    {
        UpdateHeaders();
        BuildBodies();
        ApplyLayout();
    }

    private void UpdateHeaders()
    {
        var now = DateTimeOffset.Now;
        var counts = _vm.PreviewCounts;

        for (var i = 0; i < ViewOrder.Length; i++)
        {
            var sheet = SheetFor(ViewOrder[i]);
            if (sheet is null) continue;
            var v = ViewOrder[i];
            var isCenter = v == _vm.CurrentView;

            (string Num, string Title, string Sub, string Count)? head = null;
            var suffix = "项";
            switch (v)
            {
                case SheetViewId.Today:
                case SheetViewId.Tomorrow:
                {
                    var d = now.AddDays(v == SheetViewId.Today ? 0 : 1);
                    var we = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                    head = ($"{d.Day}", v == SheetViewId.Today ? "今天" : "明天",
                        $"{d.Month} 月 · 星期{Wd(d)} · {d.Year}", $"{counts.GetValueOrDefault(v)} 项");
                    _ = we;
                    sheet.ApplyTexts(counts.GetValueOrDefault(v), suffix, head, !we);
                    break;
                }
                case SheetViewId.Week:
                    suffix = "项";
                    head = ("7", "近 7 天", "今天起一周", $"{counts.GetValueOrDefault(v)} 项");
                    sheet.ApplyTexts(counts.GetValueOrDefault(v), suffix, head, false);
                    break;
                case SheetViewId.Calendar:
                    sheet.ApplyTexts(counts.GetValueOrDefault(v), suffix, ("历", "日历", "按月翻阅", $"{counts.GetValueOrDefault(v)} 项"), false);
                    break;
                case SheetViewId.Canvas:
                    sheet.ApplyTexts(counts.GetValueOrDefault(v), "张", ("布", "画布", "连线定父子", $"{counts.GetValueOrDefault(v)} 张"), false);
                    break;
                case SheetViewId.Done:
                    head = ("✓", "已完成", "走过的路都算数", $"{counts.GetValueOrDefault(v)} 项");
                    sheet.ApplyTexts(counts.GetValueOrDefault(v), suffix, head, true);
                    break;
                case SheetViewId.Trash:
                    head = ("篓", "已删除", "30 天内可恢复", $"{counts.GetValueOrDefault(v)} 项");
                    sheet.ApplyTexts(counts.GetValueOrDefault(v), suffix, head, false);
                    break;
            }

            sheet.ApplyCalendarHead(v == SheetViewId.Calendar);
        }
    }

    private static string Wd(DateTimeOffset d) => d.DayOfWeek switch
    {
        DayOfWeek.Sunday => "日", DayOfWeek.Monday => "一", DayOfWeek.Tuesday => "二",
        DayOfWeek.Wednesday => "三", DayOfWeek.Thursday => "四", DayOfWeek.Friday => "五",
        _ => "六",
    };

    private void BuildBodies()
    {
        foreach (var v in ViewOrder)
        {
            var sheet = SheetFor(v);
            if (sheet is null || v != _vm.CurrentView) continue;

            switch (v)
            {
                case SheetViewId.Today:
                case SheetViewId.Tomorrow:
                case SheetViewId.Week:
                case SheetViewId.Done:
                case SheetViewId.Trash:
                    sheet.SetBody(BuildListBody(v), BuildAddBar(v));
                    break;
                case SheetViewId.Calendar:
                    sheet.SetBody(BuildCalendarBody());
                    break;
                case SheetViewId.Canvas:
                    sheet.SetBody(BuildCanvasBody());
                    break;
            }
        }
    }

    private FrameworkElement BuildListBody(SheetViewId view)
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 4, 0, 8) };
        var panel = new StackPanel { Margin = new Thickness(26, 4, 16, 0) };
        scroll.Content = panel;

        var items = _vm.Items;
        var trash = view == SheetViewId.Trash;

        if (view == SheetViewId.Week)
        {
            string? lastGroup = null;
            foreach (var item in items)
            {
                var group = _vm.WeekGroups.GetValueOrDefault(item.Id);
                if (group != lastGroup)
                {
                    lastGroup = group;
                    panel.Children.Add(BuildGroupHeader(group ?? ""));
                }
                panel.Children.Add(BuildItemRow(item, trash));
            }
        }
        else
        {
            foreach (var item in items)
                panel.Children.Add(BuildItemRow(item, trash));

            if (view == SheetViewId.Today && _vm.UndatedItems.Count > 0)
            {
                panel.Children.Add(BuildGroupHeader("随时 · 未定时"));
                foreach (var item in _vm.UndatedItems)
                    panel.Children.Add(BuildItemRow(item, trash: false));
            }
        }

        if (items.Count == 0 && (view != SheetViewId.Today || _vm.UndatedItems.Count == 0))
        {
            var (icon, text) = view switch
            {
                SheetViewId.Today => ("☕", "今天暂无安排，写下第一件事"),
                SheetViewId.Tomorrow => ("🌙", "明天还没有安排"),
                SheetViewId.Week => ("🍃", "近 7 天清清静静"),
                SheetViewId.Done => ("🏅", "还没有完成的任务"),
                SheetViewId.Trash => ("🧺", "回收站是空的"),
                _ => ("☕", "暂无内容"),
            };
            var empty = new StackPanel { Margin = new Thickness(16, 40, 16, 16), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(new TextBlock { Text = icon, FontSize = 30, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center });
            empty.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = (FontFamily)FindResource("SerifFont"),
                FontSize = 12,
                Foreground = (Brush)FindResource("Ink3Brush"),
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            panel.Children.Add(empty);
        }

        return scroll;
    }

    private FrameworkElement BuildGroupHeader(string text)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Ink2Brush"),
            Margin = new Thickness(4, 12, 4, 2),
        };
        return tb;
    }

    private FrameworkElement BuildItemRow(TaskItemViewModel item, bool trash)
    {
        var row = new Border
        {
            Padding = new Thickness(6, 8, 6, 8),
            CornerRadius = new CornerRadius(6),
            Cursor = Cursors.Hand,
            Margin = new Thickness(0, 0, 0, 1),
            Background = Brushes.Transparent,
            Tag = item,
        };
        row.MouseLeftButtonDown += OnItemClick;
        row.MouseEnter += (s, _) => row.Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xC9, 0xA2, 0x27));
        row.MouseLeave += (s, _) => row.Background = Brushes.Transparent;

        var panel = new StackPanel { Orientation = Orientation.Horizontal };

        // 完成圆（.ck）：点击切换完成态
        var ck = new Border
        {
            Width = 21,
            Height = 21,
            Margin = new Thickness(0, 2, 10, 0),
            Cursor = Cursors.Hand,
            CornerRadius = new CornerRadius(11),
            Background = item.IsDone ? (Brush)FindResource("GreenBrush") : new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(2),
            BorderBrush = item.IsDone ? (Brush)FindResource("GreenBrush") : (Brush)FindResource("Ink2Brush"),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = item.IsDone ? "✓" : "",
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        ck.MouseLeftButtonDown += OnToggleClick;
        panel.Children.Add(ck);

        // 标题 + 芯片
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var title = new TextBlock
        {
            Text = item.Title,
            FontFamily = (FontFamily)FindResource("HandFont"),
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
        };
        if (item.IsDone)
        {
            title.Foreground = (Brush)FindResource("Ink3Brush");
            title.TextDecorations = new TextDecorationCollection
            {
                new TextDecoration
                {
                    Location = TextDecorationLocation.Strikethrough,
                    Pen = new Pen((Brush)FindResource("RedBrush"), 1),
                },
            };
        }
        body.Children.Add(title);

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        foreach (var chip in item.Chips)
            chips.Children.Add(BuildChip(chip));
        body.Children.Add(chips);

        panel.Children.Add(body);

        // 删除/恢复按钮（悬停显示）
        var tx = new Button
        {
            Content = trash ? "↩" : "✕",
            Width = 24,
            Height = 24,
            Margin = new Thickness(6, 2, 0, 0),
            Cursor = Cursors.Hand,
            Tag = item,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = (Brush)FindResource("Ink3Brush"),
            FontSize = 12,
        };
        tx.Click += trash ? OnRestoreClick : OnDeleteClick;
        panel.Children.Add(tx);

        row.Child = panel;
        return row;
    }

    private FrameworkElement BuildChip(ChipViewModel chip)
    {
        var color = chip.Kind switch
        {
            "time" => (Brush)FindResource("BlueBrush"),
            "rem" => new SolidColorBrush(Color.FromRgb(0xa8, 0x64, 0x1a)),
            "rep" => (Brush)FindResource("GreenBrush"),
            "step" => (Brush)FindResource("RedBrush"),
            _ => (Brush)FindResource("Ink3Brush"),
        };
        var border = new Border
        {
            Padding = new Thickness(8, 1, 8, 1),
            Margin = new Thickness(0, 0, 5, 0),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            BorderBrush = color,
            Background = new SolidColorBrush(Color.FromArgb(0x14, 0xa5, 0x94, 0x7c)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        border.Child = new TextBlock
        {
            Text = chip.Text,
            FontSize = 10,
            Foreground = color,
        };
        return border;
    }

    private FrameworkElement BuildAddBar(SheetViewId view)
    {
        if (view is not (SheetViewId.Today or SheetViewId.Tomorrow or SheetViewId.Week))
            return new Border { Height = 0 };

        var bar = new Border
        {
            BorderBrush = (Brush)FindResource("Ink3Brush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10, 16, 10),
            Background = new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)),
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };

        // 解析预览芯片（pchip）
        var preview = new TextBlock
        {
            Name = "AddPreviewChip",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 10,
            Foreground = (Brush)FindResource("BlueBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            MaxWidth = 420,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = _vm.AddPreviewVisible ? Visibility.Visible : Visibility.Collapsed,
            Text = _vm.AddPreview ?? "",
        };
        panel.Children.Add(preview);
        _previewChip = preview;

        var input = new TextBox
        {
            FontFamily = (FontFamily)FindResource("HandFont"),
            FontSize = 15,
            MaxLength = 60,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(4, 7, 4, 7),
            BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = (Brush)FindResource("BrassBrush"),
            Background = Brushes.Transparent,
        };
        input.SetBinding(TextBox.TextProperty, new System.Windows.Data.Binding
        {
            Source = _vm,
            Path = new PropertyPath(nameof(TaskListViewModel.AddInput)),
            Mode = System.Windows.Data.BindingMode.TwoWay,
            UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged,
        });
        input.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && _vm.AddInput.Trim().Length > 0)
            {
                await _vm.AddFromInputAsync();
                input.Focus();
            }
        };
        panel.Children.Add(input);
        _addInputBox = input;

        var addBtn = new Button
        {
            Content = "记下",
            Style = (Style)FindResource("BrassBtn"),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        addBtn.Click += async (_, _) => await _vm.AddFromInputAsync();
        panel.Children.Add(addBtn);

        bar.Child = panel;
        return bar;
    }

    private TextBlock? _previewChip;
    private TextBox? _addInputBox;

    // ===== 日历（台历形态，HTML calBody() 移植） =====
    private int _calMonthOffset;
    private DateTime _calSelected = DateTime.Today;

    private FrameworkElement BuildCalendarBody()
    {
        var root = new StackPanel { Margin = new Thickness(26, 6, 18, 14) };

        // 月份导航（calnav）
        var baseMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(_calMonthOffset);
        var nav = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 8),
        };
        var prevBtn = RoundNavButton("‹", () => { _calMonthOffset--; RefreshAllSheets(); });
        var nextBtn = RoundNavButton("›", () => { _calMonthOffset++; RefreshAllSheets(); });
        var monthLabel = new TextBlock
        {
            Text = baseMonth.Year + " 年 " + baseMonth.Month + " 月",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontWeight = FontWeights.Black,
            FontSize = 18,
            Foreground = (Brush)FindResource("RedBrush"),
            Margin = new Thickness(14, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        nav.Children.Add(prevBtn);
        nav.Children.Add(monthLabel);
        nav.Children.Add(nextBtn);
        root.Children.Add(nav);

        // 月格（cgrid）
        var grid = new UniformGrid { Columns = 7 };
        var white = (Brush)FindResource("WhiteBrush");
        var cellBorder = new SolidColorBrush(Color.FromArgb(0x38, 0x8a, 0x6d, 0x1a));

        string[] weekdays = { "一", "二", "三", "四", "五", "六", "日" };
        for (var i = 0; i < 7; i++)
        {
            grid.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xf6, 0xf0, 0xe2)),
                BorderBrush = cellBorder,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = weekdays[i],
                    FontFamily = (FontFamily)FindResource("SerifFont"),
                    FontWeight = FontWeights.Bold,
                    FontSize = 10,
                    Foreground = i >= 5 ? (Brush)FindResource("RedBrush") : (Brush)FindResource("Ink2Brush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                Height = 24,
            });
        }

        var firstOffset = ((int)baseMonth.DayOfWeek + 6) % 7;
        var dimBrush = new SolidColorBrush(Color.FromRgb(0xf3, 0xed, 0xde));
        for (var i = 0; i < firstOffset; i++)
            grid.Children.Add(new Border { Background = dimBrush, Height = 58, BorderBrush = cellBorder, BorderThickness = new Thickness(1) });

        var days = DateTime.DaysInMonth(baseMonth.Year, baseMonth.Month);
        for (var d = 1; d <= days; d++)
        {
            var date = new DateTime(baseMonth.Year, baseMonth.Month, d);
            var dayTasks = _vm.TasksDueOn(date);
            var isWeekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var isToday = date == DateTime.Today;
            var isSelected = date.Date == _calSelected.Date;

            var cell = new Border
            {
                Background = white,
                BorderBrush = cellBorder,
                BorderThickness = new Thickness(1),
                Height = 58,
                Cursor = Cursors.Hand,
                Tag = date,
            };
            cell.MouseLeftButtonDown += OnCalDayClick;

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var numBorder = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = d.ToString(),
                    FontFamily = (FontFamily)FindResource("SerifFont"),
                    FontWeight = isToday ? FontWeights.Black : FontWeights.Bold,
                    FontSize = 13,
                    Foreground = isToday || isWeekend ? (Brush)FindResource("RedBrush") : (Brush)FindResource("InkBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            if (isToday)
            {
                numBorder.BorderBrush = (Brush)FindResource("RedBrush");
                numBorder.BorderThickness = new Thickness(2);
            }
            stack.Children.Add(numBorder);

            var dots = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
                Height = 4,
            };
            foreach (var t in dayTasks.Take(4))
            {
                dots.Children.Add(new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Margin = new Thickness(1, 0, 0, 0),
                    Fill = t.Status == TaskStatus.Completed
                        ? (Brush)FindResource("GreenBrush")
                        : (Brush)FindResource("BlueBrush"),
                });
            }
            stack.Children.Add(dots);
            cell.Child = stack;
            if (isSelected) cell.Background = new SolidColorBrush(Color.FromArgb(0x24, 0x2f, 0x5d, 0x8a));
            grid.Children.Add(cell);
        }

        root.Children.Add(grid);

        // 选中日详情（dgroup + item 复用）
        var selHeader = new TextBlock
        {
            Text = _calSelected.Month + " 月 " + _calSelected.Day + " 日 · 周" + Wd(new DateTimeOffset(_calSelected)),
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Ink2Brush"),
            Margin = new Thickness(4, 12, 4, 2),
        };
        root.Children.Add(selHeader);

        var selTasks = _vm.TasksDueOn(_calSelected);
        if (selTasks.Count == 0)
        {
            root.Children.Add(new TextBlock
            {
                Text = "这一天没有安排",
                FontFamily = (FontFamily)FindResource("SerifFont"),
                FontSize = 12,
                Foreground = (Brush)FindResource("Ink3Brush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 16, 0, 0),
            });
        }
        else
        {
            foreach (var t in selTasks)
            {
                var itemVm = new TaskItemViewModel(t);
                itemVm.RefreshChips(new DateTimeOffset(_calSelected), "local");
                root.Children.Add(BuildItemRow(itemVm, trash: false));
            }
        }

        return root;
    }

    private static readonly Brush WhiteNav = new SolidColorBrush(Color.FromRgb(0xff, 0xff, 0xff));

    private Button RoundNavButton(string content, Action onClick)
    {
        var btn = new Button
        {
            Content = content,
            Width = 28,
            Height = 28,
            FontSize = 14,
            Cursor = Cursors.Hand,
            Foreground = (Brush)FindResource("RedBrush"),
            Background = WhiteNav,
            BorderBrush = (Brush)FindResource("RedBrush"),
            BorderThickness = new Thickness(1),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void OnCalDayClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border { Tag: DateTime date })
        {
            _calSelected = date;
            RefreshAllSheets();
        }
    }

    // ===== 画布（HTML cvBody/board 移植）：点状网格、卡片拖动、铜点连线、断开、放置面板 =====
    private Canvas? _canvasCardLayer;
    private Canvas? _canvasLinkLayer;
    private Canvas? _canvasBoard;
    private TextBlock? _canvasEmptyHint;
    private Guid? _connectingFrom;
    private Path? _tempPath;
    private (CanvasCardViewModel Card, Point Offset, Border Element)? _cardDrag;
    private bool _canvasPickerOpen;
    private Dictionary<Guid, (double X, double Y)> _cardPositions = new();

    private FrameworkElement BuildCanvasBody()
    {
        var root = new Grid { Margin = new Thickness(22, 6, 22, 12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // 工具条（cvbar）
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8) };
        var placeBtn = new Button { Content = "＋ 放置任务", Style = (Style)FindResource("BrassBtn"), Padding = new Thickness(12, 5, 12, 5) };
        placeBtn.Click += (_, _) => ShowCanvasPicker();
        var resetBtn = new Button { Content = "重置布局", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0) };
        resetBtn.Click += (_, _) => { _canvas.ResetLayout(560, 380); RebuildCanvas(); ShowSnackLocal("布局已重置"); };
        var hint = new TextBlock
        {
            Text = "拖卡片摆位 · 拖铜点连线定父子 · 点连线断开 · 空格放置",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 10,
            Foreground = (Brush)FindResource("Ink2Brush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        bar.Children.Add(placeBtn);
        bar.Children.Add(resetBtn);
        bar.Children.Add(hint);
        Grid.SetRow(bar, 0);
        root.Children.Add(bar);

        // 画板（board：点状网格背景）
        var board = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = DotGridBrush(),
            ClipToBounds = true,
        };
        Grid.SetRow(board, 1);
        root.Children.Add(board);

        _canvasBoard = new Canvas();
        board.Child = _canvasBoard;

        _canvasLinkLayer = new Canvas { IsHitTestVisible = true };
        _canvasCardLayer = new Canvas();
        _canvasEmptyHint = new TextBlock
        {
            Text = "按 空格 或「＋ 放置任务」\n把待办放到这张纸上",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 12,
            Foreground = (Brush)FindResource("Ink3Brush"),
            TextAlignment = TextAlignment.Center,
        };

        RebuildCanvas();
        return root;
    }

    private Brush DotGridBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing
        {
            Brush = (Brush)FindResource("WhiteBrush"),
            Geometry = Geometry.Parse("M0,0 H20 V20 H0 Z"),
        });
        group.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(Color.FromArgb(0x40, 0x2f, 0x5d, 0x8a)),
            Geometry = new EllipseGeometry(new Point(1, 1), 1.4, 1.4),
        });
        return new DrawingBrush
        {
            Drawing = group,
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 20, 20),
            ViewportUnits = BrushMappingMode.Absolute,
        };
    }

    private void RebuildCanvas()
    {
        if (_canvasCardLayer is null || _canvasLinkLayer is null || _canvasBoard is null) return;
        _canvasCardLayer.Children.Clear();
        _canvasLinkLayer.Children.Clear();
        _cardPositions.Clear();

        // 空画布提示
        if (_canvasBoard.Children.Contains(_canvasEmptyHint!))
            _canvasBoard.Children.Remove(_canvasEmptyHint!);
        if (_canvas.Cards.Count == 0)
        {
            Canvas.SetLeft(_canvasEmptyHint!, 200);
            Canvas.SetTop(_canvasEmptyHint!, 160);
            _canvasBoard.Children.Add(_canvasEmptyHint!);
        }

        foreach (var card in _canvas.Cards)
            _cardPositions[card.TaskId] = (card.X, card.Y);

        // 连线（父右缘 → 子左缘，贝塞尔）
        foreach (var link in _canvas.Links)
        {
            if (!_cardPositions.TryGetValue(link.FromId, out var from) || !_cardPositions.TryGetValue(link.ToId, out var to)) continue;
            var x1 = from.X + 158;
            var y1 = from.Y + 31;
            var x2 = Math.Max(3, to.X - 3);
            var y2 = to.Y + 31;
            var dx = Math.Max(30, Math.Abs(x2 - x1) * 0.45);
            var pathData = Geometry.Parse($"M{x1},{y1} C{x1 + dx},{y1} {x2 - dx},{y2} {x2},{y2}");

            var hit = new Path
            {
                Data = pathData,
                Stroke = Brushes.Transparent,
                StrokeThickness = 14,
                Cursor = Cursors.Hand,
                Tag = link,
            };
            hit.MouseLeftButtonDown += OnCanvasLinkClick;
            _canvasLinkLayer.Children.Add(hit);

            var visible = new Path
            {
                Data = pathData,
                Stroke = new SolidColorBrush(Color.FromRgb(0x8a, 0x7a, 0x66)),
                StrokeThickness = 2,
                IsHitTestVisible = false,
            };
            _canvasLinkLayer.Children.Add(visible);
        }

        // 卡片 + 右缘铜点
        foreach (var card in _canvas.Cards)
        {
            var border = BuildCanvasCard(card);
            _canvasCardLayer.Children.Add(border);

            var port = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = (Brush)FindResource("BrassButton"),
                Stroke = new SolidColorBrush(Color.FromRgb(0x5f, 0x4b, 0x10)),
                StrokeThickness = 1.5,
                Cursor = Cursors.Cross,
                Tag = card,
                ToolTip = "拖到子任务上建立连线",
            };
            port.MouseLeftButtonDown += OnCanvasPortDown;
            Canvas.SetLeft(port, card.X + 158 - 7);
            Canvas.SetTop(port, card.Y + 31 - 7);
            _canvasCardLayer.Children.Add(port);
        }
    }

    private Border BuildCanvasCard(CanvasCardViewModel card)
    {
        var grid = new Grid();
        var title = new TextBlock
        {
            Text = card.Title,
            FontFamily = (FontFamily)FindResource("HandFont"),
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 132,
            Foreground = (Brush)FindResource("InkBrush"),
        };
        var status = new TextBlock
        {
            Text = card.StatusText,
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 0),
            Foreground = card.IsFree ? (Brush)FindResource("GreenBrush") : (Brush)FindResource("Ink2Brush"),
        };
        var close = new Button
        {
            Content = "✕",
            Width = 17,
            Height = 17,
            FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = (Brush)FindResource("Ink3Brush"),
            Cursor = Cursors.Hand,
            ToolTip = "从画布移除（任务保留）",
            Tag = card,
        };
        close.Click += OnCanvasCardRemove;
        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(status);
        grid.Children.Add(stack);
        grid.Children.Add(close);

        var border = new Border
        {
            Width = 158,
            Padding = new Thickness(11, 8, 11, 8),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1.5),
            BorderBrush = card.IsFree ? (Brush)FindResource("GreenBrush") : (Brush)FindResource("Ink3Brush"),
            Background = card.IsFree
                ? new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1),
                    GradientStops =
                    {
                        new GradientStop(Color.FromRgb(0xea, 0xf5, 0xee), 0),
                        new GradientStop(Color.FromRgb(0xd8, 0xec, 0xdf), 1),
                    },
                }
                : (Brush)FindResource("PaperGradient"),
            Cursor = Cursors.Hand,
            Tag = card,
            Child = grid,
            Effect = new DropShadowEffect { BlurRadius = 9, ShadowDepth = 4, Opacity = 0.22 },
        };

        Canvas.SetLeft(border, card.X);
        Canvas.SetTop(border, card.Y);
        border.MouseLeftButtonDown += OnCanvasCardDragStart;
        border.MouseMove += OnCanvasCardDragMove;
        border.MouseLeftButtonUp += OnCanvasCardDragEnd;
        return border;
    }

    private void OnCanvasCardDragStart(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border { Tag: CanvasCardViewModel card } el) return;
        var pos = e.GetPosition(_canvasBoard);
        _cardDrag = (card, new Point(pos.X - card.X, pos.Y - card.Y), el);
        el.CaptureMouse();
        e.Handled = true;
    }

    private void OnCanvasCardDragMove(object sender, MouseEventArgs e)
    {
        if (_cardDrag is not { } drag || _canvasBoard is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(_canvasBoard);
        var x = Math.Max(2, Math.Min(pos.X - drag.Offset.X, _canvasBoard.ActualWidth - 160));
        var y = Math.Max(2, Math.Min(pos.Y - drag.Offset.Y, _canvasBoard.ActualHeight - 66));
        Canvas.SetLeft(drag.Element, x);
        Canvas.SetTop(drag.Element, y);
        _cardPositions[drag.Card.TaskId] = (x, y);
        RedrawCanvasLinks();
        e.Handled = true;
    }

    /// <summary>拖动中只重画连线（卡片位置以 _cardPositions 为准）。</summary>
    private void RedrawCanvasLinks()
    {
        if (_canvasLinkLayer is null) return;
        _canvasLinkLayer.Children.Clear();
        foreach (var link in _canvas.Links)
        {
            if (!_cardPositions.TryGetValue(link.FromId, out var from) || !_cardPositions.TryGetValue(link.ToId, out var to)) continue;
            var x1 = from.X + 158;
            var y1 = from.Y + 31;
            var x2 = Math.Max(3, to.X - 3);
            var y2 = to.Y + 31;
            var dx = Math.Max(30, Math.Abs(x2 - x1) * 0.45);
            var pathData = Geometry.Parse($"M{x1},{y1} C{x1 + dx},{y1} {x2 - dx},{y2} {x2},{y2}");

            var hit = new Path { Data = pathData, Stroke = Brushes.Transparent, StrokeThickness = 14, Cursor = Cursors.Hand, Tag = link };
            hit.MouseLeftButtonDown += OnCanvasLinkClick;
            var visible = new Path
            {
                Data = pathData,
                Stroke = new SolidColorBrush(Color.FromRgb(0x8a, 0x7a, 0x66)),
                StrokeThickness = 2,
                IsHitTestVisible = false,
            };
            _canvasLinkLayer.Children.Add(hit);
            _canvasLinkLayer.Children.Add(visible);
        }
    }

    private void OnCanvasCardDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (_cardDrag is not { } drag) return;
        drag.Element.ReleaseMouseCapture();
        _canvas.LayoutStore.Upsert(drag.Card.TaskId, Canvas.GetLeft(drag.Element), Canvas.GetTop(drag.Element));
        _cardDrag = null;
        e.Handled = true;
    }

    private async void OnCanvasCardRemove(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not CanvasCardViewModel card || _canvasBoard is null) return;
        await _canvas.RemoveCardAsync(card.TaskId, _canvasBoard.ActualWidth, _canvasBoard.ActualHeight);
        ShowSnackLocal("已从画布移除（任务仍在）");
        RebuildCanvas();
        e.Handled = true;
    }

    private void OnCanvasPortDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as Ellipse)?.Tag is not CanvasCardViewModel card || _canvasBoard is null) return;
        _connectingFrom = card.TaskId;
        _tempPath = new Path
        {
            Stroke = (Brush)FindResource("RedBrush"),
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 5, 4 },
        };
        _canvasLinkLayer!.Children.Add(_tempPath);
        _canvasBoard.CaptureMouse();
        _canvasBoard.MouseMove += OnCanvasConnectMove;
        _canvasBoard.MouseLeftButtonUp += OnCanvasConnectUp;
        e.Handled = true;
    }

    private void OnCanvasConnectMove(object sender, MouseEventArgs e)
    {
        if (_connectingFrom is not { } fromId || _tempPath is null || _canvasBoard is null) return;
        if (!_cardPositions.TryGetValue(fromId, out var fromPos)) return;
        var pos = e.GetPosition(_canvasBoard);
        var x1 = fromPos.X + 158;
        var y1 = fromPos.Y + 31;
        var dx = Math.Max(28, Math.Abs(pos.X - x1) * 0.4);
        _tempPath.Data = Geometry.Parse($"M{x1},{y1} C{x1 + dx},{y1} {pos.X - dx},{pos.Y} {pos.X},{pos.Y}");
    }

    private async void OnCanvasConnectUp(object sender, MouseButtonEventArgs e)
    {
        if (_canvasBoard is null) return;
        _canvasBoard.MouseMove -= OnCanvasConnectMove;
        _canvasBoard.MouseLeftButtonUp -= OnCanvasConnectUp;
        _canvasBoard.ReleaseMouseCapture();
        if (_tempPath is { } temp)
        {
            _canvasLinkLayer!.Children.Remove(temp);
            _tempPath = null;
        }
        if (_connectingFrom is not { } fromId) return;
        _connectingFrom = null;

        var pos = e.GetPosition(_canvasBoard);
        var hit = _canvas.Cards.FirstOrDefault(c =>
            pos.X >= c.X - 6 && pos.X <= c.X + 164 && pos.Y >= c.Y - 6 && pos.Y <= c.Y + 70 && c.TaskId != fromId);
        if (hit is null) return;

        var ok = await _canvas.ConnectAsync(fromId, hit.TaskId);
        if (!ok)
            ShowSnackLocal("连线无效：" + (_canvas.LastError ?? ""));
        else
        {
            var from = await _canvas.GetTaskAsync(fromId);
            ShowSnackLocal($"已连线：「{from?.Title}」→「{hit.Title}」");
        }
        RebuildCanvas();
        e.Handled = true;
    }

    private async void OnCanvasLinkClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as Path)?.Tag is not CanvasLinkViewModel link) return;
        await _canvas.DisconnectAsync(link.FromId, link.ToId);
        RebuildCanvas();
        e.Handled = true;
    }

    // ===== 放置面板（picker） =====
    private Grid? _canvasPicker;

    private void ShowCanvasPicker()
    {
        if (_canvasPickerOpen || _canvasBoard is null) return;
        _canvasPickerOpen = true;
        _canvas.Refresh();

        var panel = new Border
        {
            Width = 300,
            Background = (Brush)FindResource("WhiteBrush"),
            BorderBrush = (Brush)FindResource("BrassBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(11),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 12, Opacity = 0.3 },
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "放置到画布", FontFamily = (FontFamily)FindResource("SerifFont"), FontSize = 12, Margin = new Thickness(0, 0, 0, 7) });

        var pickable = _canvas.PickableTasks().ToList();
        var list = new StackPanel { MaxHeight = 132 };
        foreach (var t in pickable.Take(10))
        {
            var id = t.Id;
            var item = new Button
            {
                Content = "▸ " + t.Title,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                FontFamily = (FontFamily)FindResource("HandFont"),
                FontSize = 13,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Padding = new Thickness(8, 6, 8, 6),
            };
            item.Click += (_, _) =>
            {
                _canvas.Place(id, Math.Max(4, _canvasBoard.ActualWidth / 2 - 79), Math.Max(4, _canvasBoard.ActualHeight / 2 - 28));
                CloseCanvasPicker();
                RebuildCanvas();
            };
            list.Children.Add(item);
        }
        if (pickable.Count == 0)
            list.Children.Add(new TextBlock { Text = "所有任务都已在画布上", FontSize = 11, Foreground = (Brush)FindResource("Ink3Brush") });
        stack.Children.Add(list);

        var newRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
        var input = new TextBox
        {
            FontFamily = (FontFamily)FindResource("HandFont"),
            FontSize = 13,
            MinWidth = 190,
            Padding = new Thickness(8, 5, 8, 5),
        };
        var newBtn = new Button { Content = "新建", Style = (Style)FindResource("BrassBtn"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 5, 12, 5) };
        newBtn.Click += async (_, _) =>
        {
            if (input.Text.Trim().Length > 0)
            {
                await _canvas.CreateAndPlaceAsync(input.Text.Trim(), Math.Max(4, _canvasBoard.ActualWidth / 2 - 79), Math.Max(4, _canvasBoard.ActualHeight / 2 - 28));
                CloseCanvasPicker();
                RebuildCanvas();
            }
        };
        input.KeyDown += async (_, args) =>
        {
            if (args.Key == Key.Enter && input.Text.Trim().Length > 0)
            {
                await _canvas.CreateAndPlaceAsync(input.Text.Trim(), Math.Max(4, _canvasBoard.ActualWidth / 2 - 79), Math.Max(4, _canvasBoard.ActualHeight / 2 - 28));
                CloseCanvasPicker();
                RebuildCanvas();
            }
        };
        newRow.Children.Add(input);
        newRow.Children.Add(newBtn);
        stack.Children.Add(newRow);

        panel.Child = stack;
        var wrap = new Grid { Width = 560, Height = 380 };
        wrap.Children.Add(panel);
        _canvasBoard.Children.Add(wrap);
        _canvasPicker = wrap;
        input.Focus();
    }

    private void CloseCanvasPicker()
    {
        if (_canvasPicker is not null && _canvasBoard is not null && _canvasBoard.Children.Contains(_canvasPicker))
            _canvasBoard.Children.Remove(_canvasPicker);
        _canvasPicker = null;
        _canvasPickerOpen = false;
    }

    private void ShowSnackLocal(string text)
    {
        _vm.ShowSnackManual(text);
    }

    private FrameworkElement BuildPlaceholderBody(string scribble, string note)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = scribble,
            FontFamily = (FontFamily)FindResource("HandFont"),
            FontSize = 24,
            Foreground = (Brush)FindResource("Ink3Brush"),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = note,
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 11,
            Foreground = (Brush)FindResource("Ink3Brush"),
            Margin = new Thickness(0, 10, 0, 0),
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        return panel;
    }

    // ===== 交互 =====
    private void OnPileSheetClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is SheetView { IsCenter: false } sheet)
        {
            var id = ViewOrder.First(v => KeyOf(v) == sheet.ViewKey);
            _vm.SwitchView(id);
            RefreshAllSheets();
        }
    }

    private void OnItemClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border { Tag: TaskItemViewModel item })
        {
            _vm.OpenDetail(item.Id);
            DetailPaper.DataContext = _vm.Detail;
            ApplyLayout();
        }
    }

    private async void OnToggleClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as Border)?.Tag is TaskItemViewModel item)
            await _vm.ToggleAsync(item.Id);
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is TaskItemViewModel item)
        {
            var task = _vm.Items.FirstOrDefault(t => t.Id == item.Id);
            _lastDeletedId = item.Id;
            await _vm.DeleteAsync(item.Id);
        }
    }

    private async void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is TaskItemViewModel item)
            await _vm.RestoreAsync(item.Id);
    }

    private void OnSnackUndo(object sender, RoutedEventArgs e)
    {
        _ = UndoAsync();
    }

    private async Task UndoAsync()
    {
        if (_lastDeletedId is { } id)
        {
            await _vm.RestoreAsync(id);
            _lastDeletedId = null;
        }
        SnackBar.Visibility = Visibility.Collapsed;
    }

    private void UpdateSnack()
    {
        SnackBar.Visibility = _vm.SnackVisible ? Visibility.Visible : Visibility.Collapsed;
        SnackText.Text = _vm.SnackText ?? "";
    }

    private void UpdateAddPreview()
    {
        if (_previewChip is null) return;
        var input = _vm.AddInput.Trim();
        if (input.Length == 0)
        {
            _previewChip.Visibility = Visibility.Collapsed;
            return;
        }

        var p = NaturalTimeParser.Parse(input, DateTimeOffset.Now);
        var bits = new List<string>();
        if (p.Time is { } t)
        {
            var sameDay = t.Date == DateTimeOffset.Now.Date;
            var tomorrow = t.Date == DateTimeOffset.Now.Date.AddDays(1);
            bits.Add($"{(sameDay ? "今天" : tomorrow ? "明天" : $"{t.Month}/{t.Day}")} {t:HH:mm}");
            bits.Add(p.Reminder switch
            {
                ReminderHint { Custom: false, CustomAmount: 5 } => "提前 5 分钟",
                ReminderHint { Custom: false, CustomAmount: 1 } when p.Reminder.Unit == CustomUnit.Hour => "提前 1 小时",
                ReminderHint { Custom: true } h => $"提前{h.CustomAmount}{UnitName(h.Unit)}",
                _ => "准时提醒",
            });
        }
        if (p.Recurrence != RecurrenceHint.None)
            bits.Add(p.Recurrence switch
            {
                RecurrenceHint.Daily => "每天",
                RecurrenceHint.Weekly => "每周",
                RecurrenceHint.Monthly => "每月",
                RecurrenceHint.Yearly => "每年",
                RecurrenceHint.WorkdaysOnly => "只工作日",
                RecurrenceHint.HolidaysOnly => "只节假日",
                _ => "",
            });

        _previewChip.Text = bits.Count > 0 ? "📅 " + string.Join(" · ", bits) : "未识别到时间 → 未定时";
        _previewChip.Visibility = Visibility.Visible;
    }

    private static string UnitName(CustomUnit unit) => unit switch
    {
        CustomUnit.Minute => "分钟",
        CustomUnit.Hour => "小时",
        _ => "天",
    };

    // ===== 详情纸操作 =====
    private void OnDetailAction(object? sender, DetailAction action)
    {
        var detail = _vm.Detail;
        if (detail is null) return;
        switch (action.Kind)
        {
            case DetailActionKind.Back:
                _vm.DetailBack();
                DetailPaper.DataContext = _vm.Detail;
                break;
            case DetailActionKind.Close:
                _vm.CloseDetail();
                break;
            case DetailActionKind.ToggleDone:
                _ = DetailToggleAsync(detail);
                break;
            case DetailActionKind.Delete:
                _lastDeletedId = detail.TargetId;
                _ = DetailDeleteAsync(detail);
                break;
            case DetailActionKind.OpenStep when action.Payload is TaskItemViewModel step:
                _vm.OpenStepDetail(detail, detail.TaskId, step.Id);
                DetailPaper.DataContext = _vm.Detail;
                break;
            case DetailActionKind.OpenNode when action.Payload is TimelineNodeViewModel node:
                _vm.OpenParentFromTimeline(detail, node.TargetId);
                DetailPaper.DataContext = _vm.Detail;
                break;
            case DetailActionKind.AddStep when action.Payload is string title:
                _ = DetailAddStepAsync(detail, title);
                break;
        }
        ApplyLayout();
    }

    private async Task DetailToggleAsync(DetailViewModel detail)
    {
        await detail.ToggleDoneAsync();
        detail.RefreshCollections();
        _vm.Refresh();
    }

    private async Task DetailDeleteAsync(DetailViewModel detail)
    {
        var id = detail.TargetId;
        var title = detail.Title;
        await detail.DeleteCurrentAsync();
        _vm.CloseDetail();
        _vm.ShowSnackManual($"已删除「{title}」");
        _lastDeletedId = id;
        _vm.Refresh();
    }

    private async Task DetailAddStepAsync(DetailViewModel detail, string title)
    {
        await detail.AddStepAsync(title);
        detail.RefreshCollections();
        _vm.Refresh();
    }

    // ===== 键盘 =====
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_vm.DetailOpen)
            {
                _vm.CloseDetail();
                e.Handled = true;
            }
        }
        else if (e.Key is Key.Left or Key.Right)
        {
            var focusScope = FocusManager.GetFocusedElement(this) as TextBox;
            if (focusScope is not null) return; // 输入框中不切纸
            _vm.CycleView(e.Key == Key.Right ? 1 : -1);
            RefreshAllSheets();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && _vm.CurrentView == SheetViewId.Canvas)
        {
            ShowCanvasPicker();
            e.Handled = true;
        }
    }
}
