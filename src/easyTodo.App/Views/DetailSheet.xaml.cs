using System.ComponentModel;
using System.Globalization;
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
using easyTodo.App.ViewModels;
using Path = System.Windows.Shapes.Path;

namespace easyTodo.App.Views;

/// <summary>详情纸：作文式任务详情（任务详情-设计文档）+ 时间线 / 链 / 步骤形态。</summary>
public partial class DetailSheet : UserControl
{
    private sealed record Option(string Key, string Label);

    private static readonly Option[] ReminderOptionList =
    [
        new("none", "不提醒"),
        new("ontime", "准时提醒"),
        new("5m", "提前 5 分钟"),
        new("1h", "提前 1 小时"),
        new("1d", "提前 1 天"),
    ];

    private static readonly Option[] RecurrenceOptionList =
    [
        new("none", "不重复"),
        new("daily", "每天"),
        new("weekly", "每周"),
        new("monthly", "每月"),
        new("yearly", "每年"),
        new("workdays", "只工作日"),
        new("holidays", "只节假日"),
    ];

    private bool _struck;
    private bool _gradeShown;
    private Popup? _openPop;
    private TextBlock? _openValue;

    public DetailSheet()
    {
        InitializeComponent();
        NoiseLayer.Fill = ArtBrushes.Noise(0.09);
        PerfLine.Fill = ArtBrushes.Perforation;
        RulingRect.Fill = ArtBrushes.ComposeRuling;
        TimeDash.Fill = RemDash.Fill = RepDash.Fill = ArtBrushes.DashUnderline;
        InitDash(DoneCircle, 100);
        InitDash(DelStrike, 130);
        InitDash(GradeLine1, 95);
        InitDash(GradeLine2, 95);
        for (var h = 0; h < 24; h++) PopHours.Items.Add($"{h:00} 时");
        for (var m = 0; m < 60; m++) PopMinutes.Items.Add($"{m:00} 分");
        SizeChanged += (_, _) =>
        {
            UpdateShadow();
            if (_struck) BuildStrikePaths(animate: false);
        };
        DataContextChanged += OnDataContextChanged;

        // 弹层 StaysOpen=True + 外部点击自行关闭（修复 StaysOpen=False 吞掉首次外部点击的问题，?18）：
        // 注意：弹层内容虽宿于独立 HWND（可视树根为 PopupRoot），但 WPF 会把其输入事件路由拼回宿主树
        // （Popup 以 AddLogicalChild 关联 PopupRoot，GetUIParentCore 在弹层打开时把路由交回宿主一侧），
        // 弹层内点击同样会隧道经过本处理器（2026-11-19 插桩实证）。因此必须放行来源为弹层子树的点击
        // （OriginalSource 沿可视树上溯的根不是宿主 Window 而是 PopupRoot，含嵌套日历下拉），
        // 只收真正的外部点击；窗外点击由宿主窗口 Deactivated 兜底收回
        PreviewMouseDown += (_, e) =>
        {
            if (_openPop is null || IsPopupSubtreeClick(e.OriginalSource as DependencyObject)) return;
            ClosePopups();
        };
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } win) win.Deactivated += (_, _) => ClosePopups();
        };
    }

    /// <summary>点击来源是否位于弹层内容子树（含嵌套日历下拉）：
    /// 弹层内容在独立可视树，沿可视树上溯的根是 PopupRoot 而非宿主 Window（PopupRoot 类型不可公开访问，
    /// 故以「根非 Window」判定）。</summary>
    private static bool IsPopupSubtreeClick(DependencyObject? source)
    {
        var d = source;
        while (d is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var parent = VisualTreeHelper.GetParent(d);
            if (parent is null) return d is not Window;
            d = parent;
        }
        return false;
    }

    private void UpdateShadow()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var s = ArtBrushes.PaperShadow(ActualWidth, ActualHeight, "detail");
        ShadowImage.Source = s.Source;
        ShadowImage.Margin = new Thickness(-s.Pad, -s.Pad, -s.Pad, -(s.Pad + s.ExtraBottom));
    }

    /// <summary>详情纸操作请求 → MainWindow 处理。</summary>
    public event EventHandler<DetailAction>? DetailRequested;

    private DetailViewModel? Vm => DataContext as DetailViewModel;
    private string? _leftTarget;
    private bool _compact;

    public void SetLeftTarget(string? target)
    {
        _leftTarget = target;
        UpdateLeftNavigation();
    }

    private void UpdateLeftNavigation()
    {
        var hasBack = Vm?.Back is not null;
        var visible = hasBack || !string.IsNullOrEmpty(_leftTarget);
        BackButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ComposeBack.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        var label = hasBack ? _leftTarget ?? "时间线" : _leftTarget;
        var text = label is null ? "" : _compact ? "←" : $"← {label}";
        BackText.Text = text;
        ComposeBackText.Text = text;
        CanvasSwitchText.Text = _compact ? "⇄" : "⇄ 画布";
        BackButton.ToolTip = ComposeBack.ToolTip = label is null ? null : $"跳转到{label}";
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is DetailViewModel old) old.PropertyChanged -= OnVmPropertyChanged;
        ClosePopups();
        ResetStruck();
        _gradeShown = false;
        GradeLayer.BeginAnimation(OpacityProperty, null);
        GradeLayer.Opacity = 0;
        if (Vm is null) return;

        Vm.PropertyChanged += OnVmPropertyChanged;
        ApplyMode();
        ApplyGrade(animate: false);
        PlayTitleLine();
        if (Vm.IsDeleted)
        {
            // 从已删除纸重开：划掉态属于任务本身，随重开还原（?19），无动画
            _struck = true;
            SetStruckText(true);
            ComposeContent.IsHitTestVisible = false;
            DoneAct.IsEnabled = false;
            BuildStrikePaths(animate: false);
            StrikeCanvas.BeginAnimation(OpacityProperty, null);
            StrikeCanvas.Opacity = 1;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DetailViewModel.Mode)) ApplyMode();
        if (e.PropertyName == nameof(DetailViewModel.IsDone))
        {
            ApplyButtons();
            ApplyGrade(animate: true);
        }
        if (e.PropertyName is nameof(DetailViewModel.TimelineNodes) or nameof(DetailViewModel.Steps))
        {
            // 集合重建后必须重挂 ItemsSource（2026-11-22 实测：只 RebuildRail 不重挂，行容器还是旧集合——
            // 时间线里完成一个代办，圆圈/状态行停在旧渲染，只有线路重画颜色变了）
            if (Vm is not null)
            {
                TimelineList.ItemsSource = Vm.TimelineNodes;
                StepsList.ItemsSource = Vm.Steps;
                StepsListPanel.Visibility = Vm.ShowStepsList ? Visibility.Visible : Visibility.Collapsed;
            }
            OnVmTimelineChanged();
        }
    }

    private void ApplyMode()
    {
        if (Vm is null) return;
        var timeline = Vm.ShowTimeline;
        HeadClassic.Visibility = timeline ? Visibility.Visible : Visibility.Collapsed;
        HeadCompose.Visibility = timeline ? Visibility.Collapsed : Visibility.Visible;
        ClassicBody.Visibility = timeline ? Visibility.Visible : Visibility.Collapsed;
        ComposeBody.Visibility = timeline ? Visibility.Collapsed : Visibility.Visible;
        FootCompose.Visibility = timeline ? Visibility.Collapsed : Visibility.Visible;

        HeaderText.Text = Vm.HeaderTitle;
        ComposeTitle.Text = Vm.HeaderTitle;
        UpdateLeftNavigation();

        TimelineNoteText.Text = Vm.TimelineNote;
        CanvasSwitchBtn.Visibility = timeline ? Visibility.Visible : Visibility.Collapsed;
        ChainTailText.Visibility = Vm.ShowChainTail ? Visibility.Visible : Visibility.Collapsed;
        StepsList.ItemsSource = Vm.Steps;
        StepsListPanel.Visibility = Vm.ShowStepsList ? Visibility.Visible : Visibility.Collapsed;
        TimelineList.ItemsSource = Vm.TimelineNodes;
        RebuildRail();
        ApplyButtons();
    }

    private void ApplyButtons()
    {
        if (Vm is null) return;
        var done = Vm.IsDone;
        DoneLabel.Text = Vm.Mode == DetailViewModel.DetailMode.Step
            ? (done ? "标为未完成" : "完成此步")
            : (done ? "标为未完成" : "完成");
        var brush = done ? (Brush)FindResource("Ink2Brush") : (Brush)FindResource("GreenBrush");
        DoneLabel.Foreground = brush;
        DoneCheck.Stroke = brush;
        DoneUnderline.Fill = brush;
        DoneCircle.Stroke = done
            ? new SolidColorBrush(Color.FromArgb(0xBF, 0x6B, 0x5B, 0x48))
            : new SolidColorBrush(Color.FromArgb(0xBF, 0x3E, 0x7A, 0x5E));
    }

    private void PlayTitleLine()
    {
        TitleLineScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            TitleLineScale.ScaleX = 1;
            return;
        }
        TitleLineScale.ScaleX = 0;
        TitleLineScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, PaperMotion.Scale(TimeSpan.FromMilliseconds(800)))
        {
            BeginTime = PaperMotion.Scale(TimeSpan.FromMilliseconds(250)),
            EasingFunction = CubicBezierEase.Paper,
            FillBehavior = FillBehavior.HoldEnd,
        });
    }

    // ===== 评分（完成 = 老师打分，设计文档 §5） =====
    private void ApplyGrade(bool animate)
    {
        if (Vm is null) return;
        if (Vm.IsDone)
        {
            if (_gradeShown) return;
            _gradeShown = true;
            GradeLayer.BeginAnimation(OpacityProperty, null);
            GradeLayer.Opacity = 1;
            if (animate && MainWindow.AnimationsEnabled)
            {
                var ease = new CubicBezierEase { X1 = .2, Y1 = 1.45, X2 = .4, Y2 = 1 };
                var dur = PaperMotion.Scale(TimeSpan.FromMilliseconds(550));
                foreach (var prop in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
                {
                    GradeScale.BeginAnimation(prop, null);
                    GradeScale.SetValue(prop, 2.5);
                    GradeScale.BeginAnimation(prop, new DoubleAnimation(1, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
                }
                GradeRot.BeginAnimation(RotateTransform.AngleProperty, null);
                GradeRot.Angle = -18;
                GradeRot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
                GradeBlur.BeginAnimation(BlurEffect.RadiusProperty, null);
                GradeBlur.Radius = 1.5;
                GradeBlur.BeginAnimation(BlurEffect.RadiusProperty, new DoubleAnimation(0, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
                DashOn(GradeLine1, 380, 0, CubicBezierEase.Paper);
                DashOn(GradeLine2, 380, 180, CubicBezierEase.Paper);
            }
            else
            {
                ClearGradeTransforms();
                DashSet(GradeLine1, 0);
                DashSet(GradeLine2, 0);
            }
        }
        else if (_gradeShown)
        {
            _gradeShown = false;
            GradeLayer.BeginAnimation(OpacityProperty, null);
            if (!MainWindow.AnimationsEnabled)
            {
                GradeLayer.Opacity = 0;
                return;
            }
            GradeLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, PaperMotion.Scale(TimeSpan.FromMilliseconds(300)))
            {
                FillBehavior = FillBehavior.HoldEnd,
            });
        }
    }

    private void ClearGradeTransforms()
    {
        GradeScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        GradeScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        GradeScale.ScaleX = GradeScale.ScaleY = 1;
        GradeRot.BeginAnimation(RotateTransform.AngleProperty, null);
        GradeRot.Angle = 0;
        GradeBlur.BeginAnimation(BlurEffect.RadiusProperty, null);
        GradeBlur.Radius = 0;
    }

    // ===== 删除划线（红笔划掉全文，设计文档 §6） =====

    /// <summary>进入划掉态：4 条红线逐笔划出 + 文字褪灰。由删除点击或主窗删除联动调用。</summary>
    public void EnterStruck()
    {
        if (_struck || Vm is null) return;
        _struck = true;
        ClosePopups();
        SetStruckText(true);
        ComposeContent.IsHitTestVisible = false;
        DoneAct.IsEnabled = false;
        var animate = MainWindow.AnimationsEnabled;
        BuildStrikePaths(animate: animate);
        StrikeCanvas.BeginAnimation(OpacityProperty, null);
        if (!animate)
        {
            StrikeCanvas.Opacity = 1;
            return;
        }
        StrikeCanvas.BeginAnimation(OpacityProperty, new DoubleAnimation(1, PaperMotion.Scale(TimeSpan.FromMilliseconds(320))) { FillBehavior = FillBehavior.HoldEnd });
    }

    /// <summary>撤销恢复：红线淡出、文字复原（done 态保留）。</summary>
    public void ClearStrike()
    {
        if (!_struck) return;
        ResetStruck();
    }

    private void ResetStruck()
    {
        _struck = false;
        SetStruckText(false);
        ComposeContent.IsHitTestVisible = true;
        DoneAct.IsEnabled = true;
        StrikeCanvas.BeginAnimation(OpacityProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            StrikeCanvas.Opacity = 0;
            StrikeCanvas.Children.Clear();
            return;
        }
        var anim = new DoubleAnimation(0, PaperMotion.Scale(TimeSpan.FromMilliseconds(320))) { FillBehavior = FillBehavior.HoldEnd };
        anim.Completed += (_, _) =>
        {
            if (!_struck) StrikeCanvas.Children.Clear();
        };
        StrikeCanvas.BeginAnimation(OpacityProperty, anim);
    }

    private void SetStruckText(bool struck)
    {
        var ink = (Brush)FindResource(struck ? "Ink3Brush" : "InkBrush");
        TitleInput.Foreground = ink;
        NoteInput.Foreground = ink;
        TimeValue.Foreground = RemValue.Foreground = RepValue.Foreground = ink;
        var icon = (Brush)FindResource(struck ? "Ink3Brush" : "BlueBrush");
        TimeIcon.Foreground = RemIcon.Foreground = RepIcon.Foreground = icon;
        TimeLabel.Opacity = RemLabel.Opacity = RepLabel.Opacity = struck ? 0.6 : 1;
        TimeDash.Visibility = RemDash.Visibility = RepDash.Visibility = struck ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BuildStrikePaths(bool animate)
    {
        StrikeCanvas.Children.Clear();
        var w = StrikeCanvas.ActualWidth;
        if (w <= 0 || ComposeBody.Visibility != Visibility.Visible) return;

        var title = BoundsOf(TitleRow);
        var meta = BoundsOf(MetaRow);
        var body = BoundsOf(BodyBox);
        (double X1, double X2, double Y, double Amp, double Tilt)[] lines =
        [
            (4, w - 12, title.Top + title.Height * .52, 3.2, 2.5),
            (4, w - 12, meta.Top + meta.Height * .56, 2.4, 2.0),
            (6, w - 34, body.Top + body.Height * .30, 3.8, 3.0),
            (16, w - 62, body.Top + body.Height * .66, 3.4, 2.6),
        ];

        for (var i = 0; i < lines.Length; i++)
        {
            var (x1, x2, y, amp, tilt) = lines[i];
            var span = x2 - x1;
            var ci = CultureInfo.InvariantCulture;
            var data = string.Format(ci, "M {0},{1} Q {2},{3} {4},{5} T {6},{7}",
                x1, y, x1 + span * .25, y - amp, x1 + span * .5, y + tilt / 2, x2, y + tilt);
            var path = new Path
            {
                Data = Geometry.Parse(data),
                Stroke = new SolidColorBrush(Color.FromArgb(0xD1, 0xB0, 0x3A, 0x3A)),
                StrokeThickness = 2.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
            };
            var dash = (span + 40) / path.StrokeThickness;
            path.StrokeDashArray = [dash, dash];
            if (animate)
            {
                path.StrokeDashOffset = dash;
                path.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(0, PaperMotion.Scale(TimeSpan.FromMilliseconds(550)))
                {
                    BeginTime = PaperMotion.Scale(TimeSpan.FromMilliseconds(i * 140)),
                    EasingFunction = CubicBezierEase.Paper,
                    FillBehavior = FillBehavior.HoldEnd,
                });
            }
            else
            {
                path.StrokeDashOffset = 0;
            }
            StrikeCanvas.Children.Add(path);
        }
    }

    private Rect BoundsOf(FrameworkElement el)
    {
        if (el.ActualWidth <= 0 || el.ActualHeight <= 0) return Rect.Empty;
        return el.TransformToVisual(StrikeCanvas).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
    }

    // ===== 笔画 dash 动画工具 =====
    private static void InitDash(Path p, double approxLength)
    {
        var dash = approxLength / p.StrokeThickness;
        p.StrokeDashArray = [dash, dash];
        p.StrokeDashOffset = dash;
    }

    private static void DashOn(Path p, double ms, double delayMs, EasingFunctionBase ease)
    {
        p.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
        p.StrokeDashOffset = p.StrokeDashArray[0];
        if (!MainWindow.AnimationsEnabled)
        {
            p.StrokeDashOffset = 0;
            return;
        }
        p.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(0, PaperMotion.Scale(TimeSpan.FromMilliseconds(ms)))
        {
            BeginTime = PaperMotion.Scale(TimeSpan.FromMilliseconds(delayMs)),
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd,
        });
    }

    private static void DashSet(Path p, double offset)
    {
        p.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
        p.StrokeDashOffset = offset;
    }

    private static void DashReset(Path p) => DashSet(p, p.StrokeDashArray[0]);

    // ===== 批注式按钮 hover =====
    private void OnDoneEnter(object sender, MouseEventArgs e)
    {
        AnimateAct(DoneMove, DoneRotT, -2, -.6);
        DashOn(DoneCircle, 550, 0, CubicBezierEase.Paper);
        DoneUnderScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            DoneUnderScale.ScaleX = 1;
            return;
        }
        DoneUnderScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, PaperMotion.Scale(TimeSpan.FromMilliseconds(350))) { FillBehavior = FillBehavior.HoldEnd });
    }

    private void OnDoneLeave(object sender, MouseEventArgs e)
    {
        AnimateAct(DoneMove, DoneRotT, 0, 0);
        DashReset(DoneCircle);
        DoneUnderScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            DoneUnderScale.ScaleX = 0;
            return;
        }
        DoneUnderScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, PaperMotion.Scale(TimeSpan.FromMilliseconds(200))) { FillBehavior = FillBehavior.HoldEnd });
    }

    private void OnDelEnter(object sender, MouseEventArgs e)
    {
        AnimateAct(DelMove, DelRotT, -2, -.6);
        var red = (Brush)FindResource("RedBrush");
        DelCross1.Stroke = DelCross2.Stroke = red;
        DelLabel.Foreground = red;
        DelFold.Fill = new SolidColorBrush(Color.FromArgb(0x8C, 0xB0, 0x3A, 0x3A));
        DashOn(DelStrike, 350, 0, CubicBezierEase.Paper);
    }

    private void OnDelLeave(object sender, MouseEventArgs e)
    {
        AnimateAct(DelMove, DelRotT, 0, 0);
        var ink3 = (Brush)FindResource("Ink3Brush");
        DelCross1.Stroke = DelCross2.Stroke = ink3;
        DelLabel.Foreground = (Brush)FindResource("Ink2Brush");
        DelFold.Fill = new SolidColorBrush(Color.FromArgb(0x59, 0xB0, 0x3A, 0x3A));
        DashReset(DelStrike);
    }

    private static void AnimateAct(TranslateTransform move, RotateTransform rot, double y, double angle)
    {
        move.BeginAnimation(TranslateTransform.YProperty, null);
        rot.BeginAnimation(RotateTransform.AngleProperty, null);
        if (!MainWindow.AnimationsEnabled)
        {
            move.Y = y;
            rot.Angle = angle;
            return;
        }
        var dur = PaperMotion.Scale(TimeSpan.FromMilliseconds(180));
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, dur) { EasingFunction = CubicBezierEase.Paper, FillBehavior = FillBehavior.HoldEnd });
        rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(angle, dur) { EasingFunction = CubicBezierEase.Paper, FillBehavior = FillBehavior.HoldEnd });
    }

    // ===== 字段就地弹层（互斥，外部点击关闭） =====
    private bool _popTimeSyncing;

    private void OnTimeFieldClick(object sender, MouseButtonEventArgs e)
    {
        if (_struck || Vm is null) return;
        // 程序化同步当前日期/时/分到选择器（不触发 SelectionChanged 回写）；选中即应用，无输入框
        _popTimeSyncing = true;
        try
        {
            PopCalendar.DisplayDate = Vm.DatePart ?? DateTime.Today;
            PopCalendar.SelectedDate = Vm.DatePart;
            PopHours.SelectedIndex = Vm.TimePart.Hours;
            PopMinutes.SelectedIndex = Vm.TimePart.Minutes;
            PopHours.ScrollIntoView(PopHours.SelectedItem);
            PopMinutes.ScrollIntoView(PopMinutes.SelectedItem);
        }
        finally
        {
            _popTimeSyncing = false;
        }
        OpenPop(TimePop, TimeValue);
    }

    private void OnRemFieldClick(object sender, MouseButtonEventArgs e)
    {
        if (_struck || Vm is null) return;
        // 存量「自定义 N+单位」数据回显：固定 5 项之外补一条当前值选项，避免无对应可选（?20）
        var options = ReminderOptionList;
        if (Vm.ReminderKey == "custom")
            options = [.. ReminderOptionList, new Option("custom", Vm.ReminderDisplay)];
        BuildOptions(ReminderOptions, options, Vm.ReminderKey, key => Vm.ReminderKey = key);
        OpenPop(ReminderPop, RemValue);
    }

    private void OnRepFieldClick(object sender, MouseButtonEventArgs e)
    {
        if (_struck || Vm is null) return;
        BuildOptions(RecurrenceOptions, RecurrenceOptionList, Vm.RecurrenceKey, key => Vm.RecurrenceKey = key);
        OpenPop(RecurrencePop, RepValue);
    }

    private void BuildOptions(StackPanel panel, Option[] options, string selected, Action<string> pick)
    {
        panel.Children.Clear();
        foreach (var o in options)
        {
            var btn = new Button
            {
                Content = o.Label,
                Style = (Style)FindResource("PopOption"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Foreground = o.Key == selected ? (Brush)FindResource("RedBrush") : (Brush)FindResource("InkBrush"),
            };
            btn.Click += (_, _) =>
            {
                pick(o.Key);
                ClosePopups();
            };
            panel.Children.Add(btn);
        }
    }

    private void OpenPop(Popup pop, TextBlock value)
    {
        ClosePopups();
        _openPop = pop;
        _openValue = value;
        value.Foreground = (Brush)FindResource("RedBrush");
        pop.IsOpen = true;
    }

    private void OnPopClosed(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _openPop)) return;
        if (_openValue is { } v)
            v.Foreground = (Brush)FindResource(_struck ? "Ink3Brush" : "InkBrush");
        _openPop = null;
        _openValue = null;
    }

    private void ClosePopups()
    {
        TimePop.IsOpen = false;
        ReminderPop.IsOpen = false;
        RecurrencePop.IsOpen = false;
    }

    /// <summary>Esc 先收弹层；有弹层被收起时返回 true。</summary>
    public bool TryClosePopups()
    {
        if (_openPop is null) return false;
        ClosePopups();
        return true;
    }

    /// <summary>选日期即应用（2026-11-22 选择式时间弹层）：写入 VM DatePart 走既有防抖落库；取消选择（再次点击
    /// 选中日）忽略，不清空日期——清空走「未定时」按钮，防误触。</summary>
    private void OnPopDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_popTimeSyncing || Vm is null) return;
        if (PopCalendar.SelectedDate is { } d) Vm.DatePart = d.Date;
    }

    private void OnPopHourChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_popTimeSyncing || Vm is null) return;
        Vm.TimePart = new TimeSpan(Math.Max(0, PopHours.SelectedIndex), Vm.TimePart.Minutes, 0);
    }

    private void OnPopMinuteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_popTimeSyncing || Vm is null) return;
        Vm.TimePart = new TimeSpan(Vm.TimePart.Hours, Math.Max(0, PopMinutes.SelectedIndex), 0);
    }

    private void OnClearTime(object sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.DatePart = null;
        ClosePopups();
    }

    private void OnFieldEnter(object sender, MouseEventArgs e)
    {
        if (_struck) return;
        var value = ValueOf(sender);
        if (value is null || ReferenceEquals(value, _openValue)) return;
        value.Foreground = (Brush)FindResource("BlueBrush");
    }

    private void OnFieldLeave(object sender, MouseEventArgs e)
    {
        var value = ValueOf(sender);
        if (value is null || ReferenceEquals(value, _openValue)) return;
        value.Foreground = (Brush)FindResource(_struck ? "Ink3Brush" : "InkBrush");
    }

    private TextBlock? ValueOf(object sender) => (sender as FrameworkElement)?.Name switch
    {
        nameof(TimeField) => TimeValue,
        nameof(RemField) => RemValue,
        nameof(RepField) => RepValue,
        _ => null,
    };

    // ===== 操作路由 =====
    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (Vm?.Back is not null)
            DetailRequested?.Invoke(this, DetailAction.Back);
        else if (!string.IsNullOrEmpty(_leftTarget))
            DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.FocusLeft));
        e.Handled = true;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        DetailRequested?.Invoke(this, DetailAction.Close);
        e.Handled = true;
    }

    private void OnSwitchToCanvas(object sender, RoutedEventArgs e)
    {
        DetailRequested?.Invoke(this, DetailAction.SwitchToCanvas);
        e.Handled = true;
    }

    private void OnToggleDone(object sender, RoutedEventArgs e)
    {
        if (_struck) return;
        DetailRequested?.Invoke(this, DetailAction.ToggleDone);
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        if (Vm.Mode == DetailViewModel.DetailMode.Step)
        {
            DetailRequested?.Invoke(this, DetailAction.Delete);
            return;
        }
        if (_struck) return;
        EnterStruck();
        if (Vm.RecurrenceKey == "none")
        {
            DetailRequested?.Invoke(this, DetailAction.Delete);
            return;
        }
        // 重复任务：范围选择交给主窗弹窗（划掉态已进，弹框取消需还原划掉态）
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.DeleteRecurring));
    }

    private void OnStepClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // 阻断冒泡：时间线纸的「点击收节点详情」级联处理器不能覆盖本次打开
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.OpenStep, (sender as Border)?.DataContext as TaskItemViewModel));
    }

    private void OnTimelineNodeClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.OpenNode, (sender as Border)?.DataContext as TimelineNodeViewModel));
    }

    // ===== 分步 DAG rail 与圆圈点击（easytodo.md 任务4） =====

    private void OnVmTimelineChanged()
    {
        ApplyButtons();
        RebuildRail();
    }

    /// <summary>重画 git-graph 图道（2026-11-21 车道布局迁移 NextTodo rail.ts）：
    /// RailEdgeLanes 非空 → 线路驱动：每条依赖边画完整路径（起点圆心 → 弯入车道 → 沿车道竖直下行 → 弯入终点圆心），
    /// 扇出/扇入边共享车道——主干贯穿、逐个分叉弯，同级分支的并列关系由列呈现（不再像顺序链表）；
    /// 颜色按源节点状态（可做/已完成=青绿 #1D6B5C，后置=浅灰 #B9C2BD），灰先画、青绿后画置顶。
    /// RailEdgeLanes 空（超 RailLayout.DefaultMaxLanes 条 / 无边）→ 回退车道驱动：主干/副车道竖线 + 段首 S 弯 + 尾梢。
    /// 圆圈中心取真实布局位置（Loaded 优先级延迟一拍，等容器生成）。</summary>
    private void RebuildRail()
    {
        RailCanvas.Children.Clear();
        if (Vm is null || Vm.Mode != DetailViewModel.DetailMode.Timeline) return;
        if (Vm.TimelineNodes.Count == 0) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            RailCanvas.Children.Clear();
            if (Vm is null || Vm.Mode != DetailViewModel.DetailMode.Timeline) return;
            var nodes = Vm.TimelineNodes;
            if (nodes.Count == 0) return;

            // 实测每行圆心（id → 圆心 + 状态 tone）
            var dots = new Dictionary<Guid, (Point C, string Tone)>();
            for (var i = 0; i < nodes.Count; i++)
            {
                var container = TimelineList.ItemContainerGenerator.ContainerFromIndex(i) as DependencyObject;
                var dot = FindNodeDot(container);
                if (dot is null) continue;
                var c = dot.TransformToVisual(RailCanvas).Transform(new Point(dot.ActualWidth / 2, dot.ActualHeight / 2));
                dots[nodes[i].TargetId] = (c, nodes[i].StatusTone);
            }
            if (dots.Count == 0) return;

            if (Vm.RailEdgeLanes is { Count: > 0 } edgeLanes)
                DrawRailPaths(nodes, dots, Vm.TimelineEdges, edgeLanes, Vm.RailLanes);
            else
                DrawRailLaneFallback(nodes, dots);
        });
    }

    // ===== 线路驱动路径（NextTodo rail.ts 生成式，行高 64→76 等比适配：缓冲 32→38、直行 12→14、控制点 20/24→24/28） =====
    private const double RailLanePitch = 36;    // 车道间距（与 TimelineNodeViewModel.DotMargin 的 ×36 同源）
    private const double RailFirstCenter = 18;  // 第 0 列（主干）圆心 x

    private void DrawRailPaths(
        IReadOnlyList<TimelineNodeViewModel> nodes,
        Dictionary<Guid, (Point C, string Tone)> dots,
        IReadOnlyList<TimelineEdge> edges,
        IReadOnlyDictionary<(Guid From, Guid To), int> edgeLanes,
        int railLanes)
    {
        const double halfRow = 38;  // 半行缓冲（行高 76）：弯只发生在圆点上下各半行内
        static bool Active(string tone) => tone is "done" or "free";
        double X(int col) => RailFirstCenter + col * RailLanePitch;
        var colById = nodes.ToDictionary(n => n.TargetId, n => n.RailColumn);

        RailCanvas.Width = RailFirstCenter + (railLanes - 1) * RailLanePitch + 18;  // 列宽走 VM 绑定，这里只调画线容器

        // 灰线先画、活动线（青绿）后画置顶——共享车道的重叠段活动线可见（NextTodo sort by live）
        var drawable = edges
            .Where(e => dots.ContainsKey(e.From) && dots.ContainsKey(e.To) && edgeLanes.ContainsKey((e.From, e.To)))
            .OrderBy(e => Active(dots[e.From].Tone) ? 1 : 0);
        foreach (var e in drawable)
        {
            var (pa, toneA) = dots[e.From];
            var (pb, _) = dots[e.To];
            var xu = X(colById[e.From]);
            var xl = X(edgeLanes[(e.From, e.To)]);
            var xv = X(colById[e.To]);
            var yu = pa.Y;
            var yv = pb.Y;

            // 与 rail.ts 同构：起点圆心 →（异列）出弯入车道 → 车道竖直下行 →（异列）入弯进终点圆心；同列直落
            var d = $"M {xu:F1},{yu:F1} ";
            if (Math.Abs(xl - xu) > 0.5)
                d += $"L {xu:F1},{yu + 14:F1} C {xu:F1},{yu + 28:F1} {xl:F1},{yu + 24:F1} {xl:F1},{yu + halfRow:F1} ";
            d += $"L {xl:F1},{yv - halfRow:F1} ";
            if (Math.Abs(xl - xv) > 0.5)
                d += $"C {xl:F1},{yv - 24:F1} {xv:F1},{yv - 28:F1} {xv:F1},{yv - 14:F1} ";
            d += $"L {xv:F1},{yv:F1}";
            AddRailCurve(d, GraphBrush(Active(toneA) ? GraphTeal : GraphGrey));
        }
    }

    /// <summary>回退画法（超车道上限 / 无边时）：现行车道驱动——主干按行序竖连、副车道段内竖连 + 段首 S 弯分叉、双车道尾梢。</summary>
    private void DrawRailLaneFallback(IReadOnlyList<TimelineNodeViewModel> nodes, Dictionary<Guid, (Point C, string Tone)> dots)
    {
        const double r = 15;    // 圆圈半径（外圈 30px）
        const double tail = 20; // 车道尾梢
        static bool Active(string tone) => tone is "done" or "free";

        RailCanvas.Width = 70;  // 列宽走 VM 绑定（ApplyRailLayout 已复位 70），这里只调画线容器

        var rows = new List<(Point C, string Tone, bool Lane)>();
        foreach (var n in nodes)
            if (dots.TryGetValue(n.TargetId, out var dot))
                rows.Add((dot.C, dot.Tone, n.RailColumn > 0));
        if (rows.Count == 0) return;

        Point? trunk = null;
        var trunkTone = "wait";
        Point? side = null;
        var sideTone = "wait";

        foreach (var (c, tone, lane) in rows)
        {
            if (!lane)
            {
                if (trunk is { } pt)
                    AddRailLine(new Point(pt.X, pt.Y + r), new Point(c.X, c.Y - r),
                        GraphBrush(Active(trunkTone) ? GraphTeal : GraphGrey));
                trunk = c;
                trunkTone = tone;
                side = null; // 主干行结束当前副车道段，后续副车道节点重新分叉
            }
            else
            {
                if (side is { } sp)
                    AddRailLine(new Point(sp.X, sp.Y + r), new Point(c.X, c.Y - r),
                        GraphBrush(Active(sideTone) ? GraphTeal : GraphGrey));
                else if (trunk is { } tp)
                    AddRailFork(tp, c, r, Active(tone));
                side = c;
                sideTone = tone;
            }
        }

        if (trunk is { } lastTrunk)
            AddRailLine(new Point(lastTrunk.X, lastTrunk.Y + r), new Point(lastTrunk.X, lastTrunk.Y + r + tail),
                GraphBrush(Active(trunkTone) ? GraphTeal : GraphGrey));
        if (side is { } lastSide)
            AddRailLine(new Point(lastSide.X, lastSide.Y + r), new Point(lastSide.X, lastSide.Y + r + tail),
                GraphBrush(Active(sideTone) ? GraphTeal : GraphGrey));
    }

    // ===== git-graph 图道配色（参考版式：deep teal / pale gray） =====
    private static readonly Color GraphTeal = Color.FromRgb(0x1D, 0x6B, 0x5C);
    private static readonly Color GraphGrey = Color.FromRgb(0xB9, 0xC2, 0xBD);
    private static readonly Dictionary<Color, SolidColorBrush> GraphBrushCache = new();

    private static SolidColorBrush GraphBrush(Color c)
    {
        if (GraphBrushCache.TryGetValue(c, out var b)) return b;
        b = new SolidColorBrush(c);
        b.Freeze();
        GraphBrushCache[c] = b;
        return b;
    }

    private void AddRailLine(Point a, Point b, Brush stroke) =>
        AddRailCurve($"M {a.X:F1},{a.Y:F1} L {b.X:F1},{b.Y:F1}", stroke);

    private void AddRailCurve(string data, Brush stroke)
    {
        RailCanvas.Children.Add(new Path
        {
            Data = Geometry.Parse(data),
            Stroke = stroke,
            StrokeThickness = 2.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        });
    }

    /// <summary>副车道段首分叉：从主干竖线竖出、S 弯横入目标圆圈左缘（参考 code.html 的支线路径）。</summary>
    private void AddRailFork(Point trunk, Point target, double r, bool active)
    {
        var y0 = Math.Clamp(target.Y - 46, trunk.Y + r + 4, target.Y - r - 4);
        var ex = target.X - r - 2;
        var dy = Math.Max(10, target.Y - y0);
        var data = Geometry.Parse(
            $"M {trunk.X:F1},{y0:F1} C {trunk.X:F1},{y0 + dy * 0.55:F1} {ex - 16:F1},{target.Y:F1} {ex:F1},{target.Y:F1}");
        RailCanvas.Children.Add(new Path
        {
            Data = data,
            Stroke = GraphBrush(active ? GraphTeal : GraphGrey),
            StrokeThickness = 2.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        });
    }

    private static Ellipse? FindNodeDot(DependencyObject? root)
    {
        if (root is null) return null;
        if (root is Ellipse { Name: "NodeDot" } el) return el;
        var n = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var found = FindNodeDot(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>圆圈点击：实线（可做）=完成切换，已完成为标回未完成；虚线（后置）=三选弹窗（取消/仍要完成/连同前置）。</summary>
    private void OnNodeDotClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // 圆圈点击不打开节点详情，也不触发纸面级联兜底
        if (Vm is null) return;
        var node = (sender as FrameworkElement)?.DataContext as TimelineNodeViewModel;
        if (node is null) return;

        if (node.StatusTone == "wait")
        {
            var choice = StepDependencyDialog.Show(Window.GetWindow(this), node.Label, node.WaitCount,
                Vm.PrerequisiteClosureCount(node.TargetId));
            if (choice is null) return;
            DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.CompleteNode,
                (node.TargetId, choice == StepDependencyChoice.CompleteWithPrerequisites)));
            return;
        }
        DetailRequested?.Invoke(this, new DetailAction(DetailActionKind.CompleteNode, (node.TargetId, false)));
    }

    // 「加一个步骤」输入框与提交逻辑已移除（2026-11-22 用户口径）；步骤创建改走画布放置 + 连线。
    // DetailActionKind.AddStep 与 DetailViewModel.AddStepAsync 保留（画布侧/后续入口复用同一写路径）。

    // ===== 窄屏断点（任务详情-设计文档 §10） =====
    public void ApplyMob(bool mob)
    {
        _compact = mob;
        TitleInput.FontSize = mob ? 25 : 29;
        TitlePlaceholder.FontSize = mob ? 25 : 29;
        TextBlock.SetLineHeight(TitleInput, mob ? 34 : 39);
        foreach (var v in new[] { TimeValue, RemValue, RepValue }) v.FontSize = mob ? 16 : 18;
        DoneLabel.FontSize = DelLabel.FontSize = mob ? 19 : 21;
        var indent = mob ? 44 : 74;
        TitleRow.Margin = new Thickness(indent, 24, mob ? 6 : 14, 0);
        MetaRow.Margin = new Thickness(indent, 14, mob ? 6 : 14, 0);
        BodyBox.Margin = new Thickness(indent, 0, mob ? 6 : 14, 0);
        StepsListPanel.Margin = new Thickness(indent, 8, mob ? 6 : 14, 8);
        BindLine.Margin = new Thickness(mob ? 28 : 56, 8, 0, 10);
        GradeLayer.Margin = new Thickness(0, mob ? 196 : 168, mob ? 16 : 30, 0);
        GradeText.FontSize = mob ? 42 : 52;
        HeadCompose.Margin = new Thickness(mob ? 16 : 26, 14, mob ? 16 : 26, 0);
        ActRow.Margin = new Thickness(mob ? 38 : 68, 0, mob ? 16 : 38, 10);
        UpdateLeftNavigation();
        RebuildRail(); // 字号/缩进变了，行高与圆圈中心随之变化，rail 重画
    }
}

public enum DetailActionKind
{
    Back,
    Close,
    ToggleDone,
    Delete,
    DeleteRecurring,
    OpenStep,
    OpenNode,
    AddStep,
    SwitchToCanvas,
    FocusLeft,

    /// <summary>时间线圆圈点击（easytodo.md 任务4）：Payload=(Guid nodeId, bool withPrerequisites)。
    /// 实线圆圈=完成切换；虚线圆圈经三选弹窗（仍要完成 / 连同前置一起完成）。</summary>
    CompleteNode,
}

/// <summary>详情纸 → 主窗的操作请求（避免 DetailSheet 直接持有服务）。</summary>
public sealed record DetailAction(DetailActionKind Kind, object? Payload = null)
{
    public static DetailAction Back { get; } = new(DetailActionKind.Back);
    public static DetailAction Close { get; } = new(DetailActionKind.Close);
    public static DetailAction ToggleDone { get; } = new(DetailActionKind.ToggleDone);
    public static DetailAction Delete { get; } = new(DetailActionKind.Delete);
    public static DetailAction SwitchToCanvas { get; } = new(DetailActionKind.SwitchToCanvas);
}