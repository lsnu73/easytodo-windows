using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;
using easyTodo.Core;
using easyTodo.Core.Models;
using Serilog;

namespace easyTodo.App.Views;

/// <summary>
/// 应用内提醒弹窗（2026-11-22 航空信封版式，360×180）：右下滑入，
/// 完成 / 延期15分钟（箭头下拉 30分钟·1小时·2小时·1天）/ 关闭；
/// 动作盖浅绿章（印章标注对应延期分钟数），1.5s 后滑出，队列逐封弹出。
/// 入场只动位移/缩放（无旋转、无透明度淡入）且在 Show 之后才开始播，
/// 信封任何时刻都完整可见、与屏幕平行、不随失焦关闭。
/// </summary>
public partial class ReminderPopupWindow : Window
{
    private readonly TodoService _service;
    private readonly ReminderScheduler _scheduler;
    private readonly Action _playSound;
    private readonly ObservableCollection<ReminderRow> _queue = [];
    private readonly List<UIElement> _sealTransients = [];
    private ReminderRow? _current;
    private int _mailNo;
    private bool _closing;
    private bool _busy;
    private bool _acted;

    private static readonly Brush SealInk = new SolidColorBrush(Color.FromRgb(0x7F, 0xAE, 0x97));

    private sealed record ReminderRow(TodoTask Task);

    /// <summary>用户未完成/延期就关闭提醒（含关闭按钮、Esc、应用退出）时触发，用于补写通知中心。</summary>
    public event Action<TodoTask>? ReminderDismissed;

    public ReminderPopupWindow(TodoService service, ReminderScheduler scheduler, Action? playSound = null)
    {
        InitializeComponent();
        _service = service;
        _scheduler = scheduler;
        _playSound = playSound ?? (() => System.Media.SystemSounds.Exclamation.Play());
        BuildPostmarkArc();
        var desktop = SystemParameters.WorkArea;
        Left = Math.Max(desktop.Left, desktop.Right - Width - 18);
        Top = Math.Max(desktop.Top, desktop.Bottom - Height - 18);
        Closing += (_, _) =>
        {
            _closing = true;
            RaiseUnhandled();
        };
    }

    /// <summary>邮戳弧形 PARAVION：逐字母沿上半圆（半径 27，与邮戳同心）切线排布。</summary>
    private void BuildPostmarkArc()
    {
        const string word = "PARAVION";
        const double cx = 48, cy = 48, radius = 27;
        const double startDeg = -150, spanDeg = 120;
        for (int i = 0; i < word.Length; i++)
        {
            double angle = startDeg + spanDeg * i / (word.Length - 1);
            double rad = angle * Math.PI / 180;
            var letter = new TextBlock
            {
                Text = word[i].ToString(),
                FontFamily = (FontFamily)Resources["MonoFont"],
                FontSize = 9,
                Foreground = SealInk,
                Opacity = .68,
                Width = 12,
                Height = 11,
                TextAlignment = TextAlignment.Center,
                RenderTransformOrigin = new Point(.5, .5),
                RenderTransform = new RotateTransform(angle),
            };
            Canvas.SetLeft(letter, cx + radius * Math.Sin(rad) - 6);
            Canvas.SetTop(letter, cy - radius * Math.Cos(rad) - 5.5);
            PostmarkCanvas.Children.Add(letter);
        }
    }

    /// <summary>追加到期任务；无内容则不开窗。正在展示/已排队的任务去重。</summary>
    public void AddRange(IEnumerable<TodoTask> tasks)
    {
        var added = false;
        foreach (var t in tasks)
        {
            if (_current?.Task.Id == t.Id || _queue.Any(r => r.Task.Id == t.Id)) continue;
            _queue.Add(new ReminderRow(t));
            added = true;
        }

        if (!added) return;
        // 先上屏再播滑入：动画若在 Show 之前 Begin，时钟可能不走针导致信封停在半途
        // （实测卡在 ~24px 位移，右花边被窗口右缘裁掉）
        Show();
        Activate();
        if (_current is null) ShowNext();
    }

    // ---------- 展示 ----------

    /// <summary>弹出队首任务：填充信封字段后滑入；队列空则关窗。</summary>
    private void ShowNext()
    {
        if (_closing) return;
        var row = _queue.FirstOrDefault();
        if (row is null) { Close(); return; }
        _queue.Remove(row);
        _current = row;
        _acted = false;
        _mailNo++;

        MailTag.Text = $"TODO / {_mailNo:00}";
        RegisteredTag.Text = $"REGISTERED · {_mailNo:0000}";
        TaskTitle.Text = row.Task.Title;
        if (row.Task.ReminderAt is { } at)
        {
            DueTimeText.Text = $"{at:MM-dd} 周{"日一二三四五六"[(int)at.DayOfWeek % 7]} {at:HH:mm}";
            PostmarkDate.Text = at.ToString("MM.dd");
            PostmarkTime.Text = at.ToString("HH:mm");
        }
        else
        {
            DueTimeText.Text = "未定时";
            PostmarkDate.Text = "--.--";
            PostmarkTime.Text = "--:--";
        }

        ResetSealLayer();
        HideFlyout();
        _playSound();
        PlayPopIn();
    }

    // ---------- 动作 ----------

    private void OnComplete(object sender, RoutedEventArgs e) => RunActionAsync(complete: true, minutes: 0);

    /// <summary>延期按钮主点击：默认 15 分钟。</summary>
    private void OnSnoozeClick(object sender, RoutedEventArgs e) => RunActionAsync(complete: false, minutes: 15);

    private void OnFlyoutToggle(object sender, RoutedEventArgs e) =>
        SnoozeFlyout.Visibility = SnoozeFlyout.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>下拉菜单项：Tag=延期分钟数（30/60/120/1440）。</summary>
    private void OnSnoozeMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag || !int.TryParse(tag, out var minutes)) return;
        RunActionAsync(complete: false, minutes: minutes);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => DismissAsync();

    private async void RunActionAsync(bool complete, int minutes)
    {
        if (_busy || _current is not { } current) return;
        _busy = true;
        _acted = true;
        HideFlyout();
        Stamp(complete, minutes);
        try
        {
            if (complete) await _service.CompleteAsync(current.Task.Id);
            else await _scheduler.SnoozeAsync(current.Task.Id, minutes);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "提醒弹窗动作保存失败，任务 {TaskId}，完成 {Complete}，延期分钟 {Minutes}",
                current.Task.Id, complete, minutes);
        }
        await SettleAndAdvanceAsync();
    }

    private async void DismissAsync()
    {
        if (_busy || _current is not { } current) return;
        _busy = true;
        HideFlyout();
        _current = null;
        ReminderDismissed?.Invoke(current.Task);
        PlayFlyOut();
        await Task.Delay(Motion(480));
        _busy = false;
        ShowNext();
    }

    /// <summary>盖章展示 1.5s（定稿时长）→ 滑出（430ms）→ 下一封或关窗。</summary>
    private async Task SettleAndAdvanceAsync()
    {
        await Task.Delay(Motion(700));
        PlayFlyOut();
        await Task.Delay(Motion(430));
        _current = null;
        _acted = false;
        _busy = false;
        ShowNext();
    }

    /// <summary>窗口关闭时把当前未处理和仍排队中的提醒补写为待办到期记录。</summary>
    private void RaiseUnhandled()
    {
        if (_current is { } current && !_acted) ReminderDismissed?.Invoke(current.Task);
        foreach (var row in _queue) ReminderDismissed?.Invoke(row.Task);
        _queue.Clear();
        _current = null;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (SnoozeFlyout.Visibility == Visibility.Visible) { HideFlyout(); return; }
        DismissAsync();
    }

    // ---------- 延期下拉 ----------

    private void HideFlyout() => SnoozeFlyout.Visibility = Visibility.Collapsed;

    /// <summary>点击信封空白处收起下拉（点菜单项不收）。</summary>
    private void Paper_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (SnoozeFlyout.Visibility != Visibility.Visible) return;
        if (e.OriginalSource is DependencyObject src && SnoozeFlyout.IsAncestorOf(src)) return;
        HideFlyout();
    }

    // ---------- 动画 ----------

    /// <summary>滑入：只动位移/缩放，无旋转（与屏幕保持平行）、无透明度淡入——
    /// 内容从第一帧起就完整可见；位移量压到窗口边距内，即使时钟停走也不会裁掉花边。</summary>
    private void PlayPopIn()
    {
        Paper.BeginAnimation(OpacityProperty, null);
        Paper.Opacity = 1;
        if (!MainWindow.AnimationsEnabled)
        {
            PaperShift.X = PaperShift.Y = 0;
            PaperScale.ScaleX = PaperScale.ScaleY = 1;
            return;
        }
        PaperShift.X = 12;
        PaperShift.Y = 6;
        PaperScale.ScaleX = PaperScale.ScaleY = 0.955;

        var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };
        var sb = new Storyboard();
        Add(sb, PaperShift, TranslateTransform.XProperty, Dbl(0, 460, ease));
        Add(sb, PaperShift, TranslateTransform.YProperty, Dbl(0, 460, ease));
        Add(sb, PaperScale, ScaleTransform.ScaleXProperty, Dbl(1, 460, ease));
        Add(sb, PaperScale, ScaleTransform.ScaleYProperty, Dbl(1, 460, ease));
        sb.Begin(Paper, true);
    }

    /// <summary>滑出：向右平移淡出（时长 520ms 的 2/3 ≈ 350ms），无旋转（保持与屏幕平行）。</summary>
    private void PlayFlyOut()
    {
        if (!MainWindow.AnimationsEnabled)
        {
            Paper.BeginAnimation(OpacityProperty, null);
            Paper.Opacity = 0;
            return;
        }
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        var sb = new Storyboard();
        Add(sb, Paper, OpacityProperty, Dbl(0, 300, ease, 80));
        Add(sb, PaperShift, TranslateTransform.XProperty, Dbl(425, 300, ease, 80));
        Add(sb, PaperShift, TranslateTransform.YProperty, Dbl(9, 300, ease, 80));
        sb.Begin(Paper, true);
    }

    /// <summary>盖章：已完成（DONE·日期）或已延后（DELAY·+N MIN，分钟数与所选时长一致）。</summary>
    private void Stamp(bool done, int minutes)
    {
        SealWord.Text = done ? "已完成" : $"已延后 {Describe(minutes)}";
        SealWord.FontSize = done ? 30 : 23;
        SealSub.Text = done ? $"DONE · {DateTimeOffset.Now:MM-dd}" : $"DELAY · +{minutes} MIN";

        SealStamp.Visibility = Visibility.Visible;
        SealStamp.BeginAnimation(OpacityProperty, null);
        SealStamp.Opacity = .86;
        if (!MainWindow.AnimationsEnabled)
        {
            SealScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            SealScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            SealRot.BeginAnimation(RotateTransform.AngleProperty, null);
            SealScale.ScaleX = SealScale.ScaleY = 1;
            SealRot.Angle = -8;
            return;
        }

        // 印章落点中心与标题区域重合（34+105, 68+30）
        const double cx = 139, cy = 98;
        SpawnRipple(cx, cy);
        SpawnFibers(cx, cy);

        var sb = new Storyboard();
        Add(sb, SealScale, ScaleTransform.ScaleXProperty, Frames((2.6, 0), (0.93, 190), (1.045, 257), (1.0, 330)));
        Add(sb, SealScale, ScaleTransform.ScaleYProperty, Frames((2.6, 0), (0.93, 190), (1.045, 257), (1.0, 330)));
        Add(sb, SealRot, RotateTransform.AngleProperty, Frames((-16.0, 0), (-6.0, 190), (-9.5, 257), (-8.0, 330)));
        sb.Begin(SealLayer, true);
    }

    private void SpawnRipple(double cx, double cy)
    {
        var ripple = new Ellipse
        {
            Width = 12,
            Height = 12,
            Stroke = SealInk,
            StrokeThickness = 2,
            Opacity = .32,
            RenderTransformOrigin = new Point(.5, .5),
        };
        var scale = new ScaleTransform();
        ripple.RenderTransform = scale;
        Canvas.SetLeft(ripple, cx - 6);
        Canvas.SetTop(ripple, cy - 6);
        SealLayer.Children.Add(ripple);
        _sealTransients.Add(ripple);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var sb = new Storyboard { Duration = Motion(540) };
        Add(sb, scale, ScaleTransform.ScaleXProperty, new DoubleAnimation(0.2, 7, Motion(540)) { EasingFunction = ease });
        Add(sb, scale, ScaleTransform.ScaleYProperty, new DoubleAnimation(0.2, 7, Motion(540)) { EasingFunction = ease });
        Add(sb, ripple, OpacityProperty, new DoubleAnimation(.32, 0, Motion(540)));
        sb.Completed += (_, _) => SealLayer.Children.Remove(ripple);
        sb.Begin(SealLayer, true);
    }

    /// <summary>印泥飞溅：8 根放射短线（先沿 -Y 位移再旋转，基点即纸面落点）。</summary>
    private void SpawnFibers(double cx, double cy)
    {
        for (int i = 0; i < 8; i++)
        {
            double angle = i * 45 + Random.Shared.Next(-12, 13);
            double dist = 47 + Random.Shared.Next(47);
            var line = new Line { X1 = 0, Y1 = 0, X2 = 0, Y2 = 10, Stroke = SealInk, StrokeThickness = 1.2, Opacity = .5 };
            var shift = new TranslateTransform { Y = -8 };
            var rot = new RotateTransform { Angle = angle };
            line.RenderTransform = new TransformGroup { Children = { shift, rot } };
            Canvas.SetLeft(line, cx - 1);
            Canvas.SetTop(line, cy);
            SealLayer.Children.Add(line);
            _sealTransients.Add(line);

            var sb = new Storyboard { Duration = Motion(540) };
            Add(sb, shift, TranslateTransform.YProperty,
                new DoubleAnimation(-8, -dist, Motion(540)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            Add(sb, line, OpacityProperty, new DoubleAnimation(.5, 0, Motion(540)));
            sb.Completed += (_, _) => SealLayer.Children.Remove(line);
            sb.Begin(SealLayer, true);
        }
    }

    private void ResetSealLayer()
    {
        foreach (var el in _sealTransients) SealLayer.Children.Remove(el);
        _sealTransients.Clear();
        SealStamp.Visibility = Visibility.Hidden;
    }

    // ---------- 动画小工具 ----------

    private static TimeSpan Motion(int milliseconds) =>
        PaperMotion.Scale(TimeSpan.FromMilliseconds(milliseconds));

    private static DoubleAnimation Dbl(double to, int ms, IEasingFunction? ease = null, int beginMs = 0) =>
        new(to, Motion(ms))
        {
            EasingFunction = ease,
            BeginTime = beginMs > 0 ? Motion(beginMs) : null,
        };

    /// <summary>关键帧动画（末帧时刻即总时长），段间用减速曲线近似设计稿的 cubic-bezier。</summary>
    private static DoubleAnimationUsingKeyFrames Frames(params (double Value, int Ms)[] frames)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var kf = new DoubleAnimationUsingKeyFrames { Duration = Motion(frames[^1].Ms) };
        foreach (var (value, ms) in frames)
            kf.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromTimeSpan(Motion(ms))) { EasingFunction = ease });
        return kf;
    }

    private static void Add(Storyboard sb, DependencyObject target, DependencyProperty prop, AnimationTimeline anim)
    {
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, new PropertyPath(prop));
        sb.Children.Add(anim);
    }

    /// <summary>延期时长中文描述（印章/Toast 同源口径）。</summary>
    private static string Describe(int minutes) => minutes switch
    {
        >= 1440 when minutes % 1440 == 0 => $"{minutes / 1440} 天",
        >= 60 when minutes % 60 == 0 => $"{minutes / 60} 小时",
        _ => $"{minutes} 分钟",
    };
}
