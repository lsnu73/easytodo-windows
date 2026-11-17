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

    public MainWindow(TaskListViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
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
                    sheet.SetBody(BuildPlaceholderBody("连线即父子，落笔即关系。", "画布视图在 P4 落地：按 空格 或「＋ 放置任务」"));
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
            // ? 画布放置面板在 P4 接入
            e.Handled = true;
        }
    }
}
