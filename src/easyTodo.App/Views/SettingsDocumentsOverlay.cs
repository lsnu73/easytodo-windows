using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using easyTodo.App.Ai;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Path = System.IO.Path;

namespace easyTodo.App.Views;

/// <summary>一袋资料 = 一个设置项（分类）。Entries 供标题搜索（条目文本）；编辑器按分类内联构建。</summary>
public sealed record SettingsCategory(string Key, string Title, string[] Entries, string Hint);

/// <summary>
/// 设置资料卷（2026-11-23 重构，取代绳扣档案袋）：设置 = 四张「资料」卷宗文档直接摊在桌面上。
/// - 点标题栏「设置」→ 四张资料从设置按钮处被「扔」到桌上散开（打开动画），其中一张（上次浏览优先）
///   以纸张模型大小居中可编辑，其余三张歪斜错落压在它左右空档（倾角、大小、高低都不一致，不与台面待办纸槽位对齐；
///   窗口缩到左右放不下才改压上下两侧），预览只露纸心标题，点击即换到中央、原中央资料退回自己的槽位（每张有固定卷号槽位，其余资料纹丝不动）。
/// - 不压暗背景：命中遮罩透明，只吞点击，保留「一层纸堆在另一层纸上」的桌面观感。
/// - 资料直接改写设置项：同步 / AI / 桌面组件为内联表单（文本防抖 500ms 自动存档、胶囊与开关即时存档），
///   快捷键 / 关于为静态资料页；存档在页眉右侧盖「已存档 HH:mm」渐隐注记。
/// - 没有档案袋本体与封口搜索宿主：标题搜索框常驻标题栏，设置打开时由主窗切换为搜设置条目。
/// - 开合只认标题栏「设置」按钮（Ctrl+Alt+S 同一路径）：点空白不收回资料；Esc 先收 AI 级联纸，再吞掉本次按键。
/// 全部动画遵守 MainWindow.AnimationsEnabled：关闭时直接落位不播放。
/// </summary>
public sealed class SettingsDocumentsOverlay : Grid
{
    /// <summary>快捷键页索引分组：同一功能的键位排在同一块里，分页时整块挪页、不跨页拆开。</summary>
    /// <remarks>ActionId 非空 = 可改绑动作，动作名与键位一律取 <see cref="HotkeyService"/> 表（本表不复制文案）；
    /// ActionId 为 null = 固定键位（多功能入口/链路/成对键），Key 与 Label 由本表给出。</remarks>
    private static readonly (string Title, string Sub, (string? ActionId, string? Key, string? Label)[] Items)[] HotkeyGroups =
    [
        (
            "画布", "C A N V A S",
            [
                ("canvas.remove", null, null),
                ("canvas.delete", null, null),
            ]
        ),
        (
            "入口", "E N T R Y",
            [
                ("search.focus", null, null),
                ("task.create", null, null),
                ("settings.toggle", null, null),
                ("app.show", null, null),
            ]
        ),
        (
            "通用", "G E N E R A L",
            [
                (null, "Enter", "记下 / 确认"),
                (null, "Esc", "逐层收纸 / 取消"),
            ]
        ),
        (
            "待办纸直达", "D I G I T S",
            [
                ("page.todo.today", null, null),
                ("page.todo.tomorrow", null, null),
                ("page.todo.week", null, null),
                ("page.todo.calendar", null, null),
                ("page.todo.canvas", null, null),
                ("page.todo.undated", null, null),
                ("page.todo.trash", null, null),
            ]
        ),
        (
            "设置资料直达", "D I G I T S",
            [
                ("page.settings.sync", null, null),
                ("page.settings.widget", null, null),
                ("page.settings.ai", null, null),
                ("page.settings.hotkey", null, null),
                ("page.settings.about", null, null),
            ]
        ),
    ];

    /// <summary>快捷键页的搜索条目由分组表反推，避免与页面上的动作名各写一份。</summary>
    private static string[] HotkeySearchEntries()
    {
        var list = new List<string>();
        foreach (var (title, _, items) in HotkeyGroups)
        {
            list.Add(title);
            foreach (var (actionId, key, label) in items)
            {
                if (actionId is null) list.Add($"{key}：{label}");
                else if (actionId.StartsWith("page.", StringComparison.Ordinal) &&
                         PageNavigationService.Find(actionId["page.".Length..]) is { } page)
                    list.Add(page.Title);
                else list.Add(HotkeyService.Find(actionId)?.Title ?? actionId);
            }
        }
        list.Add("全部恢复默认键位");
        return [.. list];
    }

    private static readonly SettingsCategory[] Categories =
    [
        new("sync", "同步连接", ["角色（主机 / 客户端）", "主机地址", "配对", "配对码", "复制配对码", "已连接设备", "已配对设备", "撤销设备", "修改名字", "断开连接"], ""),
        new("widget", "桌面组件", ["启用组件", "在其他应用中显示"], ""),
        new("ai", "AI 任务生成", ["添加模型厂商", "模型厂商", "Base URL", "API Key（加密落盘）", "获取模型列表", "自定义参数", "思考强度", "高级设置", "重新加载配置文件"], ""),
        new("hotkey", "快捷键", HotkeySearchEntries(), ""),
        new("about", "关于", ["easyTodo · 纸堆原型", "启动", "开机自启动", "通知", "即时弹出通知", "仅显示未读通知数量", "近7天通知", "更新", "检查更新", "自动检查更新", "数据目录 %APPDATA%\\easyTodo"], ""),
    ];

    /// <summary>散落态槽位（窗口够宽时用，按资料卷号一一对应，换位时其余资料不动）：
    /// Dx = 纸心相对中央纸左/右缘的偏移（负=靠左缘向外，正=靠右缘向外，单位为预览宽），
    /// Dy = 纸心相对中央纸上缘的偏移（单位为中央纸高），Rot/Scale 每张自定。
    /// 左右深浅、高低、倾角、大小都不一致，故意不与台面待办纸的槽位对齐；纸心都落在空档里，标题不被中央纸盖住。</summary>
    private static readonly (double Dx, double Dy, double Rot, double Scale)[] ScatterSlots =
    [
        (-.52, .13, -12.5, .60),
        (.46, .06, 8.5, .53),
        (-.40, .88, 5.5, .49),
        (.55, .94, -10.5, .62),
        (-.34, .50, -5.5, .55),
    ];

    /// <summary>条带态槽位（窗口缩窄、左右放不下预览时退回，同样按卷号对应）：fx = 相对窗口中心的横向比例，fy = 条带内微调，rot = 倾角。
    /// 0/1 压中央纸上缘、2/3 压下缘，纸面跨骑所在条带中线，被窗口缘与中央纸各遮一头，露出的中段就是标题。</summary>
    private static readonly (double Fx, double Fy, double Rot)[] SideSlots =
    [
        (-.30, -.012, -7),
        (.29, .010, 6),
        (-.38, .012, 5),
        (.00, -.010, -6.5),
        (.38, .010, 7),
    ];

    private const double SideGutter = 20;  // 中央纸左右保留
    private const double CascadeOverlap = 42; // 模型纸只压住 AI 纸右缘，保留两张纸各自的主体
    private const double BandMin = 30;     // 条带态下上/下预览带的最小高度：窗口再矮就带动中央纸同步缩小
    private const double TitleBarSafe = 38;
    private const double PreviewScaleDefault = .58;

    private readonly SettingsViewModel _vm;
    private readonly HotkeyService _hotkeys;
    private readonly PageNavigationService _pageNavigation;
    private readonly Infrastructure.Sync.SyncUiService? _syncUi;
    private readonly Rectangle _dim;
    private readonly Canvas _docsCanvas;
    private readonly List<DocSheet> _docs = [];
    private readonly Dictionary<(DependencyObject Target, DependencyProperty Prop), double> _animTargets = [];
    private readonly Dictionary<ContentControl, (double Offset, int Generation)> _scrollRestore = [];
    private int _scrollRestoreGeneration;
    private DocSheet? _frontDoc;
    private DocSheet? _aiDetailDoc;
    private Button? _aiDetailBackButton;
    private string? _pendingCategoryKey;
    private bool _openAfterClose;
    private bool _aiCascadeOpen;
    private bool _aiDetailClosing;
    private string? _expandedAiProviderId;
    private string? _expandedAdvancedAiProviderId;
    private string? _deleteArmedAiProviderId;
    private string? _deleteArmedModelId;
    private (string TagPrefix, AiThinkingLevelDraft Level)? _deleteArmedThinkingLevel;
    private (string TagPrefix, AiParamDraft Param)? _deleteArmedParam;
    private string? _modelDetailProviderId;
    private string? _lastFrontKey;
    private HotkeyAction? _capturing;          // 快捷键录入中：下一次完整按键（修饰键+实体键）即为新键位
    private PageNavigationTarget? _capturingPage;
    private KeyEventHandler? _captureHandler;
    private Button? _capturingTag;
    private Button? _capturingPageTag;
    private TextBlock? _hotkeyNote;
    private readonly Dictionary<string, Button> _hotkeyTags = [];
    private readonly Dictionary<string, Button> _pageTags = [];
    private readonly List<FrameworkElement> _hotkeyPages = []; // 快捷键页分页正文（每页一个双列 Grid，块整块装箱）
    private ContentControl? _pairedDevicesHost;
    private bool _busy; // 开合动画进行中防重入
    private Point _origin = new(120, 20); // 「设置」按钮中心（资料抛出/收回的起点）
    private double _paperW = 620, _paperH = 640;
    private readonly DispatcherTimer _saveTimer;
    private Action? _pendingSave;
    private int _suppress; // 程序化回写编辑器时抑制 TextChanged → 存档链路
    private bool _aiAutoSaving;

    public bool IsOpen { get; private set; }
    public bool IsAiCascadeOpen => _aiCascadeOpen;

    public bool CloseTopLayer()
    {
        if (!_aiCascadeOpen) return false;
        CloseAiCascade();
        return true;
    }

    /// <summary>快捷键录入中：主窗要让路——录入期间任何按键都归录入器，不再触发收纸/切纸/开设置。</summary>
    public bool IsCapturingHotkey => _capturing is not null || _capturingPage is not null;

    /// <summary>资料摊开（动画启动后）；主窗把标题搜索框切到「搜设置条目」模式。</summary>
    public event Action? Opened;

    /// <summary>资料收回开始；主窗把搜索框切回「搜待办」模式。</summary>
    public event Action? Closed;

    public SettingsDocumentsOverlay(
        SettingsViewModel vm,
        HotkeyService hotkeys,
        PageNavigationService pageNavigation,
        Infrastructure.Sync.SyncUiService? syncUi = null)
    {
        _vm = vm;
        _hotkeys = hotkeys;
        _pageNavigation = pageNavigation;
        _syncUi = syncUi;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;

        // 命中遮罩：透明铺满窗口，只吞点击不压暗（2026-11-23 用户口径：底部纸堆保持原亮度作衬底）。
        // 点它不再收回资料——开/合只认标题栏「设置」按钮（2026-11-24 用户口径），所以这里只 e.Handled 吞掉。
        _dim = new Rectangle { Fill = Brushes.Transparent };
        _dim.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _dim.MouseRightButtonDown += (_, e) => e.Handled = true;
        SetZIndex(_dim, 0);
        Children.Add(_dim);

        // 资料层
        _docsCanvas = new Canvas { ClipToBounds = false };
        SetZIndex(_docsCanvas, 1);
        Children.Add(_docsCanvas);

        // 底部提示条（不参与命中，点击落到命中遮罩 = 收回；bottom 40 避开主窗桌面提示行）
        // _hint = new TextBlock
        // {
        //     Text = "点击资料换到中央 · 直接改写即自动存档 · 收卷请再点「设置」",
        //     FontSize = 12,
        //     FontFamily = Serif(),
        //     Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xC9, 0x5A)),
        //     HorizontalAlignment = HorizontalAlignment.Center,
        //     VerticalAlignment = VerticalAlignment.Bottom,
        //     Margin = new Thickness(0, 0, 0, 40),
        //     IsHitTestVisible = false,
        // };
        // SetZIndex(_hint, 2);
        // Children.Add(_hint);

        // 文本防抖存档（与详情纸 500ms 防抖同口径）：只保留最后一次待存动作
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            RunPendingSave();
        };

        for (var i = 0; i < Categories.Length; i++)
        {
            var doc = new DocSheet(Categories[i]) { Index = i, Host = this };
            _docs.Add(BuildSheet(doc));
            _docsCanvas.Children.Add(doc);
        }

        _aiDetailDoc = new DocSheet(new SettingsCategory("ai-detail", "模型配置", [], "AI 模型的右侧级联资料"))
        {
            Index = Categories.Length,
            Host = this,
        };
        BuildSheet(_aiDetailDoc);
        _aiDetailDoc.ChipText.Text = "级 联";
        _aiDetailDoc.Visibility = Visibility.Collapsed;
        _docsCanvas.Children.Add(_aiDetailDoc);

        if (_syncUi is not null) _syncUi.PairedDevicesChanged += OnPairedDevicesChanged;
        SizeChanged += (_, _) => { if (IsOpen && !_busy) ApplyLayout(animate: false); };
    }

    // ===== 开合 =====

    public void Toggle(Point origin)
    {
        if (IsOpen) Close();
        else Open(origin);
    }

    /// <summary>摊开资料：从 <paramref name="origin"/>（设置按钮中心）把整摞资料抛到桌上散开。</summary>
    public void Open(Point origin)
    {
        if (IsOpen || _busy) return;
        _origin = origin;
        _aiCascadeOpen = false;
        _expandedAiProviderId = null;
        _expandedAdvancedAiProviderId = null;
        _deleteArmedAiProviderId = null;
        _deleteArmedThinkingLevel = null;
        _modelDetailProviderId = null;
        IsOpen = true;
        IsHitTestVisible = true;
        Visibility = Visibility.Visible;
        UpdateLayout(); // 立即完成一次布局：Collapsed 期间 ActualWidth=0，不先铺开资料坐标全错

        ApplyLayout(animate: false); // 先把最终位姿（Canvas.Left/Top / 倾角 / 缩放）算好

        // 先冻结背景再开始飞行：背景截图与实时模糊的成本落在动画之前，动画期间不再重绘桌面
        Opened?.Invoke();

        var animate = MainWindow.AnimationsEnabled;
        if (!animate) return;

        _busy = true;
        var t = new DispatcherTimer { Interval = PaperMotion.CurrentDuration + TimeSpan.FromMilliseconds(80) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            _busy = false;
            FlushPendingCategory();
        };
        t.Start();

        // // 提示条与资料纸同时淡入，统一使用纸张切换标准时长
        // _hint.Opacity = 0;
        // Choreograph(_hint, OpacityProperty, 1, animate: true, PaperMotion.CurrentDuration, TimeSpan.Zero);

        // 所有资料从按钮处的一小摞纸起飞：位移带轻微过冲（Snack 曲线）、倾角从歪斜回正到各自槽位
        var durMs = PaperMotion.CurrentDuration.TotalMilliseconds;
        for (var i = 0; i < _docs.Count; i++)
        {
            var doc = _docs[i];
            var dx = _origin.X + Jitter(i, 16) - (CanvasLeft(doc) + _paperW / 2);
            var dy = _origin.Y + Jitter(i + 7, 12) - (CanvasTop(doc) + _paperH / 2);

            doc.Trans.X = dx;
            doc.Trans.Y = dy;
            doc.Rot.Angle = doc.SlotRot + (i % 2 == 0 ? -18 : 16);
            doc.Scale.ScaleX = doc.Scale.ScaleY = .1;
            doc.Opacity = 0;

            Animate(doc.Trans, TranslateTransform.XProperty, 0, durMs, TimeSpan.Zero, CubicBezierEase.Snack);
            Animate(doc.Trans, TranslateTransform.YProperty, 0, durMs, TimeSpan.Zero, CubicBezierEase.Snack);
            Animate(doc.Rot, RotateTransform.AngleProperty, doc.SlotRot, durMs, TimeSpan.Zero, CubicBezierEase.Paper);
            Animate(doc.Scale, ScaleTransform.ScaleXProperty, doc.SlotScale, durMs, TimeSpan.Zero, CubicBezierEase.Snack);
            Animate(doc.Scale, ScaleTransform.ScaleYProperty, doc.SlotScale, durMs, TimeSpan.Zero, CubicBezierEase.Snack);
            AnimateOpacity(doc, doc.SlotOpacity);
        }
    }

    public void Close()
    {
        if (!IsOpen || _busy) return;
        _pendingCategoryKey = null;
        if (_aiCascadeOpen) CloseAiCascade();
        IsOpen = false;
        _aiCascadeOpen = false;
        _modelDetailProviderId = null;
        EndCapture(); // 录键位中途收卷也要摘掉窗级钩子
        FlushSave();
        Closed?.Invoke();
        var animate = MainWindow.AnimationsEnabled;
        if (animate)
        {
            _busy = true;
            var t = new DispatcherTimer { Interval = PaperMotion.CurrentDuration + TimeSpan.FromMilliseconds(30) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                _busy = false;
                Visibility = Visibility.Collapsed;
                IsHitTestVisible = false;
                if (_openAfterClose)
                {
                    _openAfterClose = false;
                    Open(_origin);
                }
            };
            t.Start();
            // Choreograph(_hint, OpacityProperty, 0, animate: true, PaperMotion.CurrentDuration, TimeSpan.Zero);

            // 所有资料同时飞回设置按钮处，统一使用纸张切换标准时长
            var durMs = PaperMotion.CurrentDuration.TotalMilliseconds;
            for (var i = 0; i < _docs.Count; i++)
            {
                var doc = _docs[i];
                var dx = _origin.X + Jitter(i, 16) - (CanvasLeft(doc) + _paperW / 2);
                var dy = _origin.Y + Jitter(i + 7, 12) - (CanvasTop(doc) + _paperH / 2);

                Animate(doc.Trans, TranslateTransform.XProperty, dx, durMs, TimeSpan.Zero, CubicBezierEase.Paper);
                Animate(doc.Trans, TranslateTransform.YProperty, dy, durMs, TimeSpan.Zero, CubicBezierEase.Paper);
                Animate(doc.Rot, RotateTransform.AngleProperty, doc.SlotRot + (i % 2 == 0 ? -14 : 12), durMs, TimeSpan.Zero, CubicBezierEase.Paper);
                Animate(doc.Scale, ScaleTransform.ScaleXProperty, .1, durMs, TimeSpan.Zero, CubicBezierEase.Paper);
                Animate(doc.Scale, ScaleTransform.ScaleYProperty, .1, durMs, TimeSpan.Zero, CubicBezierEase.Paper);
                AnimateOpacity(doc, 0);
            }
        }
        else
        {
            Visibility = Visibility.Collapsed;
            IsHitTestVisible = false;
            // _hint.Opacity = 0;
        }
    }

    private static double CanvasLeft(DocSheet doc) => double.IsNaN(Canvas.GetLeft(doc)) ? 0 : Canvas.GetLeft(doc);
    private static double CanvasTop(DocSheet doc) => double.IsNaN(Canvas.GetTop(doc)) ? 0 : Canvas.GetTop(doc);

    /// <summary>确定性的小抖动（同一张纸每次落点一致），让纸摞起点不齐。</summary>
    private static double Jitter(int seed, double amp) => Math.Sin(seed * 1.7) * amp;

    /// <summary>资料落位：当前资料居中可编辑（纸张模型大小），其余三张按窗口宽裕度选排法——
    /// 左右空档够放纸心 = 散落态（高低错落、倾角与大小各异）；空档不够 = 条带态（压到中央纸上下两侧）。</summary>
    private void ApplyLayout(bool animate)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 10 || h <= 10) return;

        // 纸张模型大小（与主窗中央纸同基准 620×640）：窗口大于「纸张 + 边距」时恒为模型尺寸，
        // 只有窗口小到装不下时才随窗口同步缩小（用户口径：全屏缩小不改变中央纸大小）。
        var topSafe = TitleBarSafe + 8; // 让出标题栏
        var bottomSafe = 58;            // 让出资料卷提示行与窗口下缘
        var usableH = Math.Max(140, h - topSafe - bottomSafe);
        var cascade = _aiCascadeOpen && _frontDoc?.Category.Key == "ai";
        var compactCascade = cascade && w < 540;
        _paperW = Math.Min(620, Math.Max(240, w - 2 * SideGutter));
        var detailW = cascade
            ? compactCascade
                ? Math.Clamp(w - 40, 160, 430)
                : Math.Clamp(_paperW * .66, 300, 430)
            : 0;
        _paperH = Math.Min(640, Math.Max(140, usableH - 2 * BandMin));

        // 宽窗时两张纸并排且只压住右缘；窄窗才退化为右侧覆盖，避免模型纸完全盖住 AI 纸。
        var cascadeGroupW = _paperW + detailW - CascadeOverlap;
        var baseLeft = Math.Clamp(w / 2 - _paperW / 2, 10, Math.Max(10, w - _paperW - 10));
        var frontLeft = cascade && !compactCascade
            ? Math.Clamp((w - cascadeGroupW) / 2, SideGutter, Math.Max(SideGutter, w - cascadeGroupW - SideGutter))
            : baseLeft;
        var cTop = topSafe + Math.Max(0, (usableH - _paperH) / 2);
        var bandTopMid = (topSafe + cTop) / 2;                     // 上条带中线（条带态预览跨骑它）
        var bandBottomMid = (cTop + _paperH + h - bottomSafe) / 2; // 下条带中线
        var bandH = Math.Max(24, Math.Min(cTop - topSafe, h - bottomSafe - cTop - _paperH));
        // 左右空档放得下一张预览的纸心（含一点余量）才敢散落；否则退回上下条带，保证每张都能点到
        var sideRoom = (w - _paperW) / 2;
        var scatter = sideRoom >= _paperW * PreviewScaleDefault * .55 + 24;
        var previewScale = Math.Min(PreviewScaleDefault, Math.Max(.3, (w - 24) / (3 * _paperW))); // 条带态下缘并排三张，按最窄的算

        _frontDoc ??= _docs.Find(d => d.Category.Key == _lastFrontKey) ?? _docs[0];

        foreach (var doc in _docs)
        {
            var front = ReferenceEquals(doc, _frontDoc);
            doc.Visibility = Visibility.Visible;
            double scale, cx, cy, rot, font;
            var home = doc.Index; // 每张资料的常驻槽位：换到中央才让位，其余资料因此完全不动
            if (front)
            {
                (scale, cx, cy, rot, font) = (1, frontLeft + _paperW / 2, cTop + _paperH / 2, 0d, 34d);
            }
            else if (scatter)
            {
                var s = ScatterSlots[Math.Min(home, ScatterSlots.Length - 1)];
                scale = s.Scale;
                var sw = _paperW * scale;
                cx = s.Dx < 0 ? baseLeft + s.Dx * sw : baseLeft + _paperW + s.Dx * sw;
                cy = cTop + s.Dy * _paperH;
                rot = s.Rot;
                font = 32 / scale; // 预览整张基本露出，标题按渲染 32px 反推字号
            }
            else
            {
                var s = SideSlots[Math.Min(home, SideSlots.Length - 1)];
                scale = previewScale;
                var sw = _paperW * scale;
                var bandMid = home <= 1 ? bandTopMid : bandBottomMid; // 前两张压上缘，后三张压下缘
                cx = Math.Clamp(w / 2 + s.Fx * w, 10 + sw / 2, Math.Max(10 + sw / 2, w - 10 - sw / 2));
                cy = bandMid + s.Fy * h;
                rot = s.Rot;
                font = Math.Clamp(bandH * .58, 12, 34) / scale; // 标题只能占可见条带那么高
            }
            ApplyModeTo(doc, front, _paperW, _paperH, font);

            var sw2 = _paperW * scale;
            var sh2 = _paperH * scale;
            // 纸心不许顶进标题栏/提示行/窗口缘（否则标题看不见）
            cx = Math.Clamp(cx, 16, Math.Max(16, w - 16));
            cy = Math.Clamp(cy, topSafe + 22, Math.Max(topSafe + 22, h - bottomSafe - 22));
            Panel.SetZIndex(doc, front ? 60 : 10 + home);

            // 变换以纸张中心为原点：由可视框反推未缩放布局框的 Canvas 左上角
            var x = cx - sw2 / 2 - (_paperW - sw2) / 2;
            var y = cy - sh2 / 2 - (_paperH - sh2) / 2;
            doc.SlotRot = rot;
            doc.SlotScale = scale;
            doc.SlotOpacity = 1;
            FlyDoc(doc, x, y, rot, scale, doc.SlotOpacity, animate, PaperMotion.CurrentDuration, TimeSpan.Zero);
        }

        if (_aiDetailDoc is { } detail)
        {
            detail.Visibility = cascade || _aiDetailClosing ? Visibility.Visible : Visibility.Collapsed;
            if (!cascade) return;
            detail.Width = detailW;
            detail.Height = _paperH;
            detail.IsFront = true;
            detail.SwapCatcher.Visibility = Visibility.Collapsed;
            detail.TitleText.Visibility = Visibility.Visible;
            detail.HintText.Visibility = Visibility.Visible;
            detail.RulePanel.Visibility = Visibility.Visible;
            detail.BodyHost.Visibility = Visibility.Visible;
            detail.SavedNote.Visibility = Visibility.Visible;
            detail.PreviewTitle.Visibility = Visibility.Collapsed;
            detail.ChipText.FontSize = 11;
            detail.TitleText.FontSize = 23;
            detail.HintText.FontSize = 11;
            detail.BodyW = Math.Max(150, detailW - 70);
            detail.BodyH = BodyHeight(detail, detail.BodyW, _paperH);
            if (detail.BodyHost.Content is null) detail.BodyHost.Content = BuildAiDetailBody(detail);
            Panel.SetZIndex(detail, 65);
            var x = compactCascade
                ? Math.Clamp(w - detailW - SideGutter, 10, Math.Max(10, w - detailW - 10))
                : Math.Clamp(frontLeft + _paperW - CascadeOverlap, SideGutter, Math.Max(SideGutter, w - detailW - SideGutter));
            if (double.IsNaN(Canvas.GetLeft(detail))) Canvas.SetLeft(detail, x);
            if (double.IsNaN(Canvas.GetTop(detail))) Canvas.SetTop(detail, cTop);
            FlyDoc(detail, x, cTop, 0, 1, 1, animate, PaperMotion.CurrentDuration, TimeSpan.Zero);
        }
    }

    public void OpenAiCascade()
    {
        if (_vm.AiProviderId is not null) OpenAiModelDetail(_vm.AiProviderId, null);
    }

    public void OpenAiModelDetail(string providerId, string? modelId)
    {
        if (!IsOpen || _busy || _frontDoc?.Category.Key != "ai") return;
        FlushSave();
        _deleteArmedThinkingLevel = null;
        if (_vm.AiProviderId != providerId) _vm.SelectProvider(providerId);
        var ready = modelId is null ? _vm.BeginAddModel() : _vm.BeginEditModel(modelId);
        if (!ready) return;
        _modelDetailProviderId = providerId;
        _aiDetailClosing = false;
        _aiCascadeOpen = true;
        _deleteArmedModelId = null;
        _deleteArmedParam = null;
        PrepareAiDetailEntrance();
        _aiDetailDoc!.TitleText.Text = _vm.ModelDetailTitle;
        _aiDetailDoc.HintText.Text = $"厂商：{_vm.AiLabel} · 模型信息、自定义参数与思考强度";
        EnsureAiDetailBackButton();
        RefreshAiDetailContent(preserveScroll: false);
        RefreshFrontContent();
        ApplyLayout(animate: MainWindow.AnimationsEnabled);
    }

    public void CloseAiCascade()
    {
        if (!_aiCascadeOpen || _aiDetailClosing) return;
        FlushSave();
        AutoSaveAiModelDraft(_aiDetailDoc!);
        _aiCascadeOpen = false;
        _modelDetailProviderId = null;
        RefreshFrontContent();
        var detail = _aiDetailDoc!;
        if (!MainWindow.AnimationsEnabled)
        {
            detail.Visibility = Visibility.Collapsed;
            ApplyLayout(animate: false);
            return;
        }

        _aiDetailClosing = true;
        ApplyLayout(animate: true);
        var duration = PaperMotion.CurrentDuration.TotalMilliseconds;
        Animate(detail.Scale, ScaleTransform.ScaleXProperty, .96, duration, TimeSpan.Zero, CubicBezierEase.Paper);
        Animate(detail.Scale, ScaleTransform.ScaleYProperty, .96, duration, TimeSpan.Zero, CubicBezierEase.Paper);
        Animate(detail.Trans, TranslateTransform.XProperty, 24, duration, TimeSpan.Zero, CubicBezierEase.Paper);
        Animate(detail.Rot, RotateTransform.AngleProperty, 1.5, duration, TimeSpan.Zero, CubicBezierEase.Paper);
        var finish = new DoubleAnimation(0, PaperMotion.CurrentDuration)
        {
            EasingFunction = CubicBezierEase.Paper,
            FillBehavior = FillBehavior.HoldEnd,
        };
        finish.Completed += (_, _) =>
        {
            _aiDetailClosing = false;
            detail.BeginAnimation(OpacityProperty, null);
            detail.Visibility = Visibility.Collapsed;
            detail.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            detail.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            detail.Trans.BeginAnimation(TranslateTransform.XProperty, null);
            detail.Rot.BeginAnimation(RotateTransform.AngleProperty, null);
        };
        AnimateOpacity(detail, 0, finish);
    }

    private void PrepareAiDetailEntrance()
    {
        var detail = _aiDetailDoc!;
        _animTargets.Remove((detail, OpacityProperty));
        _animTargets.Remove((detail.Scale, ScaleTransform.ScaleXProperty));
        _animTargets.Remove((detail.Scale, ScaleTransform.ScaleYProperty));
        _animTargets.Remove((detail.Trans, TranslateTransform.XProperty));
        _animTargets.Remove((detail.Rot, RotateTransform.AngleProperty));
        detail.BeginAnimation(OpacityProperty, null);
        detail.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        detail.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        detail.Trans.BeginAnimation(TranslateTransform.XProperty, null);
        detail.Trans.BeginAnimation(TranslateTransform.YProperty, null);
        detail.Rot.BeginAnimation(RotateTransform.AngleProperty, null);
        if (!MainWindow.AnimationsEnabled) return;
        detail.Visibility = Visibility.Visible;
        detail.Opacity = 0;
        detail.Scale.ScaleX = detail.Scale.ScaleY = .94;
        detail.Trans.X = 24;
        detail.Rot.Angle = -1.5;
    }

    private void AutoSaveAiModelDraft(DocSheet doc)
    {
        if (_aiAutoSaving) return;
        _aiAutoSaving = true;
        try { SaveAiModelDraft(doc, null); }
        finally { _aiAutoSaving = false; }
    }

    private void EnsureAiDetailBackButton()
    {
        if (_aiDetailBackButton is not null) return;
        var button = GhostButton("← 返回 AI 设置");
        button.Tag = "ai-model-back";
        button.HorizontalAlignment = HorizontalAlignment.Right;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(0, 0, 12, 0);
        button.Click += (_, e) =>
        {
            e.Handled = true;
            CloseAiCascade();
        };
        Grid.SetColumn(button, 1);
        _aiDetailDoc!.HeaderRow.Children.Add(button);
        _aiDetailBackButton = button;
    }

    private void RefreshFrontContent()
    {
        if (_frontDoc?.Category.Key == "ai")
            SetBodyContent(_frontDoc.BodyHost, () => BuildFrontBody(_frontDoc));
    }

    private void RefreshAiDetailContent(bool preserveScroll = true)
    {
        if (_aiDetailDoc is not null)
            SetBodyContent(_aiDetailDoc.BodyHost, () => BuildAiDetailBody(_aiDetailDoc), preserveScroll);
    }

    private void SetBodyContent(ContentControl host, Func<FrameworkElement> build, bool preserveScroll = true)
    {
        if (!preserveScroll)
        {
            _scrollRestore.Remove(host);
            host.Content = build();
            return;
        }

        var pending = _scrollRestore.GetValueOrDefault(host);
        var current = FindScrollViewer(host.Content as DependencyObject);
        var offset = pending.Generation > 0 ? pending.Offset : current?.VerticalOffset ?? 0;
        var shouldRestore = pending.Generation > 0 || current is not null;
        host.Content = build();
        if (!shouldRestore) return;

        var generation = ++_scrollRestoreGeneration;
        _scrollRestore[host] = (offset, generation);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!_scrollRestore.TryGetValue(host, out var state) || state.Generation != generation) return;
            _scrollRestore.Remove(host);
            host.UpdateLayout();
            var scroll = FindScrollViewer(host.Content as DependencyObject);
            if (scroll is not null)
                scroll.ScrollToVerticalOffset(Math.Clamp(offset, 0, scroll.ScrollableHeight));
        }));
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject? root)
    {
        if (root is null) return null;
        if (root is ScrollViewer scroll) return scroll;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>换位：点击的预览资料移到中央可编辑，原当前资料退回自己的常驻槽位，其余资料不动。换位前先落盘未存档的防抖编辑。</summary>
    private void BringToFront(DocSheet doc)
    {
        if (!IsOpen || _busy) return;
        if (ReferenceEquals(doc, _frontDoc))
        {
            if (_aiCascadeOpen && doc.Category.Key == "ai") CloseAiCascade();
            return;
        }
        FlushSave();
        EndCapture(); // 换页时结束录键位，钩子与按钮文案不留到下一页
        if (_aiCascadeOpen) CloseAiCascade();
        _deleteArmedThinkingLevel = null;
        _frontDoc = doc;
        _lastFrontKey = doc.Category.Key;
        _pendingCategoryKey = null;
        ApplyLayout(animate: MainWindow.AnimationsEnabled);
    }

    /// <summary>把指定分类的资料换到中央（标题搜索命中设置条目时用）；未开卷或未命中返回 false。</summary>
    public bool ShowCategory(string key)
    {
        var doc = _docs.Find(d => d.Category.Key == key);
        if (doc is null || !IsOpen) return false;
        if (_busy)
        {
            _pendingCategoryKey = key;
            return true;
        }
        BringToFront(doc);
        return true;
    }

    public bool RequestCategory(string key)
    {
        if (_docs.All(doc => doc.Category.Key != key)) return false;
        if (!IsOpen)
        {
            _pendingCategoryKey = key;
            _openAfterClose = true;
            return true;
        }
        return ShowCategory(key);
    }

    private void FlushPendingCategory()
    {
        var key = _pendingCategoryKey;
        _pendingCategoryKey = null;
        if (key is not null && IsOpen) ShowCategory(key);
    }

    private void FlyDoc(DocSheet doc, double x, double y, double rot, double scale, double opacity, bool animate, TimeSpan dur, TimeSpan delay)
    {
        Choreograph(doc, Canvas.LeftProperty, x, animate, dur, delay);
        Choreograph(doc, Canvas.TopProperty, y, animate, dur, delay);
        Choreograph(doc.Trans, TranslateTransform.XProperty, 0, animate, dur, delay);
        Choreograph(doc.Trans, TranslateTransform.YProperty, 0, animate, dur, delay);
        Choreograph(doc.Rot, RotateTransform.AngleProperty, rot, animate, dur, delay);
        Choreograph(doc.Scale, ScaleTransform.ScaleXProperty, scale, animate, dur, delay);
        Choreograph(doc.Scale, ScaleTransform.ScaleYProperty, scale, animate, dur, delay);
        Choreograph(doc, OpacityProperty, opacity, animate, dur, delay);
    }

    // ===== 搜索（设置打开时主窗把设置条目结果喂给标题搜索框） =====

    /// <summary>按关键字匹配设置条目（条目文本或分类名包含即命中，忽略大小写）。空查询返回空。
    /// 返回（分类 Key, 分类标题, 条目文本）：主窗按分类分组喂给搜索框，点击按 Key 换到中央。</summary>
    public IReadOnlyList<(string Key, string Category, string Entry)> MatchEntries(string query)
    {
        var result = new List<(string, string, string)>();
        if (string.IsNullOrWhiteSpace(query)) return result;
        foreach (var cat in Categories)
        {
            var hitCat = cat.Title.Contains(query, StringComparison.OrdinalIgnoreCase);
            foreach (var entry in cat.Entries)
                if (hitCat || entry.Contains(query, StringComparison.OrdinalIgnoreCase))
                    result.Add((cat.Key, cat.Title, entry));
        }
        return result;
    }

    // ===== 资料页构建 =====

    private DocSheet BuildSheet(DocSheet doc)
    {
        var cat = doc.Category;
        doc.Background = KraftBrush(0xE6, 0xD7, 0xB4, 0xD3, 0xC1, 0x99);
        doc.BorderBrush = new SolidColorBrush(Color.FromRgb(0x5B, 0x4C, 0x31));
        doc.BorderThickness = new Thickness(1.2);
        doc.CornerRadius = new CornerRadius(3);
        doc.Tag = $"settings-doc:{cat.Key}";
        // 先缩放/旋转、最后平移：开合动画的位移量在最外层，不会被缩小倍数吃掉
        doc.RenderTransform = new TransformGroup { Children = { doc.Scale, doc.Rot, doc.Trans } };
        doc.RenderTransformOrigin = new Point(.5, .5);

        var root = new Grid();

        var frameDecoration = new Border
        {
            Margin = new Thickness(8),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, 0x8A, 0x6A, 0x3F)),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
        };
        root.Children.Add(frameDecoration);
        doc.FrameDecoration = frameDecoration;

        var punchBand = new Grid
        {
            Tag = "settings-punch-band",
            Width = 22,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(10, 0, 0, 0),
            IsHitTestVisible = false,
        };
        for (var i = 0; i < 4; i++)
        {
            punchBand.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var hole = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = new SolidColorBrush(Color.FromArgb(0xB8, 0x5E, 0x50, 0x3B)),
                Stroke = new SolidColorBrush(Color.FromArgb(0x9C, 0xF7, 0xEE, 0xDC)),
                StrokeThickness = .8,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(hole, i);
            punchBand.Children.Add(hole);
        }
        root.Children.Add(punchBand);
        doc.PunchBand = punchBand;

        var tab = new Border
        {
            Tag = "settings-archive-tab",
            Background = new SolidColorBrush(Color.FromRgb(0xC9, 0xB5, 0x8C)),
            BorderBrush = new SolidColorBrush(Brown),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(10, 3, 10, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(34, -17, 0, 0),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = $"SET · {doc.Index + 1:00}",
                FontFamily = Mono(),
                FontSize = 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Ink),
            },
        };
        root.Children.Add(tab);
        doc.ArchiveTab = tab;
        var paperclip = CreatePaperclip();
        root.Children.Add(paperclip);
        doc.Paperclip = paperclip;

        var stamp = CreateArchiveStamp();
        stamp.Visibility = Visibility.Collapsed;
        root.Children.Add(stamp);
        doc.Stamp = stamp;

        var layout = new Grid { Margin = new Thickness(46, 22, 24, 22) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var headLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        doc.MetaText.Text = $"ET-SET-{doc.Index + 1:00}  ·  本地配置";
        doc.MetaText.Margin = new Thickness(0, 0, 0, 4);
        headLeft.Children.Add(doc.MetaText);
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var chip = new Border
        {
            Background = new SolidColorBrush(Brown),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(8, 2, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = doc.ChipText,
        };
        doc.ChipText.Text = cat.Key == "ai-detail" ? "级 联" : $"资料 · {doc.Index + 1:00}";
        titleRow.Children.Add(chip);
        doc.Chip = chip;
        doc.TitleText.Text = cat.Title;
        doc.TitleText.Margin = new Thickness(12, 0, 0, 0);
        doc.TitleText.VerticalAlignment = VerticalAlignment.Center;
        titleRow.Children.Add(doc.TitleText);
        headLeft.Children.Add(titleRow);
        Grid.SetColumn(headLeft, 0);
        head.Children.Add(headLeft);

        var headRight = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        headRight.Children.Add(doc.HeaderActions);
        doc.SavedNote.HorizontalAlignment = HorizontalAlignment.Right;
        doc.SavedNote.Margin = new Thickness(0, 3, 0, 0);
        headRight.Children.Add(doc.SavedNote);
        Grid.SetColumn(headRight, 2);
        head.Children.Add(headRight);

        Grid.SetRow(head, 0);
        layout.Children.Add(head);
        doc.HeaderRow = head;

        doc.HintText.Text = cat.Hint;
        doc.HintText.Margin = new Thickness(0, 7, 0, 0);
        doc.HintText.Visibility = string.IsNullOrEmpty(cat.Hint) ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(doc.HintText, 1);
        layout.Children.Add(doc.HintText);

        var rule = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
        rule.Children.Add(new Border { Height = 2.4, Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x6F, 0x62, 0x47)) });
        rule.Children.Add(new Border { Height = .8, Background = new SolidColorBrush(Color.FromArgb(0x8C, 0x6F, 0x62, 0x47)), Margin = new Thickness(0, 3, 0, 0) });
        Grid.SetRow(rule, 2);
        layout.Children.Add(rule);
        doc.RulePanel = rule;

        Grid.SetRow(doc.BodyHost, 3);
        layout.Children.Add(doc.BodyHost);

        var previewBody = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var previewTitleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        doc.PreviewChip = new Border
        {
            Tag = "settings-preview-chip",
            Background = new SolidColorBrush(Brown),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(8, 2, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = doc.PreviewChipText,
        };
        previewTitleRow.Children.Add(doc.PreviewChip);
        doc.PreviewTitle.Text = cat.Title;
        doc.PreviewTitle.VerticalAlignment = VerticalAlignment.Center;
        doc.PreviewTitle.TextWrapping = TextWrapping.Wrap;
        doc.PreviewTitle.Margin = new Thickness(10, 0, 0, 0);
        doc.PreviewTitle.Visibility = Visibility.Collapsed;
        previewTitleRow.Children.Add(doc.PreviewTitle);
        previewBody.Children.Add(previewTitleRow);
        // 静态骨架加载装饰：只摆占位条，不做任何动画
        doc.PreviewSkeleton = new StackPanel
        {
            Tag = "settings-preview-skeleton",
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 18, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        for (var i = 0; i < 4; i++)
        {
            doc.PreviewSkeleton.Children.Add(new Border
            {
                Height = 7,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Color.FromArgb(0x40, 0x6F, 0x62, 0x47)),
                Margin = new Thickness(0, i == 0 ? 0 : 9, 0, 0),
            });
        }
        previewBody.Children.Add(doc.PreviewSkeleton);
        Grid.SetRow(previewBody, 0);
        Grid.SetRowSpan(previewBody, 4);
        layout.Children.Add(previewBody);

        root.Children.Add(layout);

        doc.SwapCatcher.Background = Brushes.Transparent;
        doc.SwapCatcher.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (IsOpen && !_busy) BringToFront(doc);
        };
        root.Children.Add(doc.SwapCatcher);

        doc.Child = root;
        if (cat.Key == "ai")
        {
            doc.PreviewMouseLeftButtonDown += (_, e) =>
            {
                var source = e.OriginalSource as DependencyObject;
                if (_aiCascadeOpen && !IsDescendantOf(source, _aiDetailDoc) && !RoutesAiClick(source, doc))
                    CloseAiCascade();
            };
        }
        return doc;
    }

    private static bool RoutesAiClick(DependencyObject? source, DependencyObject sheet)
    {
        for (var current = source; current is not null && !ReferenceEquals(current, sheet); current = current is Visual
                 ? VisualTreeHelper.GetParent(current)
                 : LogicalTreeHelper.GetParent(current))
        {
            if (current is System.Windows.Controls.Primitives.ButtonBase
                or System.Windows.Controls.Primitives.TextBoxBase
                or System.Windows.Controls.Primitives.ScrollBar
                or System.Windows.Controls.ListBoxItem)
                return true;
        }
        return false;
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject? ancestor)
    {
        if (source is null || ancestor is null) return false;
        while (source is not null)
        {
            if (ReferenceEquals(source, ancestor)) return true;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }

    /// <summary>资料态切换：当前资料 = 纸张模型大小 + 内联表单；预览资料 = 同尺寸纸张经缩放变换缩小、只在纸心显示标题。
    /// 形态没变则不重建正文（保留滚动位与输入焦点），换位时无关资料完全不动。</summary>
    private void ApplyModeTo(DocSheet doc, bool front, double paperW, double paperH, double previewFont)
    {
        var changed = doc.IsFront != front || doc.BodyHost.Content is null;
        doc.IsFront = front;
        doc.Width = paperW;
        doc.Height = paperH;
        doc.SwapCatcher.Visibility = front ? Visibility.Collapsed : Visibility.Visible;
        doc.ChipText.Text = doc.Category.Key == "ai-detail" ? "级 联" : $"资料 · {doc.Index + 1:00}";
        doc.ChipText.FontSize = front ? 10.5 : 15;
        doc.TitleText.FontSize = front ? 28 : 16.5;
        doc.TitleText.FontWeight = front ? FontWeights.Bold : FontWeights.Normal;
        doc.HintText.FontSize = front ? 11 : 9;
        doc.SavedNote.FontSize = front ? 13 : 9;
        doc.MetaText.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        doc.Stamp.Visibility = front && doc.Category.Key == "about" ? Visibility.Visible : Visibility.Collapsed;
        doc.FrameDecoration.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        doc.PunchBand.Visibility = Visibility.Visible;
        doc.ArchiveTab.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        doc.Paperclip.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        doc.Chip.Visibility = front ? Visibility.Visible : Visibility.Collapsed;

        // 预览资料保留打孔带、居中标题行（左「资料 · XX」编号）与静态骨架占位；具体设置项换到中央后再显示
        doc.TitleText.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        doc.HintText.Visibility = front && !string.IsNullOrEmpty(doc.Category.Hint) ? Visibility.Visible : Visibility.Collapsed;
        doc.RulePanel.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        doc.BodyHost.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        doc.SavedNote.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        doc.PreviewTitle.Visibility = front ? Visibility.Collapsed : Visibility.Visible;
        doc.PreviewTitle.FontSize = previewFont;
        doc.PreviewTitle.MaxWidth = Math.Max(120, paperW - 150);
        doc.PreviewChip.Visibility = front ? Visibility.Collapsed : Visibility.Visible;
        doc.PreviewChipText.Text = $"资料 · {doc.Index + 1:00}";
        doc.PreviewChipText.FontSize = Math.Max(9, previewFont * .45);
        doc.PreviewSkeleton.Visibility = front ? Visibility.Collapsed : Visibility.Visible;
        var skeletonWidths = PreviewSkeletonWidths(paperW - 70);
        for (var i = 0; i < doc.PreviewSkeleton.Children.Count; i++)
            ((Border)doc.PreviewSkeleton.Children[i]).Width = skeletonWidths[i];

        var innerW = Math.Max(120, paperW - 70); // 正文宽 = 纸宽 - 左侧打孔带与右边距
        var bodyH = front ? BodyHeight(doc, innerW, paperH) : doc.BodyH;
        // 快捷键页正文按实测宽高装箱分页，纸面宽高变化都要重排；其余页含文本输入框，尺寸变化不重建以免丢焦点
        var repaginate = !changed && front && doc.Category.Key == "hotkey" && (Math.Abs(bodyH - doc.BodyH) > 0.5 || Math.Abs(innerW - doc.BodyW) > 0.5);

        if (changed || repaginate)
        {
            if (repaginate) EndCapture(); // 重排会换掉键位按钮，先把录入收尾
            else doc.BodyPage = 0;        // 换到别的资料（或首次居中）从第一页看起；只是缩放重排则留在当前页
            doc.BodyW = innerW;
            doc.BodyH = bodyH;
            doc.BodyHost.Content = front ? BuildFrontBody(doc) : null;
        }
    }

    /// <summary>预览页静态骨架条宽度：正文可用宽的四个固定比例（下限 120），确定性取值便于回归。</summary>
    public static double[] PreviewSkeletonWidths(double innerWidth)
    {
        var width = Math.Max(120, innerWidth);
        return [width * .72, width * .58, width * .66, width * .40];
    }

    /// <summary>正文可用高度 = 纸张高 - 上下内边距（18+20）- 页眉三行实测高（标题行 / 提示行 / 双细线）。
    /// 快捷键页据此装箱分页，所以页眉必须先摆成当前形态（Visibility 已按 front 设好）再量，并为页脚反馈注记预留 28px。</summary>
    private static double BodyHeight(DocSheet doc, double innerW, double paperH)
    {
        doc.HeaderRow.Measure(new Size(innerW, double.PositiveInfinity));
        doc.HintText.Measure(new Size(innerW, double.PositiveInfinity));
        doc.RulePanel.Measure(new Size(innerW, double.PositiveInfinity));
        var head = doc.HeaderRow.DesiredSize.Height + doc.HintText.DesiredSize.Height + 7
            + doc.RulePanel.DesiredSize.Height + 9;
        return Math.Max(120, paperH - 38 - head - (doc.Category.Key == "hotkey" ? 28 : 0));
    }

    /// <summary>当前资料的内联编辑正文（按分类）。文本改动防抖存档；胶囊/开关即时存档。</summary>
    private FrameworkElement BuildFrontBody(DocSheet doc)
    {
        return doc.Category.Key switch
        {
            "sync" => BuildSyncBody(),
            "widget" => BuildWidgetBody(),
            "ai" => BuildAiBody(doc),
            "hotkey" => BuildHotkeyBody(doc),
            _ => BuildAboutBody(),
        };
    }

    /// <summary>桌面组件设置（2026-12-02 从「同步与桌面组件」拆出独立资料）。</summary>
    private FrameworkElement BuildWidgetBody()
    {
        var stack = new StackPanel();
        stack.Children.Add(SectionLabel("桌面组件"));
        stack.Children.Add(ToggleRow("启用组件", "关闭后桌面组件完全停用", _vm.WidgetEnabled, v =>
        {
            _vm.WidgetEnabled = v;
            _vm.SaveWidget(notify: false);
        }));
        stack.Children.Add(ToggleRow("在其他应用中显示", "开启：所有应用前台都显示；关闭：仅在桌面显示", _vm.WidgetShowInOtherApps, v =>
        {
            _vm.WidgetShowInOtherApps = v;
            _vm.SaveWidget(notify: false);
        }));
        stack.Children.Add(NoteLine("桌面组件只显示今日待办；任务数据与同步状态见「同步连接」资料。", 14));
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    /// <summary>同步连接（开发文档 §10.1）：角色、设备标识、主机配对与已配对设备、客户端发现与连接。</summary>
    private FrameworkElement BuildSyncBody()
    {
        Action saveQuiet = () => _vm.SaveSync(notify: false);
        var stack = new StackPanel();
        stack.Children.Add(SectionLabel("连接"));

        stack.Children.Add(RoleRow(saveQuiet));

        var deviceName = _syncUi?.DeviceName ?? Environment.MachineName;
        var deviceId = _syncUi?.DeviceId;
        stack.Children.Add(LocalDeviceRow(deviceName, deviceId));
        stack.Children.Add(LocalAddressRow());

        _pairedDevicesHost = null;
        if (_syncUi is not null && _syncUi.IsHost)
        {
            stack.Children.Add(SectionLabel("主机配对"));
            stack.Children.Add(PairingCodeRow());
            _pairedDevicesHost = new ContentControl { Content = PairedDevicesPanel() };
            stack.Children.Add(FieldRow("已连接设备", _pairedDevicesHost));
            stack.Children.Add(NoteLine("在客户端「同步连接」资料中输入六位配对码完成配对；断开连接的设备会从列表移除，重新连接后恢复显示。", 12));
        }
        else
        {
            stack.Children.Add(SectionLabel("发现主机"));
            stack.Children.Add(FieldRow("候选主机", CandidatesPanel()));
            stack.Children.Add(FieldRow("主机地址", FieldBox(_vm.SyncHostUrl, t =>
            {
                _vm.SyncHostUrl = t;
                ScheduleSave(saveQuiet);
            })));
            var pinBox = FieldBox("", _ => { });
            pinBox.MaxLength = 6;
            stack.Children.Add(FieldRow("配对码", pinBox));
            stack.Children.Add(ClientActionsPanel(pinBox));
            stack.Children.Add(NoteLine("首次连接新主机且本机已有任务时会询问合并方式；取消不会修改本地任务。", 12));
        }
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private FrameworkElement LocalDeviceRow(string deviceName, string? deviceId)
    {
        var value = new TextBlock
        {
            Text = $"{deviceName} · {ShortId(deviceId)}",
            FontFamily = Serif(),
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Body),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = $"{deviceName} · {ShortId(deviceId)}",
        };
        var rename = GhostButton("修改名字");
        rename.Click += (_, _) =>
        {
            if (_syncUi is null) return;
            var name = RenameDeviceDialog.Show(Window.GetWindow(this), "修改设备名", _syncUi.DeviceName);
            if (name is null) return;
            ShowSaved(_frontDoc, _syncUi.RenameDevice(name));
            RefreshSyncPage();
        };
        return ValueActionRow("本机设备", value, rename);
    }

    /// <summary>本机 IP 行：IP + 可编辑端口 + 复制按钮（右侧按钮单元格带左边框）。</summary>
    private FrameworkElement LocalAddressRow()
    {
        var address = _syncUi?.LocalAddress ?? "127.0.0.1";
        var port = _syncUi?.HostPort ?? 58080;
        var value = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        value.Children.Add(new TextBlock
        {
            Text = $"{address}:",
            FontFamily = Mono(),
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Body),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var portBox = new TextBox
        {
            Text = port.ToString(),
            Width = 64,
            Height = 26,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = Mono(),
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Ink),
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFD, 0xF6)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xB9, 0xA3, 0x77)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "同步主机端口，修改后重启应用生效",
        };
        var committing = false;
        void CommitPort()
        {
            if (committing || _syncUi is null) return;
            committing = true;
            try
            {
                var text = portBox.Text.Trim();
                var message = _syncUi.SetHostPort(text);
                if (!Infrastructure.Sync.SyncHostPort.TryParse(text, out _))
                    portBox.Text = _syncUi.HostPort.ToString();
                ShowSaved(_frontDoc, message);
            }
            finally
            {
                committing = false;
            }
        }
        portBox.LostKeyboardFocus += (_, _) => CommitPort();
        portBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            CommitPort();
            Keyboard.ClearFocus();
        };
        value.Children.Add(portBox);

        var copy = GhostButton("复制");
        copy.Click += (_, _) =>
        {
            if (_syncUi is null) return;
            Clipboard.SetText(_syncUi.LocalEndpoint);
            ShowSaved(_frontDoc, "本机 IP 已复制");
        };
        return ValueActionRow("本机 IP", value, copy);
    }

    /// <summary>与配对码行同构的表单行：左侧标签、中间值、右侧按钮单元格（左边框满高贯穿）。</summary>
    private FrameworkElement ValueActionRow(string label, FrameworkElement value, FrameworkElement action)
    {
        var paper = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFD, 0xF6));
        var line = new SolidColorBrush(Brown);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new Border
        {
            Tag = "settings-form-key",
            Background = new SolidColorBrush(Color.FromArgb(0x2E, 0x8A, 0x6A, 0x3F)),
            BorderBrush = line,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(8, 6, 8, 6),
            Child = new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                FontFamily = Serif(),
                Foreground = new SolidColorBrush(Body),
                VerticalAlignment = VerticalAlignment.Center,
            },
        });

        var valueCell = new Border
        {
            Tag = "settings-form-value",
            Background = paper,
            Padding = new Thickness(10, 6, 10, 6),
            Child = value,
        };
        Grid.SetColumn(valueCell, 1);
        grid.Children.Add(valueCell);

        var actionCell = new Border
        {
            Background = paper,
            BorderBrush = line,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(8, 6, 8, 6),
            Child = action,
        };
        Grid.SetColumn(actionCell, 2);
        grid.Children.Add(actionCell);

        return new Border
        {
            Tag = "settings-form-row",
            MinHeight = 46,
            Margin = new Thickness(0, 6, 0, 0),
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            Child = grid,
        };
    }

    /// <summary>配对码整行：与角色行同一结构，分隔线来自右侧按钮单元格的左边框，满高贯穿整行。</summary>
    private FrameworkElement PairingCodeRow()
    {
        var paper = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFD, 0xF6));
        var line = new SolidColorBrush(Brown);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new Border
        {
            Tag = "settings-form-key",
            Background = new SolidColorBrush(Color.FromArgb(0x2E, 0x8A, 0x6A, 0x3F)),
            BorderBrush = line,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(8, 6, 8, 6),
            Child = new TextBlock
            {
                Text = "配对码",
                FontSize = 12.5,
                FontFamily = Serif(),
                Foreground = new SolidColorBrush(Body),
                VerticalAlignment = VerticalAlignment.Center,
            },
        });

        var codeCell = new Border
        {
            Tag = "settings-form-value",
            Background = paper,
            Padding = new Thickness(10, 6, 10, 6),
            Child = new TextBlock
            {
                Text = _syncUi?.PairingCode ?? "------",
                FontFamily = Mono(),
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Red),
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(codeCell, 1);
        grid.Children.Add(codeCell);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var regenerate = GhostButton("重新生成");
        regenerate.Click += (_, _) =>
        {
            _syncUi?.RegeneratePairingCode();
            ShowSaved(_frontDoc, "已重新生成配对码");
            RefreshSyncPage();
        };
        actions.Children.Add(regenerate);
        var copy = GhostButton("复制");
        copy.Margin = new Thickness(8, 0, 0, 0);
        copy.Click += (_, _) =>
        {
            var code = _syncUi?.PairingCode;
            if (string.IsNullOrEmpty(code)) return;
            Clipboard.SetText(code);
            ShowSaved(_frontDoc, "配对码已复制");
        };
        actions.Children.Add(copy);

        var actionsCell = new Border
        {
            Background = paper,
            BorderBrush = line,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(8, 6, 8, 6),
            Child = actions,
        };
        Grid.SetColumn(actionsCell, 2);
        grid.Children.Add(actionsCell);

        return new Border
        {
            Tag = "settings-form-row",
            MinHeight = 56,
            Margin = new Thickness(0, 6, 0, 0),
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            Child = grid,
        };
    }

    private void OnPairedDevicesChanged()
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!IsOpen || _frontDoc?.Category.Key != "sync" || _pairedDevicesHost is null) return;
            _pairedDevicesHost.Content = PairedDevicesPanel();
        }));
    }

    private void RefreshPairedDevicesPanel()
    {
        if (_pairedDevicesHost is null || _syncUi is null || !_syncUi.IsHost) return;
        _pairedDevicesHost.Content = PairedDevicesPanel();
    }

    private FrameworkElement PairedDevicesPanel()
    {
        var panel = new StackPanel();
        var tools = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var refresh = GhostButton("刷新");
        refresh.HorizontalAlignment = HorizontalAlignment.Right;
        refresh.Click += (_, _) =>
        {
            ShowSaved(_frontDoc, "已刷新设备列表");
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshPairedDevicesPanel));
        };
        Grid.SetColumn(refresh, 1);
        tools.Children.Add(refresh);
        panel.Children.Add(tools);

        var devices = _syncUi?.ConnectedDevices ?? [];
        if (devices.Count == 0)
        {
            panel.Children.Add(NoteLine("暂无已连接设备。", 0));
            return panel;
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < devices.Count + 1; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void Cell(string text, int column, int row, bool header)
        {
            var block = new TextBlock
            {
                Text = text,
                FontFamily = Serif(),
                FontSize = header ? 11 : 12,
                FontWeight = header ? FontWeights.Bold : FontWeights.Normal,
                Foreground = new SolidColorBrush(header ? Muted : Body),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, row == 0 ? 0 : 4, 10, 4),
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = text,
            };
            Grid.SetColumn(block, column);
            Grid.SetRow(block, row);
            grid.Children.Add(block);
        }

        Cell("设备名", 0, 0, true);
        Cell("设备 IP", 1, 0, true);
        Cell("连接时间", 2, 0, true);
        Cell("操作", 3, 0, true);

        for (var i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            var row = i + 1;
            Cell(device.DeviceName, 0, row, false);
            Cell(string.IsNullOrWhiteSpace(device.LastAddress) ? "—" : device.LastAddress, 1, row, false);
            Cell($"{(device.LastSeenAt ?? device.PairedAt).ToLocalTime():MM-dd HH:mm}", 2, row, false);
            var revoke = GhostButton("撤销");
            revoke.VerticalAlignment = VerticalAlignment.Center;
            revoke.Click += (_, _) =>
            {
                var message = _syncUi?.RevokeDevice(device.DeviceId) ?? "运行时不可用";
                ShowSaved(_frontDoc, message);
                RefreshSyncPage();
            };
            Grid.SetColumn(revoke, 3);
            Grid.SetRow(revoke, row);
            grid.Children.Add(revoke);
        }
        panel.Children.Add(grid);
        return panel;
    }

    private FrameworkElement CandidatesPanel()
    {
        var panel = new StackPanel();
        var candidates = _syncUi?.Candidates ?? [];
        if (candidates.Count == 0)
            panel.Children.Add(NoteLine("尚未发现主机：同网段主机需开启 mDNS/UDP 发现，或直接填写地址与配对码。", 0));
        foreach (var host in candidates)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            row.Children.Add(new TextBlock
            {
                Text = $"{host.DeviceName} · {host.Url}",
                FontFamily = Serif(),
                FontSize = 12,
                Foreground = new SolidColorBrush(Body),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
            });
            var pick = GhostButton("填入地址");
            pick.Click += (_, _) =>
            {
                _vm.SyncHostUrl = host.Url;
                _vm.SaveSync(notify: false);
                ShowSaved(_frontDoc, "已填入主机地址，输入配对码后连接");
                RefreshSyncPage();
            };
            row.Children.Add(pick);
            panel.Children.Add(row);
        }
        var refresh = GhostButton("刷新发现");
        refresh.Margin = new Thickness(0, 6, 0, 0);
        refresh.Click += async (_, _) =>
        {
            if (_syncUi is null) return;
            RefreshSyncPageMessage(await _syncUi.RefreshCandidatesAsync());
        };
        panel.Children.Add(refresh);
        return panel;
    }

    private FrameworkElement ClientActionsPanel(TextBox pinBox)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var connect = GhostButton("连接");
        connect.Click += async (_, _) =>
        {
            if (_syncUi is null) return;
            RefreshSyncPageMessage(await _syncUi.ConnectAsync(_vm.SyncHostUrl));
        };
        var pair = GhostButton("配对并连接");
        pair.Click += async (_, _) =>
        {
            if (_syncUi is null) return;
            RefreshSyncPageMessage(await _syncUi.PairAsync(_vm.SyncHostUrl, pinBox.Text));
        };
        var disconnect = GhostButton("断开");
        disconnect.Click += async (_, _) =>
        {
            if (_syncUi is null) return;
            RefreshSyncPageMessage(await _syncUi.DisconnectAsync());
        };
        panel.Children.Add(connect);
        panel.Children.Add(pair);
        panel.Children.Add(disconnect);
        return panel;
    }

    private void RefreshSyncPageMessage(string message)
    {
        ShowSaved(_frontDoc, message);
        RefreshSyncPage();
    }

    private void RefreshSyncPage()
    {
        if (_frontDoc is not { Category.Key: "sync" } doc) return;
        doc.BodyHost.Content = BuildSyncBody();
    }

    private static string ShortId(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value.Length <= 8 ? value : value[..8];

    private FrameworkElement RoleRow(Action saveQuiet)
    {
        var paper = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFD, 0xF6));
        var line = new SolidColorBrush(Brown);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var key = new Border
        {
            Tag = "settings-form-key",
            Background = new SolidColorBrush(Color.FromArgb(0x2E, 0x8A, 0x6A, 0x3F)),
            BorderBrush = line,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(8, 8, 8, 8),
            Child = new TextBlock
            {
                Text = "角色",
                FontSize = 12.5,
                FontFamily = Serif(),
                Foreground = new SolidColorBrush(Body),
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetRowSpan(key, 2);
        grid.Children.Add(key);

        // 两个说明各配一个按钮：主机说明后跟主机按钮，客户端说明后跟客户端按钮（上下两段，中间细分隔线）
        void AddPart(int row, string description, string label, string role)
        {
            var descriptionCell = new Border
            {
                Tag = "settings-role-description",
                Background = paper,
                BorderBrush = line,
                BorderThickness = new Thickness(0, row == 0 ? 0 : 1, 0, 0),
                Padding = new Thickness(10, 7, 10, 7),
                Child = new TextBlock
                {
                    Text = description,
                    FontSize = 11,
                    FontFamily = Serif(),
                    Foreground = new SolidColorBrush(Muted),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Grid.SetColumn(descriptionCell, 1);
            Grid.SetRow(descriptionCell, row);
            grid.Children.Add(descriptionCell);

            var valueCell = new Border
            {
                Tag = "settings-form-value",
                Background = paper,
                BorderBrush = line,
                BorderThickness = new Thickness(1, row == 0 ? 0 : 1, 0, 0),
                Padding = new Thickness(8, 6, 8, 6),
                Child = PillGroup([(label, role)], _vm.SyncRole, v =>
                {
                    _vm.SyncRole = v;
                    saveQuiet();
                    ShowSaved(_frontDoc, "角色已改，重启应用后生效");
                    RefreshSyncPage();
                }),
            };
            Grid.SetColumn(valueCell, 2);
            Grid.SetRow(valueCell, row);
            grid.Children.Add(valueCell);
        }

        AddPart(0, "主机：其他设备连接到本机。", "主机", "host");
        AddPart(1, "客户端：连接主机。", "客户端", "client");

        return new Border
        {
            Tag = "settings-form-row",
            MinHeight = 56,
            Margin = new Thickness(0, 6, 0, 0),
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            Child = grid,
        };
    }

    private FrameworkElement BuildAiBody(DocSheet doc)
    {
        var stack = new StackPanel();
        var addProviderButton = GhostButton("＋ 添加模型厂商   ▾");
        addProviderButton.Tag = "ai-add-provider";
        addProviderButton.MinWidth = 176;
        addProviderButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        addProviderButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        addProviderButton.Padding = new Thickness(14, 5, 12, 5);
        addProviderButton.Margin = new Thickness(0, 12, 0, 0);
        SetToolTip(addProviderButton, "选择内置模型厂商，或添加自定义配置");
        var providerMenu = BuildAiProviderMenu(addProviderButton, id =>
        {
            PrepareAiProviderSwitch();
            if (id == "custom") _vm.NewProviderCommand.Execute(null);
            else _vm.NewProviderFromTemplate(id);
            _vm.SaveProvider(notify: false);
            _expandedAiProviderId = _vm.AiProviderId;
            _expandedAdvancedAiProviderId = null;
            _deleteArmedAiProviderId = null;
            _aiCascadeOpen = false;
            RefreshFrontContent();
            RefreshAiDetailContent();
            ApplyLayout(animate: MainWindow.AnimationsEnabled);
        });
        addProviderButton.ContextMenu = providerMenu;
        addProviderButton.Click += (_, e) =>
        {
            e.Handled = true;
            providerMenu.PlacementTarget = addProviderButton;
            providerMenu.IsOpen = true;
        };

        if (_expandedAiProviderId is not null && _vm.AiProviders.All(provider => provider.Id != _expandedAiProviderId))
            _expandedAiProviderId = null;
        else if (_expandedAiProviderId is not null && _vm.AiProviderId != _expandedAiProviderId)
            _vm.SelectProvider(_expandedAiProviderId);
        foreach (var provider in _vm.AiProviders.ToArray())
            stack.Children.Add(BuildAiProviderCard(provider, doc));
        stack.Children.Add(addProviderButton);
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static ContextMenu BuildAiProviderMenu(Button anchor, Action<string> onSelect)
    {
        var menuTemplate = new ControlTemplate(typeof(ContextMenu));
        var menuBorder = new FrameworkElementFactory(typeof(Border));
        menuBorder.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xF1, 0xE8, 0xD5)));
        menuBorder.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Brown));
        menuBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        menuBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        menuBorder.SetValue(Border.PaddingProperty, new Thickness(4));
        menuBorder.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        menuTemplate.VisualTree = menuBorder;

        var itemTemplate = new ControlTemplate(typeof(MenuItem));
        var itemBorder = new FrameworkElementFactory(typeof(Border));
        itemBorder.Name = "ItemBorder";
        itemBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        itemBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        itemBorder.SetValue(Border.PaddingProperty, new Thickness(12, 5, 12, 5));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        itemBorder.AppendChild(presenter);
        itemTemplate.VisualTree = itemBorder;
        var highlight = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        highlight.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x33, 0xD9, 0xA4, 0x41)), "ItemBorder"));
        highlight.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Ink)));
        itemTemplate.Triggers.Add(highlight);

        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            HasDropShadow = false,
            SnapsToDevicePixels = true,
            Template = menuTemplate,
            ItemContainerStyle = new Style(typeof(MenuItem))
            {
                Setters =
                {
                    new Setter(Control.TemplateProperty, itemTemplate),
                    new Setter(Control.FontFamilyProperty, new FontFamily("Noto Serif SC, Songti SC, STSong, SimSun")),
                    new Setter(Control.FontSizeProperty, 12.5d),
                    new Setter(Control.FontWeightProperty, FontWeights.Normal),
                    new Setter(Control.ForegroundProperty, new SolidColorBrush(Body)),
                    new Setter(Control.HeightProperty, 32d),
                },
            },
        };
        foreach (var template in AiProviderTemplates.All.Where(item => item.Id != "custom"))
        {
            var id = template.Id;
            var item = new MenuItem { Header = template.Label, Tag = id };
            item.Click += (_, _) =>
            {
                menu.IsOpen = false;
                onSelect(id);
            };
            menu.Items.Add(item);
        }
        var separatorTemplate = new ControlTemplate(typeof(Separator));
        var separatorLine = new FrameworkElementFactory(typeof(Border));
        separatorLine.SetValue(FrameworkElement.HeightProperty, 1d);
        separatorLine.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 4, 6, 4));
        separatorLine.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x66, Brown.R, Brown.G, Brown.B)));
        separatorTemplate.VisualTree = separatorLine;
        var separator = new Separator
        {
            Style = new Style(typeof(Separator))
            {
                Setters = { new Setter(Control.TemplateProperty, separatorTemplate) },
            },
        };
        menu.Items.Add(separator);
        var custom = new MenuItem { Header = "自定义 / 本地", Tag = "custom" };
        custom.Click += (_, _) =>
        {
            menu.IsOpen = false;
            onSelect("custom");
        };
        menu.Items.Add(custom);
        return menu;
    }

    private FrameworkElement BuildAiProviderCard(AiProviderOption option, DocSheet doc)
    {
        var expanded = _expandedAiProviderId == option.Id;
        var active = _vm.IsProviderActive(option.Id);
        var persisted = _vm.GetAiProvider(option.Id);
        var card = new Border
        {
            Tag = $"ai-provider-card:{option.Id}",
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(10, 8, 10, 10),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFD, 0xF6)),
            BorderBrush = new SolidColorBrush(active ? Color.FromRgb(0x8A, 0x6D, 0x1A) : Color.FromRgb(0xC7, 0xAE, 0x7C)),
            BorderThickness = new Thickness(active ? 1.5 : 1),
            Child = new StackPanel(),
        };
        var content = (StackPanel)card.Child;
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var toggle = GhostButton($"{(expanded ? "▾" : "▸")}  {option.Label}");
        ApplyButtonState(toggle, expanded);
        toggle.Tag = $"ai-provider-toggle:{option.Id}";
        toggle.HorizontalContentAlignment = HorizontalAlignment.Left;
        toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        toggle.Click += (_, e) =>
        {
            e.Handled = true;
            PrepareAiProviderSwitch();
            _expandedAiProviderId = expanded ? null : option.Id;
            _expandedAdvancedAiProviderId = null;
            _deleteArmedAiProviderId = null;
            if (!expanded && _vm.AiProviderId != option.Id) _vm.SelectProvider(option.Id);
            RefreshFrontContent();
        };
        Grid.SetColumn(toggle, 0);
        header.Children.Add(toggle);

        var useButton = GhostButton(active ? "已生效" : "使用此模型");
        useButton.Tag = $"ai-provider-use:{option.Id}";
        useButton.IsEnabled = !active;
        ApplyButtonState(useButton, active);
        useButton.Margin = new Thickness(6, 0, 0, 0);
        useButton.Click += (_, e) =>
        {
            e.Handled = true;
            PrepareAiProviderSwitch();
            _vm.UseProvider(option.Id);
            _deleteArmedAiProviderId = null;
            RefreshFrontContent();
        };
        Grid.SetColumn(useButton, 1);
        header.Children.Add(useButton);

        var armed = _deleteArmedAiProviderId == option.Id;
        var deleteButton = GhostButton(armed ? "再点删除" : "删除");
        deleteButton.Tag = $"ai-provider-delete:{option.Id}";
        ApplyButtonState(deleteButton, armed);
        deleteButton.Margin = new Thickness(6, 0, 0, 0);
        deleteButton.Click += (_, e) =>
        {
            e.Handled = true;
            if (!armed)
            {
                _deleteArmedAiProviderId = option.Id;
                RefreshFrontContent();
                return;
            }
            PrepareAiProviderSwitch();
            _vm.RemoveProvider(option.Id);
            if (_expandedAiProviderId == option.Id) _expandedAiProviderId = null;
            if (_expandedAdvancedAiProviderId == option.Id) _expandedAdvancedAiProviderId = null;
            _deleteArmedAiProviderId = null;
            _aiCascadeOpen = false;
            RefreshFrontContent();
            RefreshAiDetailContent();
            ApplyLayout(animate: MainWindow.AnimationsEnabled);
        };
        Grid.SetColumn(deleteButton, 2);
        header.Children.Add(deleteButton);
        content.Children.Add(header);

        if (expanded && _vm.AiProviderId == option.Id)
            content.Children.Add(BuildAiProviderEditor(option.Id, persisted, doc));
        return card;
    }

    private FrameworkElement BuildAiProviderEditor(string providerId, ProviderConfig? persisted, DocSheet doc)
    {
        TextBox keyBox = null!;
        Action saveAi = () =>
        {
            if (_expandedAdvancedAiProviderId == providerId && !_vm.SaveProviderAdvancedConfig())
            {
                RefreshFrontContent();
                doc.SavedNote.Text = _vm.AiConfigStatus;
                doc.SavedNote.ToolTip = _vm.AiConfigStatus;
                doc.SavedNote.Opacity = 1;
                return;
            }
            var hadKey = _vm.AiApiKey.Trim().Length > 0;
            if (_vm.SaveProvider(notify: false))
            {
                Suppress(() => keyBox.Text = _vm.AiApiKey);
                RefreshFrontContent();
                ShowSaved(doc, hadKey ? "密钥已加密落盘" : null);
            }
            else
            {
                RefreshFrontContent();
                doc.SavedNote.Text = _vm.AiConfigStatus;
                doc.SavedNote.ToolTip = _vm.AiConfigStatus;
                doc.SavedNote.Opacity = 1;
            }
        };

        var stack = new StackPanel();
        stack.Children.Add(FieldRow("名称", FieldBox(_vm.AiLabel, text =>
        {
            _vm.AiLabel = text;
            ScheduleSave(saveAi);
        })));
        stack.Children.Add(FieldRow("Base URL", FieldBox(_vm.AiBaseUrl, text =>
        {
            _vm.AiBaseUrl = text;
            ScheduleSave(saveAi);
        })));
        stack.Children.Add(FieldRow("鉴权类型", PillGroup(
            [("Bearer", "bearer"), ("X-Api-Key", "x-api-key"), ("无鉴权", "none")], _vm.AiAuthType,
            value =>
            {
                _vm.AiAuthType = value;
                saveAi();
            })));
        stack.Children.Add(FieldRow("API Key", KeyEditor(), "输入后加密写入配置文件；解密密钥保存在 Windows 凭据管理器"));

        FrameworkElement KeyEditor()
        {
            Button? testButton = null;
            TextBlock? savedKeyMask = null;
            keyBox = FieldBox(_vm.AiApiKey, text =>
            {
                _vm.AiApiKey = text;
                if (savedKeyMask is not null) savedKeyMask.Visibility = string.IsNullOrEmpty(text) && _vm.HasSavedApiKey ? Visibility.Visible : Visibility.Collapsed;
                if (testButton is not null) testButton.IsEnabled = _vm.CanTestConnection;
                ScheduleSave(saveAi);
            });
            keyBox.Tag = "ai-api-key";
            keyBox.ToolTip = _vm.HasSavedApiKey
                ? "已保存 API Key；输入新内容可替换，留空保存不会清除原密钥"
                : "输入 API Key 后可测试连接";
            keyBox.GotFocus += (_, _) => { if (savedKeyMask is not null) savedKeyMask.Visibility = Visibility.Collapsed; };
            keyBox.LostKeyboardFocus += (_, _) =>
            {
                if (savedKeyMask is not null && string.IsNullOrEmpty(keyBox.Text))
                    savedKeyMask.Visibility = _vm.HasSavedApiKey ? Visibility.Visible : Visibility.Collapsed;
            };
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(keyBox, 0);
            row.Children.Add(keyBox);
            savedKeyMask = new TextBlock
            {
                Tag = "ai-api-key-placeholder",
                Text = _vm.AiApiKeyPlaceholder,
                FontSize = 13,
                FontFamily = Serif(),
                Foreground = new SolidColorBrush(Muted),
                Margin = new Thickness(10, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Visibility = _vm.HasSavedApiKey ? Visibility.Visible : Visibility.Collapsed,
            };
            Grid.SetColumn(savedKeyMask, 0);
            row.Children.Add(savedKeyMask);
            var test = GhostButton(_vm.IsTestingConnection ? "测试中…" : "测试连接");
            testButton = test;
            test.Tag = "ai-test-connection";
            test.IsEnabled = _vm.CanTestConnection;
            test.Margin = new Thickness(8, 0, 0, 0);
            test.VerticalAlignment = VerticalAlignment.Center;
            SetToolTip(test, "使用当前连接信息向 /models 发送轻量请求，验证网络与鉴权");
            test.Click += async (_, e) =>
            {
                e.Handled = true;
                testButton.IsEnabled = false;
                testButton.Content = "测试中…";
                try { await _vm.TestConnectionAsync(); }
                finally { RefreshFrontContent(); }
            };
            Grid.SetColumn(test, 1);
            row.Children.Add(test);
            return row;
        }

        var modelActions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        TextBlock modelListStatus = null!;
        var fetchButton = GhostButton("获取模型列表");
        fetchButton.Tag = "ai-fetch-models";
        fetchButton.IsEnabled = !_vm.IsFetchingAiModels;
        fetchButton.Click += async (_, e) =>
        {
            e.Handled = true;
            fetchButton.IsEnabled = false;
            fetchButton.Content = "获取中…";
            modelListStatus.Text = "正在获取模型列表…";
            try
            {
                await _vm.FetchModelsAsync();
            }
            finally
            {
                RefreshFrontContent();
            }
        };
        var addModelButton = GhostButton("添加模型");
        addModelButton.Tag = "ai-add-model";
        addModelButton.Margin = new Thickness(8, 0, 0, 0);
        addModelButton.Background = new SolidColorBrush(Color.FromArgb(0x33, Red.R, Red.G, Red.B));
        addModelButton.BorderBrush = new SolidColorBrush(Red);
        addModelButton.Foreground = new SolidColorBrush(Red);
        addModelButton.Click += (_, e) =>
        {
            e.Handled = true;
            OpenAiModelDetail(providerId, null);
        };
        modelActions.Children.Add(fetchButton);
        modelActions.Children.Add(addModelButton);
        stack.Children.Add(modelActions);
        modelListStatus = new TextBlock
        {
            Tag = "ai-model-list-status",
            Text = string.IsNullOrWhiteSpace(_vm.AiModelListStatus) ? "尚未获取模型列表" : _vm.AiModelListStatus,
            FontFamily = Serif(),
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Muted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = string.IsNullOrWhiteSpace(_vm.AiModelListStatus) ? Visibility.Collapsed : Visibility.Visible,
        };
        stack.Children.Add(modelListStatus);
        stack.Children.Add(new TextBlock
        {
            Tag = "ai-connection-test-status",
            Text = _vm.AiConnectionTestStatus,
            FontFamily = Serif(),
            FontSize = 10.5,
            Foreground = new SolidColorBrush(_vm.AiConnectionTestStatus.StartsWith("连接成功", StringComparison.Ordinal)
                ? Color.FromRgb(0x3E, 0x7A, 0x5E)
                : Color.FromRgb(0xB0, 0x3A, 0x3A)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = string.IsNullOrWhiteSpace(_vm.AiConnectionTestStatus) ? Visibility.Collapsed : Visibility.Visible,
        });

        if (_vm.AvailableAiModels.Count > 0)
        {
            stack.Children.Add(SectionLabel("可获取模型"));
            foreach (var model in _vm.AvailableAiModels)
            {
                var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = new TextBlock
                {
                    Text = model.DisplayLabel,
                    FontFamily = Serif(),
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Body),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(name, 0);
                row.Children.Add(name);
                var add = GhostButton(model.IsAdded ? "已添加" : "添加");
                add.Tag = $"ai-fetched-add:{model.Id}";
                add.IsEnabled = !model.IsAdded;
                ApplyButtonState(add, model.IsAdded);
                add.Margin = new Thickness(8, 0, 0, 0);
                add.Click += (_, e) =>
                {
                    e.Handled = true;
                    _vm.AddFetchedModel(model.Id);
                    RefreshFrontContent();
                };
                Grid.SetColumn(add, 1);
                row.Children.Add(add);
                stack.Children.Add(row);
            }
        }

        stack.Children.Add(SectionLabel("可用模型"));
        var models = persisted?.Models ?? [];
        if (models.Count == 0)
        {
            stack.Children.Add(NoteLine("尚未添加模型。可手动添加，或从厂商获取。", top: 4));
        }
        foreach (var model in models)
        {
            var row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(model.Label) ? model.Id : $"{model.Label}  ·  {model.Id}",
                FontFamily = Serif(),
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Body),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            };
            Grid.SetColumn(name, 0);
            row.Children.Add(name);
            var actions = new WrapPanel { Orientation = Orientation.Horizontal };
            var effective = _vm.IsModelActive(providerId, model.Id);
            var armedModel = _deleteArmedModelId == model.Id;
            var useModel = GhostButton(effective ? "已生效" : "设为生效");
            useModel.Tag = $"ai-model-use:{model.Id}";
            useModel.IsEnabled = !effective;
            ApplyButtonState(useModel, effective);
            useModel.Margin = new Thickness(4, 0, 0, 0);
            useModel.Click += (_, e) =>
            {
                e.Handled = true;
                _vm.SelectModel(model.Id);
                _deleteArmedModelId = null;
                RefreshFrontContent();
                RefreshAiDetailContent();
            };
            var editModel = GhostButton("修改");
            editModel.Tag = $"ai-model-edit:{model.Id}";
            editModel.Margin = new Thickness(4, 0, 0, 0);
            editModel.Click += (_, e) =>
            {
                e.Handled = true;
                _deleteArmedModelId = null;
                OpenAiModelDetail(providerId, model.Id);
            };
            var removeModel = GhostButton(armedModel ? "再点删除" : "删除");
            removeModel.Tag = $"ai-model-delete:{model.Id}";
            ApplyButtonState(removeModel, armedModel);
            removeModel.Margin = new Thickness(4, 0, 0, 0);
            removeModel.Click += (_, e) =>
            {
                e.Handled = true;
                if (!armedModel)
                {
                    _deleteArmedModelId = model.Id;
                    RefreshFrontContent();
                    return;
                }
                _deleteArmedModelId = null;
                _vm.RemoveModel(model.Id);
                _aiCascadeOpen = false;
                RefreshFrontContent();
                RefreshAiDetailContent();
                ApplyLayout(animate: MainWindow.AnimationsEnabled);
            };
            actions.Children.Add(useModel);
            actions.Children.Add(editModel);
            actions.Children.Add(removeModel);
            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);
            stack.Children.Add(row);
        }

        var advancedOpen = _expandedAdvancedAiProviderId == providerId;
        var advancedHeader = new Grid
        {
            Tag = $"ai-provider-advanced:{providerId}",
            Cursor = Cursors.Hand,
            Margin = new Thickness(0, 14, 0, 8),
            ToolTip = "展开或收起高级设置",
        };
        advancedHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        advancedHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        advancedHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var advancedLine = new Border
        {
            Tag = "ai-provider-advanced-line",
            Height = 1,
            Background = new SolidColorBrush(advancedOpen ? Red : Brown),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        var advancedText = new TextBlock
        {
            Tag = "ai-provider-advanced-text",
            Text = advancedOpen ? "▾ 高级设置" : "▸ 高级设置",
            FontFamily = Serif(),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(advancedOpen ? Red : Body),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var advancedLineRight = new Border
        {
            Tag = "ai-provider-advanced-line",
            Height = 1,
            Background = new SolidColorBrush(advancedOpen ? Red : Brown),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        };
        Grid.SetColumn(advancedText, 1);
        Grid.SetColumn(advancedLineRight, 2);
        advancedHeader.Children.Add(advancedLine);
        advancedHeader.Children.Add(advancedText);
        advancedHeader.Children.Add(advancedLineRight);
        advancedHeader.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            PrepareAiProviderSwitch();
            _expandedAdvancedAiProviderId = advancedOpen ? null : providerId;
            RefreshFrontContent();
        };
        stack.Children.Add(advancedHeader);
        if (advancedOpen) stack.Children.Add(BuildAiProviderAdvanced(doc, saveAi));
        return stack;
    }

    private FrameworkElement BuildAiProviderAdvanced(DocSheet doc, Action saveAi)
    {
        var stack = new StackPanel();
        var paramsSection = SectionLabel("自定义参数");
        paramsSection.ToolTip = "自定义参数按厂商 → 模型 → 思考档位的顺序合并；传输字段不可覆盖。";
        stack.Children.Add(paramsSection);
        stack.Children.Add(BuildParamEditor(_vm.AiProviderParamDrafts, RefreshFrontContent, "ai-provider-param", saveAi));
        stack.Children.Add(SectionLabel("厂商默认思考强度"));
        stack.Children.Add(BuildThinkingEditor(
            _vm.AiProviderThinkingPath,
            _vm.SelectedLevel,
            _vm.AiProviderThinkingLevels,
            value => _vm.AiProviderThinkingPath = value,
            () => _vm.AddProviderThinkingLevel(),
            level => _vm.RemoveProviderThinkingLevel(level),
            RefreshFrontContent,
            "ai-provider-level",
            levelId =>
            {
                if (_vm.SaveProviderAdvancedConfig(levelId)) ShowSaved(doc, "思考强度已生效");
                RefreshFrontContent();
            }));

        var utilities = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var reload = GhostButton("重新加载配置");
        SetToolTip(reload, $"配置文件：{_vm.AiConfigPath}；可直接编辑 vendors 列表与明文 apiKey，重新加载时自动加密迁移。");
        reload.Click += (_, e) =>
        {
            e.Handled = true;
            FlushSave();
            _vm.ReloadAiConfiguration();
            RefreshFrontContent();
            RefreshAiDetailContent();
            ShowSaved(doc, "配置已重载");
        };
        var rotate = GhostButton("轮换解密密钥");
        rotate.Margin = new Thickness(8, 0, 0, 0);
        rotate.Click += (_, e) =>
        {
            e.Handled = true;
            _vm.RotateMasterKeyCommand.Execute(null);
            RefreshFrontContent();
        };
        utilities.Children.Add(reload);
        utilities.Children.Add(rotate);
        stack.Children.Add(utilities);
        stack.Children.Add(new TextBlock
        {
            Text = _vm.AiConfigStatus,
            FontFamily = Serif(),
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Muted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
        });
        return stack;
    }

    private FrameworkElement BuildAiDetailBody(DocSheet doc)
    {
        var stack = new StackPanel();
        stack.Children.Add(FieldRow("模型 ID", TaggedFieldBox("ai-model-id", _vm.AiNewModelId, text => _vm.AiNewModelId = text),
            "填写厂商提供的真实模型 ID，例如 deepseek-chat"));
        stack.Children.Add(FieldRow("显示名称", TaggedFieldBox("ai-model-label", _vm.AiModelDraftLabel, text => _vm.AiModelDraftLabel = text)));

        var paramsSection = SectionLabel("自定义参数");
        paramsSection.ToolTip = "模型级 staticParams 会整条替换厂商同名参数；传输字段不可覆盖。";
        stack.Children.Add(paramsSection);
        stack.Children.Add(BuildParamEditor(_vm.AiModelParamDrafts, () => RefreshAiDetailContent(), "ai-model-param", () => AutoSaveAiModelDraft(doc)));

        stack.Children.Add(SectionLabel("思考强度"));
        stack.Children.Add(BuildThinkingEditor(
            _vm.AiThinkingPath,
            _vm.ModelActiveLevelId,
            _vm.AiThinkingLevels,
            value => _vm.AiThinkingPath = value,
            () => _vm.AddThinkingLevel(),
            level => _vm.RemoveThinkingLevel(level),
            () => RefreshAiDetailContent(),
            "ai-model-level",
            levelId => SaveAiModelDraft(doc, levelId)));

        stack.Children.Add(new TextBlock
        {
            Text = _vm.AiConfigStatus,
            FontFamily = Serif(),
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Muted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
        });
        var scroll = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        return scroll;
    }

    private void PrepareAiProviderSwitch()
    {
        _deleteArmedThinkingLevel = null;
        _deleteArmedParam = null;
        _deleteArmedModelId = null;
        if (_aiCascadeOpen) CloseAiCascade();
        else FlushSave();
    }

    private void SaveAiModelDraft(DocSheet doc, string? activateLevelId, bool keepOpen = true)
    {
        if (_modelDetailProviderId != _vm.AiProviderId)
        {
            CloseAiCascade();
            return;
        }
        if (_vm.SaveModelDraft(activateLevelId, keepEditing: keepOpen))
        {
            RefreshAiDetailContent();
            RefreshFrontContent();
            ShowSaved(doc, activateLevelId is null ? "已自动保存" : "思考强度已生效");
            return;
        }
        RefreshAiDetailContent();
        doc.SavedNote.Text = _vm.AiConfigStatus;
        doc.SavedNote.ToolTip = _vm.AiConfigStatus;
        doc.SavedNote.Opacity = 1;
    }

    private FrameworkElement BuildParamEditor(
        ObservableCollection<AiParamDraft> drafts,
        Action refresh,
        string tagPrefix,
        Action? changed = null)
    {
        var stack = new StackPanel();
        if (drafts.Count > 0)
        {
            var table = new Grid { Tag = $"{tagPrefix}:table" };
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AddThinkingHeader(table, 0, 0, "参数名");
            AddThinkingHeader(table, 0, 1, "参数值");
            AddThinkingHeader(table, 0, 2, "状态");
            AddThinkingHeader(table, 0, 3, "删除");
            for (var i = 0; i < drafts.Count; i++)
            {
                var param = drafts[i];
                var row = table.RowDefinitions.Count;
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var rowBackground = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFD, 0xF6)),
                    Margin = new Thickness(0, 3, 0, 3),
                };
                Grid.SetRow(rowBackground, row);
                Grid.SetColumnSpan(rowBackground, 4);
                rowBackground.IsHitTestVisible = false;
                table.Children.Add(rowBackground);

                var key = FieldBox(param.Key, text => param.Key = text);
                key.Tag = $"{tagPrefix}:key:{i}";
                key.Margin = new Thickness(3, 4, 3, 4);
                Grid.SetRow(key, row);
                table.Children.Add(key);

                var value = FieldBox(param.Value, text => param.Value = text);
                value.Tag = $"{tagPrefix}:value:{i}";
                value.ToolTip = "合法 JSON：\"high\"、true、false、null 或对象";
                value.Margin = new Thickness(3, 4, 3, 4);
                Grid.SetRow(value, row);
                Grid.SetColumn(value, 1);
                table.Children.Add(value);

                var toggle = GhostButton(param.Enabled ? "启用" : "取消");
                toggle.Tag = $"{tagPrefix}:toggle:{i}";
                ApplyButtonState(toggle, param.Enabled);
                toggle.Padding = new Thickness(10, 4, 10, 4);
                toggle.Margin = new Thickness(6, 4, 3, 4);
                toggle.VerticalAlignment = VerticalAlignment.Center;
                toggle.Click += (_, e) =>
                {
                    e.Handled = true;
                    param.Enabled = !param.Enabled;
                    toggle.Content = param.Enabled ? "启用" : "取消";
                    ApplyButtonState(toggle, param.Enabled);
                    changed?.Invoke();
                };
                Grid.SetRow(toggle, row);
                Grid.SetColumn(toggle, 2);
                table.Children.Add(toggle);

                var armedParam = _deleteArmedParam is { } armedParamState
                    && armedParamState.TagPrefix == tagPrefix
                    && ReferenceEquals(armedParamState.Param, param);
                var remove = GhostButton(armedParam ? "再点删除" : "删除");
                remove.Tag = $"{tagPrefix}:remove:{i}";
                ApplyButtonState(remove, armedParam);
                remove.Padding = new Thickness(8, 4, 8, 4);
                remove.MinWidth = 52;
                remove.Margin = new Thickness(6, 4, 0, 4);
                remove.VerticalAlignment = VerticalAlignment.Center;
                remove.Click += (_, e) =>
                {
                    e.Handled = true;
                    if (!armedParam)
                    {
                        _deleteArmedParam = (tagPrefix, param);
                        refresh();
                        return;
                    }
                    _deleteArmedParam = null;
                    if (tagPrefix == "ai-model-param") _vm.RemoveModelParam(param);
                    else _vm.RemoveProviderParam(param);
                    refresh();
                    changed?.Invoke();
                };
                Grid.SetRow(remove, row);
                Grid.SetColumn(remove, 3);
                table.Children.Add(remove);
            }
            stack.Children.Add(new ScrollViewer
            {
                Tag = $"{tagPrefix}:list",
                Content = table,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }
        var add = GhostButton("添加参数");
        add.Tag = $"{tagPrefix}:add";
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        add.Margin = new Thickness(0, 6, 0, 0);
        add.Click += (_, e) =>
        {
            e.Handled = true;
            _deleteArmedParam = null;
            if (tagPrefix == "ai-model-param") _vm.AddModelParam();
            else _vm.AddProviderParam();
            refresh();
        };
        stack.Children.Add(add);
        return stack;
    }

    private FrameworkElement BuildThinkingEditor(
        string path,
        string? activeLevel,
        ObservableCollection<AiThinkingLevelDraft> levels,
        Action<string> setPath,
        Action addLevel,
        Action<AiThinkingLevelDraft> removeLevel,
        Action refresh,
        string tagPrefix,
        Action<string>? activateLevel)
    {
        var stack = new StackPanel();
        stack.Children.Add(FieldRow("参数路径", FieldBox(path, setPath),
            "例如 reasoning_effort、enable_thinking 或 thinking.type"));

        var table = new Grid { Tag = $"{tagPrefix}:table" };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddThinkingHeader(table, 0, 0, "档位 ID");
        AddThinkingHeader(table, 0, 1, "参数值");
        AddThinkingHeader(table, 0, 2, "删除");
        AddThinkingHeader(table, 0, 3, "生效");
        var effectiveActive = activeLevel ?? levels.FirstOrDefault()?.Id;

        foreach (var level in levels)
        {
            var row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var rowBackground = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFD, 0xF6)),
                Margin = new Thickness(0, 3, 0, 3),
            };
            Grid.SetRow(rowBackground, row);
            Grid.SetColumnSpan(rowBackground, 4);
            rowBackground.IsHitTestVisible = false;
            table.Children.Add(rowBackground);

            var idBox = FieldBox(level.Id, text => level.Id = text);
            idBox.Tag = $"{tagPrefix}:id:{level.Id}";
            idBox.Margin = new Thickness(3, 4, 3, 4);
            Grid.SetRow(idBox, row);
            table.Children.Add(idBox);

            var valueBox = FieldBox(level.Value, text => level.Value = text);
            valueBox.Tag = $"{tagPrefix}:value:{level.Id}";
            valueBox.ToolTip = "合法 JSON：\"high\"、true、false 或 null";
            valueBox.Margin = new Thickness(3, 4, 3, 4);
            Grid.SetRow(valueBox, row);
            Grid.SetColumn(valueBox, 1);
            table.Children.Add(valueBox);

            var armed = _deleteArmedThinkingLevel is { } armedLevel
                && armedLevel.TagPrefix == tagPrefix
                && ReferenceEquals(armedLevel.Level, level);
            var remove = GhostButton(armed ? "再点删除" : "删除");
            remove.Tag = $"{tagPrefix}:delete:{level.Id}";
            ApplyButtonState(remove, armed);
            remove.Padding = new Thickness(8, 4, 8, 4);
            remove.MinWidth = 52;
            remove.Margin = new Thickness(6, 4, 0, 4);
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Click += (_, e) =>
            {
                e.Handled = true;
                if (!armed)
                {
                    _deleteArmedThinkingLevel = (tagPrefix, level);
                    refresh();
                    return;
                }
                _deleteArmedThinkingLevel = null;
                removeLevel(level);
                refresh();
            };
            Grid.SetRow(remove, row);
            Grid.SetColumn(remove, 2);
            table.Children.Add(remove);

            if (activateLevel is not null)
            {
                var isActive = level.Id == effectiveActive;
                var activate = GhostButton(isActive ? "已生效" : "生效");
                activate.Tag = $"{tagPrefix}:activate:{level.Id}";
                ApplyButtonState(activate, isActive);
                activate.Padding = new Thickness(10, 4, 10, 4);
                activate.Margin = new Thickness(6, 4, 3, 4);
                activate.VerticalAlignment = VerticalAlignment.Center;
                activate.Click += (_, e) =>
                {
                    e.Handled = true;
                    activateLevel(level.Id);
                };
                Grid.SetRow(activate, row);
                Grid.SetColumn(activate, 3);
                table.Children.Add(activate);
            }
        }

        stack.Children.Add(new ScrollViewer
        {
            Tag = $"{tagPrefix}:list",
            Content = table,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 4, 0, 0),
        });

        var add = GhostButton("添加档位");
        add.Tag = $"{tagPrefix}:add";
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        add.Margin = new Thickness(0, 6, 0, 0);
        add.Click += (_, e) =>
        {
            e.Handled = true;
            _deleteArmedThinkingLevel = null;
            addLevel();
            refresh();
        };
        stack.Children.Add(add);
        return stack;
    }

    private static void AddThinkingHeader(Grid table, int row, int column, string text)
    {
        var header = new TextBlock
        {
            Text = text,
            FontFamily = Serif(),
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Muted),
            Margin = new Thickness(3, 2, 3, 5),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(header, row);
        Grid.SetColumn(header, column);
        table.Children.Add(header);
    }

    private static FrameworkElement SectionLabel(string text)
    {
        var grid = new Grid { Tag = "settings-section-label", Margin = new Thickness(0, 16, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new Border
        {
            Width = 18,
            Height = 18,
            Background = new SolidColorBrush(Red),
            Child = new TextBlock
            {
                Text = "§",
                FontFamily = Serif(),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF7, 0xE0)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var title = new TextBlock
        {
            Text = text,
            FontFamily = Readable(),
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Ink),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 10, 0),
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);
        var line = new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromArgb(0x66, 0x6F, 0x62, 0x47)),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        Grid.SetColumn(line, 2);
        grid.Children.Add(line);
        return grid;
    }

    /// <summary>快捷键卷宗：双列键位索引（左=动作名，虚线引导，右=键位签），同功能键位在同一块里。</summary>
    /// <remarks>功能块按列实测高装箱，同功能键位不拆开；恢复默认按钮常驻页眉，不参与跳页。
    /// 超过一页时在纸右缘挂一张彩色索引贴作翻页开关。可改绑动作点键位签进录入，固定键位只列不改。</remarks>
    private FrameworkElement BuildHotkeyBody(DocSheet doc)
    {
        _hotkeyTags.Clear();
        _pageTags.Clear();
        _hotkeyPages.Clear();
        _hotkeyNote = null;

        doc.HeaderActions.Children.Clear();
        var reset = HotkeyResetBlock();
        reset.Margin = new Thickness(0, 0, 0, 3);
        doc.HeaderActions.Children.Add(reset);

        var colCount = doc.BodyW >= 400 ? 2 : 1; // 纸窄到放不下两列才退回单列
        const double gap = 22;
        var colW = (doc.BodyW - gap * (colCount - 1)) / colCount;

        var blocks = new List<(FrameworkElement El, double H)>();
        void AddBlock(FrameworkElement el)
        {
            el.Measure(new Size(colW, double.PositiveInfinity));
            blocks.Add((el, el.DesiredSize.Height));
        }

        foreach (var (title, sub, items) in HotkeyGroups)
        {
            var rows = new List<FrameworkElement>(items.Length);
            foreach (var (actionId, key, label) in items)
            {
                if (actionId is null) rows.Add(HotkeyRow(label!, key!, null));
                else if (actionId.StartsWith("page.", StringComparison.Ordinal) &&
                         PageNavigationService.Find(actionId["page.".Length..]) is { } page)
                    rows.Add(HotkeyRow(page.Title, null, null, page));
                else if (HotkeyService.Find(actionId) is { } action)
                    rows.Add(HotkeyRow(TrimGroup(action.Title, title), null, action));
            }
            AddBlock(HotkeyBlock(title, sub, rows));
        }
        var contentH = Math.Max(80, doc.BodyH);

        var pages = new List<List<List<FrameworkElement>>>();
        var usedH = new List<List<double>>();
        void NewPage()
        {
            var cols = new List<List<FrameworkElement>>();
            var used = new List<double>();
            for (var i = 0; i < colCount; i++)
            {
                cols.Add(new List<FrameworkElement>());
                used.Add(0);
            }
            pages.Add(cols);
            usedH.Add(used);
        }
        int PickColumn(List<double> used, double h)
        {
            var pick = -1;
            for (var i = 0; i < used.Count; i++)
                if (used[i] + h <= contentH && (pick < 0 || used[i] < used[pick])) pick = i;
            return pick;
        }

        NewPage();
        foreach (var (el, h) in blocks)
        {
            var col = PickColumn(usedH[^1], h);
            if (col < 0)
            {
                NewPage();
                col = Math.Max(0, PickColumn(usedH[^1], h)); // 一块比整页还高时独占一列，不丢内容
            }
            pages[^1][col].Add(el);
            usedH[^1][col] += h;
        }

        foreach (var cols in pages)
        {
            var grid = new Grid();
            for (var i = 0; i < cols.Count; i++)
            {
                if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colW) });
                var column = new StackPanel();
                foreach (var el in cols[i]) column.Children.Add(el);
                Grid.SetColumn(column, 2 * i);
                grid.Children.Add(column);
            }
            if (cols.Count > 1)
            {
                var divider = new Border
                {
                    Width = 1,
                    Background = new SolidColorBrush(Color.FromArgb(0x40, 0x8A, 0x6A, 0x3F)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    IsHitTestVisible = false,
                };
                Grid.SetColumn(divider, 1); // 两列之间的 gap 列（宽 22）
                grid.Children.Add(divider);
            }
            _hotkeyPages.Add(grid);
        }

        doc.BodyPage = Math.Clamp(doc.BodyPage, 0, _hotkeyPages.Count - 1); // 重排后页数可能变少
        var host = new ContentControl { Content = _hotkeyPages[doc.BodyPage], VerticalAlignment = VerticalAlignment.Top };
        _hotkeyNote = NoteLine("", top: 8);
        _hotkeyNote.MinHeight = 15; // 结果/报错注记常驻页脚，改绑反馈不会因翻页换位置

        var root = new Grid();
        root.Children.Add(host);
        if (_hotkeyPages.Count > 1) root.Children.Add(HotkeyTab(doc, host, _hotkeyPages.Count));

        var dock = new DockPanel();
        DockPanel.SetDock(_hotkeyNote, Dock.Bottom);
        dock.Children.Add(_hotkeyNote);
        dock.Children.Add(root);
        return dock;
    }

    /// <summary>组名已在块标题上印过一次，行首重复的去掉：「画布」块里的「画布移除卡片（任务保留）」只留「移除卡片（任务保留）」。</summary>
    private static string TrimGroup(string title, string group)
        => title.StartsWith(group, StringComparison.Ordinal) ? title[group.Length..] : title;

    /// <summary>纸右缘的索引贴：显示当前页，点一下翻到下一页，最后一页翻回第一页。</summary>
    private FrameworkElement HotkeyTab(DocSheet doc, ContentControl host, int pageCount)
    {
        var label = new TextBlock
        {
            FontFamily = Serif(),
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF7, 0xE6)),
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var tab = new Border
        {
            Width = 74,
            Height = 30,
            Background = new SolidColorBrush(Color.FromRgb(0x7D, 0x8C, 0x6A)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x58, 0x64, 0x49)),
            BorderThickness = new Thickness(2, 1, 1, 1),
            CornerRadius = new CornerRadius(2, 0, 0, 2),
            Cursor = Cursors.Hand,
            ToolTip = "索引标记 · 点击切换快捷键页",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 44, -62, 0),
            Padding = new Thickness(4, 0, 8, 0),
            Child = label,
        };

        void ShowPage() => label.Text = $"◆ {doc.BodyPage + 1:00} / {pageCount:00}";

        ShowPage();
        tab.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            EndCapture(); // 翻页时结束录入，钩子与「按下键位…」文案不留到下一页
            doc.BodyPage = (doc.BodyPage + 1) % pageCount;
            host.Content = _hotkeyPages[doc.BodyPage];
            ShowPage();
        };
        return tab;
    }

    /// <summary>功能块 = 分组小标题 + 细线 + 组内键位行，整块参与分页装箱。</summary>
    private static FrameworkElement HotkeyBlock(string title, string sub, IEnumerable<FrameworkElement> rows)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        stack.Children.Add(SectionLabel(title));
        foreach (var row in rows) stack.Children.Add(row);
        return stack;
    }

    /// <summary>键位索引行：左动作名、中虚线引导、右键位签。action 非空 = 可改绑（点签录键），否则固定键位签。</summary>
    private FrameworkElement HotkeyRow(string label, string? fixedKey, HotkeyAction? action, PageNavigationTarget? page = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 8 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new TextBlock
        {
            Text = label,
            FontSize = 13,
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Body),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        var leader = new Rectangle
        {
            Height = 3,
            Fill = LeaderDots,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 6, 0),
        };
        Grid.SetColumn(leader, 1);
        grid.Children.Add(leader);

        UIElement tag = page is not null ? PageKeyChip(page) : action is null ? FixedKeyChip(fixedKey!) : RebindKeyChip(action);
        Grid.SetColumn(tag, 2);
        grid.Children.Add(tag);
        return grid;
    }

    private Button RebindKeyChip(HotkeyAction action)
    {
        var tag = GhostButton(_hotkeys.GestureFor(action.Id));
        tag.MinWidth = 82;
        tag.VerticalAlignment = VerticalAlignment.Center;
        tag.HorizontalAlignment = HorizontalAlignment.Right;
        tag.Margin = new Thickness(0, 0, 3, 0);
        SetToolTip(tag, $"点击后按下新键位（默认 {action.DefaultGesture}）");
        tag.Click += (_, _) => BeginCapture(action, tag);
        _hotkeyTags[action.Id] = tag;
        return tag;
    }

    private Button PageKeyChip(PageNavigationTarget page)
    {
        var tag = GhostButton(_pageNavigation.LabelFor(page.Id));
        tag.MinWidth = 82;
        tag.VerticalAlignment = VerticalAlignment.Center;
        tag.HorizontalAlignment = HorizontalAlignment.Right;
        tag.Margin = new Thickness(0, 0, 3, 0);
        SetToolTip(tag, "点击后按下数字键 0–9；同层编号不能重复，待办纸与设置资料可共用");
        tag.Click += (_, _) => BeginPageCapture(page, tag);
        _pageTags[page.Id] = tag;
        return tag;
    }

    private static Border FixedKeyChip(string key) => new()
    {
        Tag = "settings-fixed-key",
        UseLayoutRounding = true,
        SnapsToDevicePixels = true,
        Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFD, 0xF6)),
        CornerRadius = new CornerRadius(2),
        BorderBrush = new SolidColorBrush(Brown),
        BorderThickness = new Thickness(1.5),
        Padding = new Thickness(8, 3, 8, 4),
        MinWidth = 56,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Right,
        Margin = new Thickness(0, 0, 3, 0),
        ToolTip = "固定键位：承担入口或逐层链路，不开放改绑",
        Child = new TextBlock
        {
            Text = key,
            FontSize = 11,
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Body),
            FontWeight = FontWeights.Normal,
            TextAlignment = TextAlignment.Center,
        },
    };

    private FrameworkElement HotkeyResetBlock()
    {
        var btn = GhostButton("全部恢复默认键位");
        btn.Tag = "settings-hotkey-reset";
        btn.HorizontalAlignment = HorizontalAlignment.Right;
        btn.Click += (_, _) =>
        {
            EndCapture();
            _hotkeys.ResetAll();
            _pageNavigation.ResetAll();
            RefreshHotkeyTags();
            SetHotkeyNote("已恢复默认键位与页面数字");
            ShowSaved(_frontDoc, "键位已存档");
        };
        return btn;
    }

    /// <summary>录入：接住窗级隧道（handledEventsToo，录入期间任何控件都不许先把键吃掉）。</summary>
    private void BeginCapture(HotkeyAction action, Button tag)
    {
        EndCapture();
        _capturing = action;
        _capturingTag = tag;
        tag.Content = "按下键位…";
        SetHotkeyNote($"正在给「{action.Title}」录键位，按 Esc 取消");
        var window = Window.GetWindow(this);
        if (window is null) return;
        _captureHandler = (_, e) => OnCaptureKey(e);
        window.AddHandler(UIElement.PreviewKeyDownEvent, _captureHandler, handledEventsToo: true);
    }

    private void BeginPageCapture(PageNavigationTarget page, Button tag)
    {
        EndCapture();
        _capturingPage = page;
        _capturingPageTag = tag;
        tag.Content = "按下数字…";
        SetHotkeyNote($"正在给「{page.Title}」设置页面数字，按数字键 0–9，Esc 取消");
        var window = Window.GetWindow(this);
        if (window is null) return;
        _captureHandler = (_, e) => OnCaptureKey(e);
        window.AddHandler(UIElement.PreviewKeyDownEvent, _captureHandler, handledEventsToo: true);
    }

    private void OnCaptureKey(KeyEventArgs e)
    {
        if (_capturing is null && _capturingPage is null) return;
        if (_capturingTag is null && _capturingPageTag is null) return;
        e.Handled = true; // 录入态吞掉所有按键，免得顺手触发收纸/切纸
        if (e.Key == Key.Escape)
        {
            SetHotkeyNote("录入已取消");
            EndCapture();
            return;
        }
        // 带 Alt 的组合，WPF 把实体键报成 Key.System、真键在 SystemKey，不还原会录成「Alt+System」
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HotkeyService.IsModifierKey(key)) return; // 只按下修饰键 → 继续等实体键

        if (_capturingPage is { } page && _capturingPageTag is not null)
        {
            if (Keyboard.Modifiers != ModifierKeys.None)
                SetHotkeyNote("页面数字不能带修饰键，请直接按数字键 0–9");
            else if (_pageNavigation.Bind(page.Id, key, out var pageMessage))
            {
                SetHotkeyNote($"「{page.Title}」已设为 {_pageNavigation.LabelFor(page.Id)}");
                ShowSaved(_frontDoc, "键位已存档");
            }
            else SetHotkeyNote($"设置失败：{pageMessage}，仍为 {_pageNavigation.LabelFor(page.Id)}");
            EndCapture();
            RefreshHotkeyTags();
            return;
        }

        if (_capturing is not { } action || _capturingTag is null) return;
        var gesture = HotkeyService.Format(Keyboard.Modifiers, key);
        if (_hotkeys.Bind(action.Id, gesture, out var message))
        {
            SetHotkeyNote($"「{action.Title}」已绑到 {gesture}" + (message is null ? "" : $"（{message}）"));
            ShowSaved(_frontDoc, "键位已存档");
        }
        else
        {
            SetHotkeyNote($"改绑失败：{message}，仍为 {_hotkeys.GestureFor(action.Id)}");
        }
        EndCapture();
        RefreshHotkeyTags();
    }

    private void EndCapture()
    {
        if (_captureHandler is not null)
        {
            Window.GetWindow(this)?.RemoveHandler(UIElement.PreviewKeyDownEvent, _captureHandler);
            _captureHandler = null;
        }
        if (_capturing is not null && _capturingTag is not null)
            _capturingTag.Content = _hotkeys.GestureFor(_capturing.Id);
        if (_capturingPage is not null && _capturingPageTag is not null)
            _capturingPageTag.Content = _pageNavigation.LabelFor(_capturingPage.Id);
        _capturing = null;
        _capturingTag = null;
        _capturingPage = null;
        _capturingPageTag = null;
    }

    private void RefreshHotkeyTags()
    {
        foreach (var (id, tag) in _hotkeyTags)
            tag.Content = _hotkeys.GestureFor(id);
        foreach (var (id, tag) in _pageTags)
            tag.Content = _pageNavigation.LabelFor(id);
    }

    private void SetHotkeyNote(string text)
    {
        if (_hotkeyNote is not null) _hotkeyNote.Text = text;
    }

    private FrameworkElement BuildAboutBody()
    {
        var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo");
        var updates = App.Services.GetRequiredService<UpdateService>();
        var stack = new StackPanel();
        stack.Children.Add(SectionLabel("通知"));
        stack.Children.Add(ToggleRow("即时弹出", "开启后通知发生时直接显示；关闭后仅在标题栏通知图标上累计未读数量", _vm.NotificationsShowImmediately, v =>
        {
            _vm.NotificationsShowImmediately = v;
            _vm.SaveNotifications(notify: false);
        }));
        stack.Children.Add(NoteLine("通知仅保留近 7 天且不会同步；软件未打开时，非到期提醒只累计未读。", top: 8));

        stack.Children.Add(SectionLabel("更新"));
        stack.Children.Add(ToggleRow("自动检查", "启动后每天最多检查一次；关闭后仍可在关于页手动检查", _vm.AutoCheckUpdates, v =>
        {
            _vm.AutoCheckUpdates = v;
            _vm.SaveUpdates(notify: false);
        }));

        var versionText = new TextBlock
        {
            Text = "v" + updates.CurrentVersion,
            FontSize = 12.5,
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Body),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var actionButton = GhostButton("检查更新");
        actionButton.Tag = "settings-update-action";
        actionButton.Width = 84;
        actionButton.Height = 30;
        actionButton.Padding = new Thickness(8, 3, 8, 3);
        actionButton.VerticalAlignment = VerticalAlignment.Center;
        ApplyButtonState(actionButton, false);
        var versionGrid = new Grid();
        versionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        versionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        versionGrid.Children.Add(versionText);
        Grid.SetColumn(actionButton, 1);
        versionGrid.Children.Add(actionButton);
        stack.Children.Add(FieldRow("版本", versionGrid));

        var status = NoteLine(updates.Status, top: 6);
        var progress = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Height = 6,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = Visibility.Collapsed,
        };

        actionButton.Click += async (_, _) =>
        {
            if (updates.IsDownloaded)
            {
                var owner = Window.GetWindow(this);
                var result = MessageBox.Show(owner,
                    "更新已下载。应用将关闭并重启，未保存的内容可能丢失。是否立即更新？",
                    "easyTodo 更新",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Question);
                if (result == MessageBoxResult.OK)
                {
                    updates.ApplyAndRestart();
                }
            }
            else if (updates.HasUpdate)
            {
                await updates.DownloadAsync();
            }
            else
            {
                await updates.CheckForUpdatesAsync();
            }
        };

        void Refresh()
        {
            versionText.Text = "v" + updates.CurrentVersion;
            status.Text = updates.Status;
            actionButton.IsEnabled = !updates.IsBusy;
            actionButton.Content = updates.IsBusy
                ? "处理中…"
                : updates.IsDownloaded
                    ? "立即更新"
                    : updates.HasUpdate
                        ? "下载更新"
                        : "检查更新";
            progress.Visibility = updates.IsBusy && updates.Progress > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            progress.Value = updates.Progress;
        }

        EventHandler stateHandler = (_, _) =>
        {
            if (Dispatcher.CheckAccess()) Refresh();
            else Dispatcher.BeginInvoke(Refresh);
        };
        EventHandler<int> progressHandler = (_, value) =>
        {
            if (Dispatcher.CheckAccess()) progress.Value = value;
            else Dispatcher.BeginInvoke(() => progress.Value = value);
        };
        updates.StateChanged += stateHandler;
        updates.DownloadProgress += progressHandler;
        stack.Unloaded += (_, _) =>
        {
            updates.StateChanged -= stateHandler;
            updates.DownloadProgress -= progressHandler;
        };
        stack.Children.Add(status);
        stack.Children.Add(progress);
        Refresh();

        stack.Children.Add(SectionLabel("启动"));
        stack.Children.Add(ToggleRow("开机自启动", "登录 Windows 后自动启动 easyTodo；可在系统「启动应用」中关闭", _vm.AutoStartEnabled, v =>
        {
            _vm.AutoStartEnabled = v;
            _vm.SaveAutoStart(notify: false);
        }));

        stack.Children.Add(SectionLabel("应用"));
        stack.Children.Add(StaticRow("程序目录", Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)));
        stack.Children.Add(StaticRow("数据目录", dataDir));
        return stack;
    }

    // ===== 编辑器小件 =====

    private static FrameworkElement FieldRow(string label, FrameworkElement editor, string? note = null)
    {
        var lab = new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Body),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            ToolTip = note,
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var keyCell = new Border
        {
            Tag = "settings-form-key",
            Background = new SolidColorBrush(Color.FromArgb(0x2E, 0x8A, 0x6A, 0x3F)),
            BorderBrush = new SolidColorBrush(Brown),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(8, 6, 8, 6),
            Child = lab,
        };
        var valueCell = new Border
        {
            Tag = "settings-form-value",
            Background = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFD, 0xF6)),
            Padding = new Thickness(6, 4, 6, 4),
            Child = editor,
        };
        grid.Children.Add(keyCell);
        Grid.SetColumn(valueCell, 1);
        grid.Children.Add(valueCell);
        var row = new Border
        {
            Tag = "settings-form-row",
            MinHeight = 42,
            Margin = new Thickness(0, 6, 0, 0),
            BorderBrush = new SolidColorBrush(Brown),
            BorderThickness = new Thickness(1),
            Child = grid,
        };
        if (note is not null)
        {
            row.ToolTip = note;
            editor.ToolTip = note;
        }
        return row;
    }

    /// <summary>资料文本框（暖白纸片嵌在牛皮纸上）；改动即提交 VM + 防抖存档。</summary>
    private TextBox TaggedFieldBox(string tag, string initial, Action<string> commit)
    {
        var box = FieldBox(initial, commit);
        box.Tag = tag;
        return box;
    }

    private void BindAiModelBlurSave(FrameworkElement editor)
    {
        editor.LostKeyboardFocus += (_, e) =>
        {
            if (editor.Tag is not string currentTag || !currentTag.StartsWith("ai-model-", StringComparison.Ordinal) || _aiAutoSaving) return;
            if (e.NewFocus is TextBoxBase or ComboBox && e.NewFocus is FrameworkElement next && next.Tag is string tag && tag.StartsWith("ai-model-", StringComparison.Ordinal)) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (_aiCascadeOpen && _aiDetailDoc is not null && !_aiAutoSaving)
                    AutoSaveAiModelDraft(_aiDetailDoc);
            }));
        };
    }

    private TextBox FieldBox(string initial, Action<string> commit)
    {
        var box = new TextBox
        {
            Text = initial,
            Height = 34,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = Serif(),
            FontSize = 13,
            Foreground = new SolidColorBrush(Ink),
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFD, 0xF6)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xB9, 0xA3, 0x77)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 4, 8, 4),
            CaretBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x54, 0x33)),
        };
        box.TextChanged += (_, _) =>
        {
            if (_suppress > 0) return;
            commit(box.Text);
        };
        BindAiModelBlurSave(box);
        return box;
    }

    /// <summary>胶囊选择组（角色 / 鉴权类型）：选中 = 黄铜底，点击即提交 + 即时存档。</summary>
    private FrameworkElement PillGroup((string Label, string Value)[] options, string current, Action<string> onPick)
    {
        var selected = current;
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var pills = new List<(Border B, TextBlock T, string V)>();
        foreach (var (label, value) in options)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(2),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(10, 4, 10, 5),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand,
            };
            var t = new TextBlock { Text = label, FontSize = 11.5, FontFamily = Serif(), FontWeight = FontWeights.Normal };
            b.Child = t;
            b.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (selected == value) return;
                selected = value;
                Paint();
                onPick(value);
            };
            pills.Add((b, t, value));
            panel.Children.Add(b);
        }
        void Paint()
        {
            foreach (var (b, t, v) in pills)
            {
                var on = v == selected;
                b.Background = on ? new SolidColorBrush(Color.FromArgb(0x22, Red.R, Red.G, Red.B)) : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFD, 0xF6));
                b.BorderBrush = new SolidColorBrush(on ? Red : Brown);
                b.BorderThickness = new Thickness(1.5);
                t.Foreground = new SolidColorBrush(on ? Red : Body);
                t.FontWeight = FontWeights.Normal;
            }
        }
        Paint();
        return panel;
    }

    private FrameworkElement ToggleRow(string label, string description, bool isOn, Action<bool> onChanged)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var paper = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFD, 0xF6));
        var keyCell = new Border
        {
            Tag = "settings-form-key",
            Background = new SolidColorBrush(Color.FromArgb(0x2E, 0x8A, 0x6A, 0x3F)),
            BorderBrush = new SolidColorBrush(Brown),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(8, 8, 8, 8),
            Child = new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                FontFamily = Serif(),
                Foreground = new SolidColorBrush(Body),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = label,
            },
        };
        var descriptionCell = new Border
        {
            Tag = "settings-toggle-description",
            Background = paper,
            Padding = new Thickness(10, 7, 10, 7),
            Child = new TextBlock
            {
                Text = description,
                FontSize = 11,
                FontFamily = Serif(),
                Foreground = new SolidColorBrush(Muted),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(descriptionCell, 1);
        grid.Children.Add(descriptionCell);
        var actionCell = new Border
        {
            Tag = "settings-form-value",
            Background = paper,
            BorderBrush = new SolidColorBrush(Brown),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(8, 6, 8, 6),
            Child = ToggleSwitch(isOn, onChanged),
        };
        Grid.SetColumn(actionCell, 2);
        grid.Children.Add(actionCell);
        grid.Children.Add(keyCell);
        return new Border
        {
            Tag = "settings-form-row",
            MinHeight = 48,
            Margin = new Thickness(0, 6, 0, 0),
            BorderBrush = new SolidColorBrush(Brown),
            BorderThickness = new Thickness(1),
            Child = grid,
        };
    }

    private Button ToggleSwitch(bool isOn, Action<bool> onChanged)
    {
        var enabled = isOn;
        var button = GhostButton(enabled ? "已启用" : "启用");
        button.Tag = "settings-toggle-button";
        button.Width = 72;
        button.Height = 32;
        button.Padding = new Thickness(10, 4, 10, 4);
        button.VerticalAlignment = VerticalAlignment.Center;
        ApplyButtonState(button, enabled);
        button.Click += (_, _) =>
        {
            enabled = !enabled;
            button.Content = enabled ? "已启用" : "启用";
            ApplyButtonState(button, enabled);
            onChanged(enabled);
        };
        return button;
    }

    /// <summary>静态资料行（快捷键 / 关于）：键格 + 说明值，与可编辑表单共用纸质表格边框。</summary>
    private static FrameworkElement StaticRow(string key, string desc)
    {
        var text = new TextBlock
        {
            Text = desc,
            FontSize = 12.5,
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Body),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        return FieldRow(key, text);
    }

    private static TextBlock NoteLine(string text, double top = 10)
        => new()
        {
            Text = text,
            FontSize = 11,
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Muted),
            Margin = new Thickness(0, top, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        };

    private static void SetToolTip(FrameworkElement element, string text)
    {
        element.ToolTip = text;
    }

    private Button GhostButton(string text)
    {
        return new Button
        {
            Content = text,
            Style = SettingsButtonStyle,
            Cursor = Cursors.Hand,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
        };
    }

    private static void ApplyButtonState(Button button, bool active)
    {
        button.Background = new SolidColorBrush(active
            ? Color.FromArgb(0x33, Red.R, Red.G, Red.B)
            : Color.FromArgb(0x66, 0xFF, 0xFD, 0xF6));
        button.BorderBrush = new SolidColorBrush(active ? Red : Brown);
        button.Foreground = new SolidColorBrush(active ? Red : Body);
        if (active) button.Opacity = 1;
        else button.ClearValue(UIElement.OpacityProperty);
    }

    // ===== 存档注记与防抖 =====

    /// <summary>页眉右侧盖「已存档 HH:mm」注记（可覆盖文案），突出显示后渐隐；停留时间为原口径的两倍。</summary>
    private void ShowSaved(DocSheet? doc, string? text = null)
    {
        if (doc is null) return;
        doc.SavedNote.Text = text ?? $"已存档 {DateTime.Now:HH:mm}";
        doc.SavedNote.BeginAnimation(OpacityProperty, null);
        doc.SavedNote.Opacity = 1;
        if (MainWindow.AnimationsEnabled)
        {
            var anim = new DoubleAnimation(0, PaperMotion.Scale(TimeSpan.FromMilliseconds(2800)))
            {
                BeginTime = PaperMotion.Scale(TimeSpan.FromMilliseconds(2200)),
            };
            doc.SavedNote.BeginAnimation(OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5000) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                doc.SavedNote.Opacity = 0;
            };
            t.Start();
        }
    }

    private void ScheduleSave(Action save)
    {
        _pendingSave = save;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>立即落盘未保存的防抖编辑（换位 / 收卷前调用）。</summary>
    private void FlushSave()
    {
        if (!_saveTimer.IsEnabled) return;
        _saveTimer.Stop();
        RunPendingSave();
    }

    private void RunPendingSave()
    {
        var save = _pendingSave;
        _pendingSave = null;
        save?.Invoke();
    }

    private void Suppress(Action action)
    {
        _suppress++;
        try { action(); }
        finally { _suppress--; }
    }

    // ===== 动画助手（与 MainWindow.Choreograph 同策略：目标未变不重启动画时钟；开关关闭直接落位） =====

    private void Choreograph(DependencyObject target, DependencyProperty prop, double to, bool animate,
        TimeSpan dur, TimeSpan delay)
    {
        if (!animate || !MainWindow.AnimationsEnabled)
        {
            _animTargets.Remove((target, prop));
            (target as IAnimatable)?.BeginAnimation(prop, null);
            target.SetValue(prop, to);
            return;
        }

        // 目标值未变时不重启动画：换位/窗口事件会重复跑布局，重启时钟会让无关资料抖一下
        if (_animTargets.TryGetValue((target, prop), out var last) && Math.Abs(last - to) < .001) return;
        _animTargets[(target, prop)] = to;

        Animate(target, prop, to, dur.TotalMilliseconds, delay, CubicBezierEase.Paper);
    }

    private static void Animate(DependencyObject target, DependencyProperty prop, double to, double durMs,
        TimeSpan delay, EasingFunctionBase ease)
    {
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(durMs))
        {
            EasingFunction = ease,
            BeginTime = delay,
            FillBehavior = FillBehavior.HoldEnd,
        };
        (target as IAnimatable)?.BeginAnimation(prop, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private static void AnimateOpacity(DependencyObject target, double to, DoubleAnimation? animation = null)
    {
        animation ??= new DoubleAnimation();
        animation.To = to;
        animation.Duration = PaperMotion.CurrentDuration;
        animation.EasingFunction = CubicBezierEase.Paper;
        animation.FillBehavior = FillBehavior.HoldEnd;
        (target as IAnimatable)?.BeginAnimation(OpacityProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    // ===== 资料纸张本体 =====

    private sealed class DocSheet : Border
    {
        public readonly SettingsCategory Category;
        public readonly TranslateTransform Trans = new();
        public readonly RotateTransform Rot = new();
        public readonly TextBlock ChipText = new()
        {
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF7, 0xE0)),
        };
        public readonly TextBlock MetaText = new()
        {
            Tag = "settings-archive-meta",
            FontFamily = Mono(),
            FontSize = 9.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x4F, 0x35)),
        };
        public readonly TextBlock TitleText = new()
        {
            FontFamily = Readable(),
            Foreground = new SolidColorBrush(Ink),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        public readonly TextBlock SavedNote = new()
        {
            FontFamily = Serif(),
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB3, 0x35, 0x2C)),
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFD, 0xF6)),
            Padding = new Thickness(8, 3, 8, 3),
            Opacity = 0,
        };
        public readonly TextBlock HintText = new()
        {
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Muted),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        public readonly ContentControl BodyHost = new();
        public readonly Border SwapCatcher = new();
        public readonly ScaleTransform Scale = new(1, 1);
        public readonly TextBlock PreviewTitle = new()
        {
            FontFamily = Readable(),
            Foreground = new SolidColorBrush(Ink),
        };
        public readonly TextBlock PreviewChipText = new()
        {
            FontFamily = Serif(),
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF7, 0xE0)),
        };
        public Border PreviewChip = null!;
        public StackPanel PreviewSkeleton = null!;
        public Border Chip = null!;
        public FrameworkElement FrameDecoration = null!;
        public FrameworkElement PunchBand = null!;
        public FrameworkElement ArchiveTab = null!;
        public FrameworkElement Paperclip = null!;
        public Border Stamp = null!;
        public StackPanel RulePanel = null!;
        public Grid HeaderRow = null!;
        public readonly StackPanel HeaderActions = new();
        public double BodyW = 520;  // 正文可用宽（纸张宽 - 左右内边距），分页装箱用
        public double BodyH = 420;  // 正文可用高（纸张高 - 内边距 - 页眉实测高 - 快捷键页脚预留）
        public int BodyPage;        // 分页正文当前页（缩放重排时保留，换到别的资料才归零）
        public bool IsFront;
        public int Index;
        public SettingsDocumentsOverlay? Host;
        // 当前布局目标（开合动画据此从设置按钮起飞/收回）
        public double SlotRot;
        public double SlotScale = 1;
        public double SlotOpacity = 1;

        public DocSheet(SettingsCategory category) => Category = category;
    }

    // ===== 静态资源 =====

    private static readonly Style SettingsButtonStyle = CreateSettingsButtonStyle();

    private static Style CreateSettingsButtonStyle()
    {
        var template = new ControlTemplate(typeof(Button));
        var chrome = new FrameworkElementFactory(typeof(Border));
        chrome.Name = "Chrome";
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        chrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        chrome.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        chrome.AppendChild(presenter);
        template.VisualTree = chrome;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x33, 0xD9, 0xA4, 0x41)), "Chrome"));
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0xD9, 0xA4, 0x41)), "Chrome"));
        hover.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Ink)));
        template.Triggers.Add(hover);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x55, 0xD9, 0xA4, 0x41)), "Chrome"));
        template.Triggers.Add(pressed);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .5d));
        template.Triggers.Add(disabled);

        return new Style(typeof(Button))
        {
            Setters =
            {
                new Setter(Control.TemplateProperty, template),
                new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFD, 0xF6))),
                new Setter(Control.BorderBrushProperty, new SolidColorBrush(Brown)),
                new Setter(Control.BorderThicknessProperty, new Thickness(1.5)),
                new Setter(Control.ForegroundProperty, new SolidColorBrush(Body)),
                new Setter(Control.FontFamilyProperty, new FontFamily("Noto Serif SC, Songti SC, STSong, SimSun")),
                new Setter(Control.FontSizeProperty, 12d),
                new Setter(Control.FontWeightProperty, FontWeights.Normal),
                new Setter(Control.PaddingProperty, new Thickness(12, 4, 12, 4)),
                new Setter(Control.MinHeightProperty, 28d),
                new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(FrameworkElement.CursorProperty, Cursors.Hand),
                new Setter(UIElement.SnapsToDevicePixelsProperty, true),
            },
        };
    }

    private static Color Ink => Color.FromRgb(0x2E, 0x26, 0x17);
    private static Color Body => Color.FromRgb(0x5D, 0x4C, 0x38);
    private static Color Muted => Color.FromRgb(0x8A, 0x7A, 0x5C);
    private static Color Brown => Color.FromRgb(0x6F, 0x62, 0x47);
    private static Color Brass => Color.FromRgb(0xC9, 0xA2, 0x27);
    private static Color Red => Color.FromRgb(0xB3, 0x35, 0x2C);

    private static Border CreatePaperclip()
    {
        var clip = new Grid
        {
            Tag = "settings-paperclip",
            Width = 26,
            Height = 44,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -12, 18, 0),
            IsHitTestVisible = false,
            RenderTransform = new RotateTransform(12),
            RenderTransformOrigin = new Point(.5, .5),
        };
        clip.Children.Add(new Border
        {
            Width = 13,
            Height = 36,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x7E, 0x79, 0x6D)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(7),
        });
        clip.Children.Add(new Border
        {
            Width = 7,
            Height = 26,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xC5, 0xB8)),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(4),
        });
        return new Border
        {
            Width = 26,
            Height = 44,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -12, 18, 0),
            IsHitTestVisible = false,
            Child = clip,
        };
    }

    private static Border CreateArchiveStamp()
    {
        return new Border
        {
            Tag = "settings-archive-stamp",
            Width = 92,
            Height = 92,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 20, 16),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0xB3, 0x35, 0x2C)),
            BorderThickness = new Thickness(3),
            CornerRadius = new CornerRadius(46),
            IsHitTestVisible = false,
            RenderTransform = new RotateTransform(-14),
            RenderTransformOrigin = new Point(.5, .5),
            Child = new TextBlock
            {
                Text = "easyTodo\n资料\n专用章",
                FontFamily = Serif(),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(0x38, 0xB3, 0x35, 0x2C)),
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    /// <summary>键位索引行中间的虚线引导（点状铺满，不用 Line 是为了避免横向拉伸把线宽一起放大）。</summary>
    private static readonly Brush LeaderDots = LeaderDotsBrush();

    private static Brush LeaderDotsBrush()
    {
        var brush = new DrawingBrush(new GeometryDrawing(
            new SolidColorBrush(Color.FromArgb(0x80, 0x8A, 0x6A, 0x3F)),
            null,
            new EllipseGeometry(new Point(1, 1), 1, 1)))
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 7, 3),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Center,
        };
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush KraftBrush(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
        => new()
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0.15, 1),
            GradientStops =
            {
                new GradientStop(Color.FromRgb(r1, g1, b1), 0),
                new GradientStop(Color.FromRgb(r2, g2, b2), 1),
            },
        };

    private static T? TryRes<T>(string key) where T : class => Application.Current?.TryFindResource(key) as T;

    private static FontFamily Readable() => TryRes<FontFamily>("ReadableFont") ?? new FontFamily("Microsoft YaHei UI");

    private static FontFamily Serif() => TryRes<FontFamily>("SerifFont") ?? new FontFamily("SimSun");

    private static FontFamily Mono() => new("Cascadia Mono, Consolas, Courier New");
}
