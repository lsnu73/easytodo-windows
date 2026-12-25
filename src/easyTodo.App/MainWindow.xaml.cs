using System.Diagnostics;
using Path = System.Windows.Shapes.Path;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using TaskStatus = easyTodo.Core.Models.TaskStatus;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.Core.Models;
using easyTodo.App.Views;
using easyTodo.Core.Sync;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;

namespace easyTodo.App;

/// <summary>
/// 纸堆主窗（交互模型一比一复刻）：桌面 + 七张纸（纸堆/中央两态）+ 详情纸 + 铜牌/提示/撤销纸条。
/// 布局引擎 = 交互模型 layout() 的 WPF 移植（SLOTS 槽位 + 中央位移 + 详情联动 + 600ms 过渡）。
/// </summary>
public partial class MainWindow : Window
{
    private readonly TaskListViewModel _vm;
    private readonly CanvasViewModel _canvas;
    private Guid? _lastDeletedId;
    private IReadOnlyList<Guid>? _lastDeletedIds; // 非空 = 连同后置删除，撤销按整批恢复
    private bool _snackShown;
    private readonly Random _rng = new();

    private static readonly (double X, double Y, double Rot, double Scale)[] Slots =
    [
        (.40, .06, 13, .60),
        (.34, -.30, 10, .57),
        (-.40, .10, -7, .62),
        (-.36, -.20, -14, .60),
        (-.34, .68, 7, .58),
        (.34, .68, -11, .59),
        (0, -.27, 4, .52),
    ];

    // mob（W < 760）槽位
    private static readonly (double X, double Y, double Rot, double Scale)[] MSlots =
    [
        (-.40, .52, -8, .34),
        (0, -.34, 5, .34),
        (.32, -.32, 10, .34),
        (-.32, -.32, -12, .34),
        (-.13, .53, 6, .34),
        (.14, .52, -6, .34),
        (.40, .53, 9, .34),
    ];

    private readonly Dictionary<SheetView, (RotateTransform Rot, ScaleTransform Scale)> _sheetTransforms = new();
    private (RotateTransform Rot, ScaleTransform Scale) _detailTransform;
    private (RotateTransform Rot, ScaleTransform Scale) _nodeTransform;
    private (RotateTransform Rot, ScaleTransform Scale) _chainTransform;
    private (RotateTransform Rot, ScaleTransform Scale) _dayTransform;
    private readonly SettingsDocumentsOverlay _settingsDocs;          // 设置资料卷（设置隐喻 2026-11-23 重构，取代档案袋）
    // 设置摊开时背景桌面场景整体模糊；开卷时截成静态底图，避免设置页动画期间反复模糊整棵背景
    private readonly BlurEffect _deskSceneBlur = new() { Radius = 8, RenderingBias = RenderingBias.Performance };
    private Image? _deskBlurSnapshot;
    private bool _deskBlurLive;
    private readonly Services.HotkeyService _hotkeys;                 // 可自定义快捷键（含 Ctrl+Alt+A 全局显隐）
    private readonly Services.PageNavigationService _pageNavigation; // 数字键直达当前层页面
    private readonly Services.NotificationService _notifications;
    private readonly NotificationCenter _notificationCenter;
    private readonly NotificationLetterWindow _notificationLetterWindow;
    private readonly Popup _notificationCenterPopup;
    private readonly Popup _notificationToastPopup;
    private readonly Queue<AppNotification> _notificationToastQueue = new();
    private readonly DispatcherTimer _notificationToastTimer;
    private NotificationEnvelope? _currentNotificationToast;
    private List<Guid> _searchTaskIds = [];                           // 搜索结果（待办模式）并行 id 列表
    private List<string> _searchCatKeys = [];                         // 搜索结果（档案袋模式）并行分类 Key 列表
    private bool _searchCompletedOpen;                                // 搜索默认只列未完成，点底部提示行才把已完成一并列出
    private readonly List<Guid> _recentPlacedIds = [];                 // 最近手动放置过的任务（放置面板置顶），会话级
    private const int RecentPlacedLimit = 5;
    private bool _chainCanvasFront;
    private Guid? _chainRootId;
    private bool _canvasExpanded;
    private bool _canvasFolding;
    private bool _chainExpanded;
    private bool _chainFolding;
    private bool _pendingCanvasToggle;
    private bool _pendingChainToggle;
    private Button? _canvasExpandBtn;

    /// <summary>全局 UI 动画档位；关闭时统一入口直接落位，完全档使用标准时长。</summary>
    private static AnimationSpeed _animationMode = AnimationSpeed.Full;

    /// <summary>主窗内容整体缩放倍数（按窗口尺寸相对 1280×720 设计基准计算），供弹层独立 HWND 同步使用。</summary>
    public static double CurrentUiScale { get; private set; } = 1;
    private readonly ScaleTransform _uiScaleTransform = new(1, 1);
    private readonly ScaleTransform _notificationScaleTransform = new(1, 1);
    private readonly ScaleTransform _toastScaleTransform = new(1, 1);

    public static AnimationSpeed AnimationMode
    {
        get => _animationMode;
        set
        {
            _animationMode = value;
            PaperMotion.Speed = value;
        }
    }

    public static bool AnimationsEnabled
    {
        get => AnimationMode != AnimationSpeed.Off;
        set => AnimationMode = value ? AnimationSpeed.Full : AnimationSpeed.Off;
    }

    /// <summary>自绘标题栏高度，与 MainWindow.xaml 中 WindowChrome.CaptionHeight / TitleBar.Height 保持一致。</summary>
    private const double TitleBarHeight = 38;
    private const double TitleBarMaximizedHeight = 44;
    private const double TitleBarMaximizedTopInset = 6;

    /// <summary>收起画布（折叠）动画时长与待办纸切换共用标准时长。收尾延时恒为 FoldSettleMs = 时长 + 30ms 余量。</summary>
    private static int FoldDurMs => (int)PaperMotion.CurrentDuration.TotalMilliseconds;

    private static int FoldSettleMs => FoldDurMs + 30;

    private readonly Dictionary<(DependencyObject Target, DependencyProperty Prop), double> _animTargets = new();
    private readonly Dictionary<UIElement, long> _cacheEpoch = new();
    private bool _resizeLayoutQueued;
    private bool _suppressNotificationDeactivate;
    private DispatcherTimer? _notificationDeactivateTimer;

    /// <summary>动画期间给纸面挂 BitmapCache：WPF 对旋转/缩放默认逐帧重新栅格化整张纸矢量内容（噪点纹理、波浪轮廓、
    /// 烘焙阴影、列表行），快速换纸时动画永不停歇 → MILCore 合成线程满负荷（CPU%低但风扇狂转）。
    /// 挂上缓存后纸面只栅格化一次成 GPU 纹理，变换由 GPU 做，且每帧不再产生临时位图分配（内存峰值同步下降）。
    /// 缓存只在动画期间存在：动画结束（或被下一次动画顶替）即移除——静止时保持矢量清晰，
    /// 画布卡片拖拽/光标闪烁等频繁内容变化也不付出「整纸重栅格化」的代价。
    /// epoch 计数防止上一场动画的定时器把正在进行的动画缓存提前摘掉。</summary>
    private void CacheDuringAnimation(UIElement el, TimeSpan dur)
    {
        var epoch = (_cacheEpoch.TryGetValue(el, out var prev) ? prev : 0) + 1;
        _cacheEpoch[el] = epoch;
        if (el.CacheMode is not BitmapCache) el.CacheMode = new BitmapCache();

        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = dur + TimeSpan.FromMilliseconds(80) };
        void OnDone(object? sender, EventArgs e)
        {
            timer.Stop();
            timer.Tick -= OnDone;
            if (_cacheEpoch.TryGetValue(el, out var cur) && cur == epoch)
            {
                el.CacheMode = null;
                _cacheEpoch.Remove(el);
            }
        }
        timer.Tick += OnDone;
        timer.Start();
    }
    private readonly Services.SettingsStore _settings;
    private readonly TimeProvider _clock;
    private readonly Core.Scheduling.HolidayCalendar _holidays;

    public MainWindow(TaskListViewModel vm, CanvasViewModel canvas, Services.SettingsStore settings,
        Services.NotificationService notifications, TimeProvider? clock = null,
        Core.Scheduling.HolidayCalendar? holidays = null)
    {
        InitializeComponent();
        var minSize = Infrastructure.WindowMinSizePolicy.Compute(
            SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
        MinWidth = minSize.Width;
        MinHeight = minSize.Height;
        RootGrid.LayoutTransform = _uiScaleTransform;
        SyncIcon.RenderTransformOrigin = new Point(.5, .5);
        SyncIcon.RenderTransform = _syncIconRotate;
        _vm = vm;
        _canvas = canvas;
        _settings = settings;
        _notifications = notifications;
        _clock = clock ?? TimeProvider.System;
        DetailPaper.Clock = NodePaper.Clock = _clock;
        _holidays = holidays ?? Core.Scheduling.HolidayCalendar.Builtin; // 官方节假日（API 拉取/内置兜底），台历假/班角标用（任务6/7）
        TaskComposer.Clock = _clock;
        TaskComposer.AddRequested += async draft => await AddFromComposerAsync(draft);
        TaskComposer.AiRequested += async draft => await AddViaAiAsync(draft);
        TaskComposer.Closed += (_, _) => RootGrid.Focus();
        InitDesk();
        InitTransforms();

        _vm.LayoutInvalidated += () => ApplyLayout();
        _vm.ListRefreshed += OnListRefreshed;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TaskListViewModel.SnackText) or nameof(TaskListViewModel.SnackVisible))
                UpdateSnack();
            else if (e.PropertyName is nameof(TaskListViewModel.SyncBusy) or nameof(TaskListViewModel.SyncText))
                ApplySyncState();
            else if (e.PropertyName is nameof(TaskListViewModel.Detail))
                SyncDetailSheets();
            else if (e.PropertyName is nameof(TaskListViewModel.DayDate))
                SyncDaySheet();
        };
        DayPaper.CloseRequested += () =>
        {
            _vm.CloseDetail(); // ✕ 当日纸 = 焦点回日历，其右侧详情连带收回（R4）
            _vm.CloseDay();
        };
        DayPaper.LeftRequested += () =>
        {
            _vm.CloseDetail();
            _vm.CloseDay();
        };
        // R4 级联关闭：点击当日纸（空白处，任务行自身处理点击）→ 焦点在当日纸，其右侧的任务详情纸收回。
        // 用隧道事件：纸身 ScrollViewer 会吞掉冒泡的 MouseLeftButtonDown，只有头部能冒泡上来（2026-11-19 断点实测）。
        DayPaper.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!_vm.DetailOpen) return;
            if (ClickRoutesItself(e.OriginalSource as DependencyObject, DayPaper)) return;
            _vm.CloseDetail();
            RefreshAllSheets();
        };
        // R4：中央纸点击 = 焦点在中央纸，其右侧（时间线背纸/任务详情/当日纸按层级）全部收回；
        // 交互子元素（任务行/日历格/完成圆/画布卡片/按钮/输入框）按来源跳过，各自路由。
        foreach (var view in ViewOrder)
        {
            if (SheetFor(view) is not { } sv) continue;
            sv.PreviewMouseLeftButtonDown += (sender, e) =>
            {
                if (sender is not SheetView sheet || !sheet.IsCenter) return;
                if (ClickRoutesItself(e.OriginalSource as DependencyObject, sheet)) return;
                if (!_vm.DetailOpen && _vm.DayDate is null) return;
                _vm.CloseDetail();
                _vm.CloseDay();
            };
        }
        DetailPaper.DetailRequested += OnDetailAction;
        NodePaper.DetailRequested += OnDetailAction;
        DetailPaper.MouseLeftButtonDown += OnBackPaperEdgeClick;
        ChainCanvasPaper.MouseLeftButtonDown += OnBackPaperEdgeClick;
        // R4：焦点在时间线纸/画布背纸（当前在前的一张）→ 其右侧的节点详情纸收回。
        // 隧道事件先于纸身 ScrollViewer 吞事件；交互子元素（节点/步骤/卡片/按钮）按来源跳过；
        // 背纸露边点击跳过，交给 OnBackPaperEdgeClick 交换前后。
        DetailPaper.PreviewMouseLeftButtonDown += OnChainPaperFocusClick;
        ChainCanvasPaper.PreviewMouseLeftButtonDown += OnChainPaperFocusClick;
        ChainCanvasPaper.SwitchRequested += SwapChainSheets;
        ChainCanvasPaper.ExpandRequested += ToggleChainExpand;
        ChainCanvasPaper.PlaceRequested += ShowChainPlacePicker;
        ChainCanvasPaper.LeftRequested += () => _vm.CloseDetail();
        ChainCanvasPaper.CloseRequested += () =>
        {
            _vm.CloseDetail();
        };
        ChainCanvasPaper.NodeClicked += id =>
        {
            if (RootDetail(_vm.Detail) is { } root && root.ShowTimeline)
            {
                if (_chainExpanded) ToggleChainExpand();
                _vm.OpenNodeDetail(root, id);
            }
        };
        ChainCanvasPaper.ConnectRequested += async (from, to) =>
        {
            var ok = await _canvas.ConnectAsync(from, to);
            if (!ok && !string.IsNullOrEmpty(_canvas.LastError))
                ShowSnackLocal("连线无效：" + _canvas.LastError); // 用户主动取消（时间顺序冲突选了取消连线）不算无效
        };
        ChainCanvasPaper.DisconnectRequested += async (from, to, kind) =>
        {
            await _canvas.DisconnectAsync(from, to, kind);
        };
        _vm.ViewSwitched += (_, _) =>
        {
            _canvasExpanded = false;
            _canvasFolding = false;
            _pendingCanvasToggle = false;
            ReleaseFoldGhost(SheetCanvas);
            UpdateExpandedChrome();
            HideDetailSilently();
        };

        // ===== 设置资料卷（2026-11-23 重构：资料=纸张模型大小卷宗直接摊桌、内联编辑，档案袋退场）+ 标题栏搜索框 + 记下越界小纸条 =====
        var settingsVm = App.Services.GetRequiredService<ViewModels.SettingsViewModel>();
        settingsVm.Notify += m => _vm.ShowSnackManual(m); // 显式操作（轮换主密钥等）的轻提示；资料卷内联防抖存档走静默重载
        App.Services.GetRequiredService<Ai.AiTaskGenerator>().Notify += message =>
        {
            _vm.ShowSnackManual(message);
            _notifications.Publish(
                NotificationKind.AiConfiguration,
                "AI 拆解未能完成",
                message,
                action: new NotificationAction("打开模型设置", NotificationActionKind.OpenAiSettings));
        };
        _hotkeys = App.Services.GetRequiredService<Services.HotkeyService>();
        _pageNavigation = App.Services.GetRequiredService<Services.PageNavigationService>();
        // 系统级热键（默认 Ctrl+Alt+A）：主窗可见时收进托盘，隐藏或最小化时恢复
        _hotkeys.GlobalRaised += id =>
        {
            if (id == "app.show") (App.Current as App)?.ToggleMainWindow();
        };
        _settingsDocs = new SettingsDocumentsOverlay(settingsVm, _hotkeys, _pageNavigation,
            App.Services.GetService<Infrastructure.Sync.SyncUiService>());
        _deskSceneBlur.Freeze();
        Panel.SetZIndex(_settingsDocs, 62); // 压过画布展开态(60)，低于标题栏(70)与撤销纸条(90)
        RootGrid.Children.Add(_settingsDocs);
        _settingsDocs.Opened += OnSettingsOpened;   // 搜索框常驻标题栏（不再移宿）：设置打开时切换为搜设置条目
        _settingsDocs.Closed += OnSettingsClosed;
        _vm.TaskAddedOutOfRange += FlyStripToSheet;
        TitleSearch.QueryChanged += OnSearchQueryChanged;
        TitleSearch.ResultActivated += OnSearchResultActivated;
        // 搜索弹层是独立 HWND（StaysOpen=True）：主窗一失焦立即收起，不再浮在别的软件之上（用户口径 2026-11-21）
        Deactivated += (_, _) =>
        {
            TitleSearch.CloseResults();
            if (!_suppressNotificationDeactivate && _notificationLetterWindow?.IsVisible != true) CloseNotificationCenter();
            DismissNotificationToast();
        };
        Application.Current.Deactivated += OnApplicationDeactivated;

        _notificationCenter = new NotificationCenter();
        _notificationLetterWindow = new NotificationLetterWindow(this);
        _notificationCenter.CloseRequested += CloseNotificationCenter;
        _notificationCenter.NotificationActionRequested += async notification =>
            await ExecuteNotificationAction(notification, NotificationActionOrigin.Center);
        _notificationCenter.NotificationAdditionalActionRequested += async (notification, action) =>
            await ExecuteNotificationAdditionalAction(notification, action);
        _notificationCenter.NotificationReadRequested += notification => _notifications.MarkRead(notification.Id);
        _notificationCenter.NotificationLetterRequested += (notification, sequence, bounds) =>
        {
            SuppressNotificationDeactivate();
            var scale = CurrentUiScale;
            var origin = _notificationCenter.PointToScreen(new Point(0, 0));
            var popupWidth = (_notificationCenter.ActualWidth > 0 ? _notificationCenter.ActualWidth : _notificationCenter.Width) * scale;
            var popupHeight = (_notificationCenter.ActualHeight > 0 ? _notificationCenter.ActualHeight : _notificationCenter.Height) * scale;
            var work = SystemParameters.WorkArea;
            var letterWidth = Math.Min(560, work.Width - 32) + 24;
            var desiredLeft = Math.Max(work.Left + 8, work.Right - 8 - letterWidth - 8 - popupWidth);
            var shift = desiredLeft - origin.X;
            if (shift < 0)
            {
                var buttonOrigin = NotificationButton.TranslatePoint(new Point(0, 0), RootGrid);
                _notificationCenterPopup!.HorizontalOffset += shift;
                _notificationCenter.UpdateLayout();
                origin = _notificationCenter.PointToScreen(new Point(0, 0));
                bounds = new Rect(bounds.X + shift, bounds.Y, bounds.Width, bounds.Height);
            }
            var hostBounds = new Rect(origin.X, origin.Y, popupWidth, popupHeight);
            _notificationLetterWindow.Open(notification, sequence, bounds, hostBounds);
        };
        _notificationLetterWindow.PrimaryActionRequested += async notification =>
            await ExecuteNotificationAction(notification, NotificationActionOrigin.Letter);
        _notificationLetterWindow.AdditionalActionRequested += async (notification, action) =>
            await ExecuteNotificationAdditionalAction(notification, action);
        _notificationLetterWindow.AppDeactivated += CloseNotificationCenter;
        _notificationLetterWindow.LetterClosed += () =>
        {
            SuppressNotificationDeactivate();
            _notificationCenter.LetterClosed();
        };
        _notificationCenter.MarkAllReadRequested += () =>
        {
            _notifications.MarkAllRead();
            RefreshNotificationCenter();
        };
        _notificationCenter.DeleteAllRequested += () =>
        {
            _notificationLetterWindow.HideInstant();
            _notifications.DeleteAll();
            RefreshNotificationCenter();
        };
        _notificationCenterPopup = new Popup
        {
            Child = _notificationCenter,
            PlacementTarget = NotificationButton,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 6,
            StaysOpen = true,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            IsOpen = false,
        };
        _notificationToastPopup = new Popup
        {
            PlacementTarget = NotificationButton,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 6,
            StaysOpen = true,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            IsOpen = false,
        };
        // 通知弹窗“点非弹窗区域一律关闭”：类级隧道覆盖主窗、Popup（PopupRoot 是独立可视树根，并非 Window）
        // 与信纸窗口。注册在 FrameworkElement 上，仅处理路由根元素以避免逐元素重复。
        EventManager.RegisterClassHandler(typeof(FrameworkElement), UIElement.PreviewMouseDownEvent,
            new MouseButtonEventHandler(OnGlobalPreviewMouseDownForNotification), handledEventsToo: true);
        _notificationToastTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(8),
        };
        _notificationToastTimer.Tick += (_, _) => AdvanceNotificationToast();
        _notifications.Published += OnNotificationPublished;
        _notifications.Changed += OnNotificationsChanged;
        _notifications.PruneExpired();
        UpdateNotificationBadge();
        WeakReferenceMessenger.Default.Register<MainWindow, TasksChangedMessage>(
            this, (_, _) => RemoveStaleTaskReminders());
        RemoveStaleTaskReminders();

        Loaded += (_, _) =>
        {
            ApplyUiScale();
            ApplyLayout(false);
            RefreshAllSheets();
            UpdateTitleBarLayout(); // 首帧算一次标题栏自适应宽度（左侧元素实测宽要等布局）
        };
        SizeChanged += (_, _) =>
        {
            ApplyUiScale();
            CloseNotificationCenter();
            DismissNotificationToast();
            if (_resizeLayoutQueued) return;
            _resizeLayoutQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                _resizeLayoutQueued = false;
                ApplyLayout(animate: false);
                UpdateTitleBarLayout();
            }));
        };
        LocationChanged += (_, _) =>
        {
            CloseNotificationCenter();
            DismissNotificationToast();
        };
        // 收纳/展开改变左组实测宽后重算一次（ActualWidth 在下一布局轮才更新，靠自身的 SizeChanged 追平）
        TitleLeftStack.SizeChanged += (_, _) => UpdateTitleBarLayout();
        RefreshAllSheets();
    }

    /// <summary>托盘常驻：关主窗 = 隐藏（除非应用正在退出）。</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.IsExiting)
        {
            e.Cancel = true;
            CloseNotificationCenter();
            DismissNotificationToast();
            Hide();
            return;
        }
        CloseNotificationCenter();
        DismissNotificationToast();
        base.OnClosing(e);
    }

    /// <summary>全局热键需要一个常驻 HWND（隐藏到托盘时句柄仍在），所以在这里注册。</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hotkeys.Attach(this);
        // 标题栏拖拽空白区与窗框属非客户区命中，WPF 隧道事件不会触发：HWND 钩子让“点非弹窗区域一律关闭”也覆盖这里
        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)
            ?.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (_notificationCenterPopup is { IsOpen: true } && msg is 0x00A1 or 0x00A4) // WM_NCLBUTTONDOWN / WM_NCLBUTTONDBLCLK
                    CloseNotificationCenter();
                return IntPtr.Zero;
            });
    }

    private void InitDesk()
    {
        DeskFineLines.Fill = ArtBrushes.DeskLines;
        DeskPlankSeams.Fill = ArtBrushes.PlankSeams;
        DeskNoise.Fill = ArtBrushes.Noise(0.15);
        Scrap1Lines.Fill = ArtBrushes.ScrapLines;
        if (Scrap2.Child is Rectangle r2) r2.Fill = ArtBrushes.ScrapLines;
        if (Scrap3.Child is Rectangle r3) r3.Fill = ArtBrushes.ScrapLines;
        ApplyAnimButtonVisual();
        SyncChipText.Text = _vm.SyncText;
        // 自绘标题栏：最大化/还原图标随窗口状态刷新（启动即 Maximized，需先把还原图标点亮）
        StateChanged += (_, _) =>
        {
            UpdateMaxButtonVisual();
            UpdateExpandedChrome();
            CloseNotificationCenter();
            DismissNotificationToast();
        };
        UpdateMaxButtonVisual();
        UpdateExpandedChrome();
    }

    private void InitTransforms()
    {
        foreach (var v in ViewOrder)
        {
            var sheet = SheetFor(v);
            if (sheet is null) continue;
            var rot = new RotateTransform();
            var scale = new ScaleTransform(1, 1);
            sheet.RenderTransform = new TransformGroup { Children = { rot, scale } };
            sheet.RenderTransformOrigin = new Point(.5, .5);
            _sheetTransforms[sheet] = (rot, scale);
        }

        var drot = new RotateTransform();
        var dscale = new ScaleTransform(1, 1);
        DetailPaper.RenderTransform = new TransformGroup { Children = { drot, dscale } };
        DetailPaper.RenderTransformOrigin = new Point(.5, .5);
        _detailTransform = (drot, dscale);

        var nrot = new RotateTransform();
        var nscale = new ScaleTransform(1, 1);
        NodePaper.RenderTransform = new TransformGroup { Children = { nrot, nscale } };
        NodePaper.RenderTransformOrigin = new Point(.5, .5);
        _nodeTransform = (nrot, nscale);

        var crot = new RotateTransform();
        var cscale = new ScaleTransform(1, 1);
        ChainCanvasPaper.RenderTransform = new TransformGroup { Children = { crot, cscale } };
        ChainCanvasPaper.RenderTransformOrigin = new Point(.5, .5);
        _chainTransform = (crot, cscale);

        var yrot = new RotateTransform();
        var yscale = new ScaleTransform(1, 1);
        DayPaper.RenderTransform = new TransformGroup { Children = { yrot, yscale } };
        DayPaper.RenderTransformOrigin = new Point(.5, .5);
        _dayTransform = (yrot, yscale);
    }

    private SheetView? SheetFor(SheetViewId id) => id switch
    {
        SheetViewId.Today => SheetToday,
        SheetViewId.Tomorrow => SheetTomorrow,
        SheetViewId.Week => SheetWeek,
        SheetViewId.Calendar => SheetCalendar,
        SheetViewId.Canvas => SheetCanvas,
        SheetViewId.Undated => SheetUndated,
        SheetViewId.Trash => SheetTrash,
        _ => null,
    };

    private static readonly SheetViewId[] ViewOrder =
        [SheetViewId.Today, SheetViewId.Tomorrow, SheetViewId.Week, SheetViewId.Calendar, SheetViewId.Canvas, SheetViewId.Undated, SheetViewId.Trash];

    private static string KeyOf(SheetViewId id) => id switch
    {
        SheetViewId.Today => "today",
        SheetViewId.Tomorrow => "tomorrow",
        SheetViewId.Week => "week",
        SheetViewId.Calendar => "calendar",
        SheetViewId.Canvas => "canvas",
        SheetViewId.Undated => "undated",
        SheetViewId.Trash => "trash",
        _ => "",
    };

    // ===== 布局引擎（HTML layout() 移植 + 设计文档 §1.4） =====
    private void ApplyUiScale()
    {
        var scale = Infrastructure.UiScalePolicy.Compute(ActualWidth, ActualHeight);
        CurrentUiScale = scale;
        if (Math.Abs(_uiScaleTransform.ScaleX - scale) < 0.0001 &&
            Math.Abs(_uiScaleTransform.ScaleY - scale) < 0.0001) return;
        _uiScaleTransform.ScaleX = scale;
        _uiScaleTransform.ScaleY = scale;
        _notificationScaleTransform.ScaleX = scale;
        _notificationScaleTransform.ScaleY = scale;
        _toastScaleTransform.ScaleX = scale;
        _toastScaleTransform.ScaleY = scale;
        TitleSearch.ContentScale = scale;
        UpdateExpandedChrome();
    }

    /// <summary>布局使用的逻辑尺寸：窗口逻辑像素先按全局缩放折算回 1280×720 设计坐标。</summary>
    private double LayoutWidth => ActualWidth / CurrentUiScale;

    private double LayoutHeight => ActualHeight / CurrentUiScale;

    private void RemoveStaleTaskReminders()
    {
        var dispatcher = Application.Current?.Dispatcher;
        void Cleanup() => _notifications.DeleteStaleTaskReminders(_vm.AllTasks());
        if (dispatcher is null || dispatcher.CheckAccess()) Cleanup();
        else dispatcher.BeginInvoke(new Action(Cleanup));
    }

    private void ApplyLayout() => ApplyLayout(true);

    private void ApplyLayout(bool animate)
    {
        var w = LayoutWidth;
        var h = LayoutHeight;
        if (w <= 10 || h <= 10) return;

        var mob = w < 760;
        if (_canvasHint is not null)
            _canvasHint.Visibility = mob ? Visibility.Collapsed : Visibility.Visible;
        var detailOpen = _vm.DetailOpen;
        var dayOpen = _vm.DayOpen;
        var root = RootDetail(_vm.Detail);
        var dual = detailOpen && root is not null && !ReferenceEquals(_vm.Detail, root) && root.ShowTimeline;
        var paperCount = (dayOpen ? 1 : 0) + (detailOpen ? 1 : 0) + (dual ? 1 : 0);
        PositionDecorations(w, h, mob);

        var sheetW = mob ? w * .94 : Math.Min(620, w * .92);
        var sheetH = mob ? h * .78 : Math.Min(640, h * .84);
        var sc = mob ? 1 : Math.Min(1, Math.Min((h - 190) / 521.0, (w - 320) / 620.0));
        if (sc < .1) sc = .1;

        var cScale = paperCount == 0 ? sc : mob ? .86 : paperCount >= 2 ? .90 : .95;
        var cw = sheetW * cScale;
        var ch = sheetH * cScale;
        var slots = mob ? MSlots : Slots;

        for (var i = 0; i < ViewOrder.Length; i++)
        {
            var sheet = SheetFor(ViewOrder[i]);
            if (sheet is null) continue;
            var isCenter = ViewOrder[i] == _vm.CurrentView;
            if (sheet == SheetCanvas && isCenter && (_canvasExpanded || _canvasFolding))
            {
                // 展开态占满窗口；折叠动画进行中不干预位姿
                sheet.IsCenter = true;
                Panel.SetZIndex(sheet, 60);
                if (_canvasExpanded)
                {
                    sheet.Width = w;
                    sheet.Height = h;
                    // 窗口 resize 时 Clip 跟随整纸；展开动画进行中动画值优先于基础值，不受影响
                    if (sheet.Clip is RectangleGeometry rg) rg.Rect = new Rect(0, 0, w, h);
                    sheet.ApplyMob(mob);
                    PlaceSheet(sheet, 0, 0, 0, 1, animate);
                }
                continue;
            }
            sheet.IsCenter = isCenter;
            Panel.SetZIndex(sheet, isCenter ? 30 : 10 + i);
            sheet.Width = sheetW;
            sheet.Height = sheetH;
            if (sheet == SheetCanvas) sheet.Clip = null; // 离开展开语境（切页/复位）不留残 Clip
            sheet.ApplyMob(mob);

            double x, y, r, s;
            if (isCenter)
            {
                if (paperCount == 0)
                    (x, y, r, s) = (0, 0, 0, sc);
                else if (mob)
                    (x, y, r, s) = (-w * .36, h * .01, -1.6, .86);
                else if (paperCount >= 3)
                    (x, y, r, s) = (Math.Max(-w * .40, -(w / 2 - sheetW * .90 / 2 - 4)), h * .01, -2.6, .90);
                else if (paperCount == 2)
                    (x, y, r, s) = (Math.Max(-w * .30, -(w / 2 - sheetW * .90 / 2 - 4)), h * .01, -2.2, .90);
                else
                    (x, y, r, s) = (-w * .17, h * .01, -1.6, .95);
            }
            else
            {
                var sl = slots[i];
                x = sl.X * w;
                y = sl.Y * h;
                r = sl.Rot;
                s = sl.Scale;
                if (sl.Y <= -.15)
                    y = Math.Max(Math.Min(y, -(ch / 2 + 34)), -h / 2 + 30);
                else if (sl.Y >= .4)
                    y = Math.Min(Math.Max(y, ch / 2 + 34), h / 2 - (mob ? 56 : 26));
                else
                    x = x < 0 ? Math.Min(x, -(cw / 2 + 46)) : Math.Max(x, cw / 2 + 46);
            }

            PlaceSheet(sheet, w / 2 + x - sheetW / 2, h / 2 + y - sheetH / 2, r, s, animate);
        }

        // 当日纸 / 详情纸 / 节点详情纸 / 画布背纸（作文式 560×660 基准，任务详情-设计文档 §3）
        var dw = mob ? w * .93 : Math.Min(560, w * .93);
        var dh = mob ? h * .78 : Math.Min(660, h * .84);
        DetailPaper.Width = NodePaper.Width = DayPaper.Width = dw;
        DetailPaper.Height = NodePaper.Height = DayPaper.Height = dh;
        if (_chainExpanded)
        {
            ChainCanvasPaper.Width = w;
            ChainCanvasPaper.Height = h;
            if (ChainCanvasPaper.Clip is RectangleGeometry crg) crg.Rect = new Rect(0, 0, w, h);
        }
        else if (!_chainFolding)
        {
            ChainCanvasPaper.Width = dw;
            ChainCanvasPaper.Height = dh;
            ChainCanvasPaper.Clip = null;
        }
        DetailPaper.ApplyMob(mob);
        NodePaper.ApplyMob(mob);
        DayPaper.ApplyMob(mob);
        ChainCanvasPaper.ApplyMob(mob);
        UpdateLeftTargets(root, dayOpen, detailOpen, dual);

        var closedLeft = w / 2 + .75 * w - dw / 2;
        var closedTop = h / 2 + .1 * h - dh / 2;
        if (paperCount == 0)
        {
            PlaceDetail(DayPaper, _dayTransform, closedLeft, closedTop, 10, 1, false, animate, 36);
            PlaceDetail(DetailPaper, _detailTransform, closedLeft, closedTop, 10, 1, false, animate, 5);
            PlaceDetail(NodePaper, _nodeTransform, closedLeft, closedTop, 10, 1, false, animate, 5);
            PlaceDetail(ChainCanvasPaper, _chainTransform, closedLeft, closedTop, 10, 1, false, animate, 5);
            return;
        }

        var frontTop = h / 2 + .02 * h - dh / 2;
        if (mob)
        {
            // 窄屏放不下级联：最右一张纸独占详情槽位，其余收回
            var mx = w / 2 + .03 * w - dw / 2;
            var my = h / 2 + .02 * h - dh / 2;
            var dayVis = dayOpen && !detailOpen;
            var rootVis = detailOpen && !dual;
            var chainMode = rootVis && root!.ShowTimeline;
            var detailVis = rootVis && !(chainMode && _chainCanvasFront);
            var chainVis = rootVis && chainMode && _chainCanvasFront;
            PlaceDetail(DayPaper, _dayTransform, dayVis ? mx : closedLeft, dayVis ? my : closedTop, dayVis ? 1.1 : 10, 1, dayVis, animate, 36);
            PlaceDetail(DetailPaper, _detailTransform, detailVis ? mx : closedLeft, detailVis ? my : closedTop, detailVis ? 1.1 : 10, 1, detailVis, animate, 40);
            PlaceDetail(NodePaper, _nodeTransform, dual ? mx : closedLeft, dual ? my : closedTop, dual ? 1.1 : 10, 1, dual, animate, 45);
            if (_chainExpanded)
                PlaceDetail(ChainCanvasPaper, _chainTransform, 0, 0, 0, 1, true, animate, 60);
            else if (!_chainFolding)
                PlaceDetail(ChainCanvasPaper, _chainTransform, chainVis ? mx : closedLeft, chainVis ? my : closedTop, chainVis ? 1.1 : 10, 1, chainVis, animate, 40);
            return;
        }

        // 桌面级联：右锚定排槽，每多一张纸整体左移；空间不够时槽距压缩允许部分重叠
        var cascade = paperCount switch
        {
            1 => new[] { (Dx: Math.Min(.235 * w, w / 2 - dw / 2 - 8), Scale: 1d, Rot: 1.1) },
            2 => new[]
            {
                (Dx: -.02 * w, Scale: .95, Rot: -1.2),
                (Dx: Math.Min(.27 * w, w / 2 - dw * .95 / 2 - 8), Scale: .95, Rot: 1.1),
            },
            _ => CascadeThree(w, dw),
        };
        var slot = 0;
        if (dayOpen)
        {
            var (dx, ds, dr) = cascade[slot++];
            PlaceDetail(DayPaper, _dayTransform, w / 2 + dx - dw / 2, frontTop, dr, ds, true, animate, 36);
        }
        else
        {
            PlaceDetail(DayPaper, _dayTransform, closedLeft, closedTop, 10, 1, false, animate, 36);
        }

        if (detailOpen)
        {
            var (dx, frontScale, frontRot) = cascade[slot++];
            var frontLeft = w / 2 + dx - dw / 2;
            var chainMode = root!.ShowTimeline;
            if (chainMode)
            {
                if (_chainExpanded)
                {
                    // 画布背纸展开占满窗口，时间线纸留在详情槽位（被盖住）
                    PlaceDetail(DetailPaper, _detailTransform, frontLeft, frontTop, frontRot, frontScale, true, animate, 40);
                    PlaceDetail(ChainCanvasPaper, _chainTransform, 0, 0, 0, 1, true, animate, 60);
                }
                else if (_chainFolding)
                {
                    PlaceDetail(DetailPaper, _detailTransform, frontLeft, frontTop, frontRot, frontScale, true, animate, 40);
                }
                else
                {
                    // 时间线 ⇄ 画布：前纸占详情槽位，背纸同列上移只露头部条（点露头 = 切换）
                    // headH = 两纸头部条实测高度，同为 61px：DockPanel 上距 10 + 头内边距上 14 + 内容最高 26（✕ 钮）
                    // + 下 9 + 头部底线 2（DetailPaper 链形态恒为 HeadClassic，ChainCanvasSheet 头部同构）；
                    // 再留 ~7px 余量抵消前纸 ±1.2° 旋转导致的顶边斜升（560 宽半幅 ≈ 6px），保证头部条完整可见。
                    const double BackHeadH = 68;
                    UserControl frontPaper = _chainCanvasFront ? ChainCanvasPaper : DetailPaper;
                    UserControl backPaper = _chainCanvasFront ? DetailPaper : ChainCanvasPaper;
                    var frontT = _chainCanvasFront ? _chainTransform : _detailTransform;
                    var backT = _chainCanvasFront ? _detailTransform : _chainTransform;
                    // 下限 8：矮窗口（frontTop < 76）不再上探出窗，宁可头部条下缘被前纸盖住
                    PlaceDetail(backPaper, backT, frontLeft, Math.Max(8, frontTop - BackHeadH), 0, frontScale, true, animate, 38);
                    PlaceDetail(frontPaper, frontT, frontLeft, frontTop, frontRot, frontScale, true, animate, 40);
                }
            }
            else
            {
                PlaceDetail(DetailPaper, _detailTransform, frontLeft, frontTop, frontRot, frontScale, true, animate, 40);
                PlaceDetail(ChainCanvasPaper, _chainTransform, closedLeft, closedTop, 10, 1, false, animate, 5);
            }
        }
        else
        {
            PlaceDetail(DetailPaper, _detailTransform, closedLeft, closedTop, 10, 1, false, animate, 5);
            PlaceDetail(ChainCanvasPaper, _chainTransform, closedLeft, closedTop, 10, 1, false, animate, 5);
        }

        if (dual)
        {
            var (dx, ns, nr) = cascade[slot++];
            PlaceDetail(NodePaper, _nodeTransform, w / 2 + dx - dw / 2, frontTop, nr, ns, true, animate, 45);
        }
        else
        {
            PlaceDetail(NodePaper, _nodeTransform, closedLeft, closedTop, 10, 1, false, animate, 5);
        }
    }

    private void UpdateLeftTargets(DetailViewModel? root, bool dayOpen, bool detailOpen, bool dual)
    {
        var centerTitle = ViewTitleOf(_vm.CurrentView);
        var detailLeft = dayOpen ? "当日待办" : centerTitle;
        var chainMode = detailOpen && root?.ShowTimeline == true;
        var chainFront = chainMode && (_chainCanvasFront || _chainExpanded);

        DayPaper.SetLeftTarget(dayOpen ? centerTitle : null);
        DetailPaper.SetLeftTarget(detailOpen && !chainFront ? detailLeft : null);
        ChainCanvasPaper.SetLeftTarget(chainFront ? detailLeft : null);
        NodePaper.SetLeftTarget(dual ? (chainFront ? "画布" : "时间线") : null);
    }

    /// <summary>四纸态（当日+详情+节点）槽位：不缩纸（任务6）——三纸与两纸档同缩放 .95，空间靠加大重叠获得：
    /// 当日纸（待办列表）↔分步纸一对压到重叠 ≤ 半张渲染宽度；分步纸↔节点详情纸照旧 ≤ .24w 铺开。</summary>
    private static (double Dx, double Scale, double Rot)[] CascadeThree(double w, double dw)
    {
        const double s = .95;
        var rw = dw * s; // 渲染宽度
        var stepTight = Math.Max(rw / 2, Math.Min(.24 * w, rw)); // 重叠度上限 1/2：槽距 ≥ 半张渲染宽
        var stepWide = Math.Min(.24 * w, rw);
        var right = Math.Min(.27 * w, w / 2 - rw / 2 - 8);
        return
        [
            (right - stepTight - stepWide, s, -1.8),
            (right - stepWide, s, -1.2),
            (right, s, 1.1),
        ];
    }

    private void PlaceSheet(SheetView sheet, double left, double top, double rot, double scale, bool animate)
    {
        var (r, s) = _sheetTransforms[sheet];
        var dur = PaperMotion.CurrentDuration;
        if (animate && AnimationsEnabled) CacheDuringAnimation(sheet, dur);
        Choreograph(sheet, Canvas.LeftProperty, left, animate, dur);
        Choreograph(sheet, Canvas.TopProperty, top, animate, dur);
        Choreograph(r, RotateTransform.AngleProperty, rot, animate, dur);
        Choreograph(s, ScaleTransform.ScaleXProperty, scale, animate, dur);
        Choreograph(s, ScaleTransform.ScaleYProperty, scale, animate, dur);
        Choreograph(sheet, UIElement.OpacityProperty, 1, animate, dur);
    }

    /// <summary>切页时详情纸直接隐藏（设计文档 §7.3：无收回动画）。</summary>
    private void HideDetailSilently()
    {
        var w = LayoutWidth;
        var h = LayoutHeight;
        if (w <= 10 || h <= 10) return;
        var mob = w < 760;
        var dw = mob ? w * .93 : Math.Min(560, w * .93);
        var dh = mob ? h * .78 : Math.Min(660, h * .84);
        DetailPaper.Width = NodePaper.Width = ChainCanvasPaper.Width = DayPaper.Width = dw;
        DetailPaper.Height = NodePaper.Height = ChainCanvasPaper.Height = DayPaper.Height = dh;
        var left = w / 2 + .75 * w - dw / 2;
        var top = h / 2 + .1 * h - dh / 2;
        PlaceDetail(DayPaper, _dayTransform, left, top, 10, 1, open: false, animate: false, 36);
        PlaceDetail(DetailPaper, _detailTransform, left, top, 10, 1, open: false, animate: false, 5);
        PlaceDetail(NodePaper, _nodeTransform, left, top, 10, 1, open: false, animate: false, 5);
        PlaceDetail(ChainCanvasPaper, _chainTransform, left, top, 10, 1, open: false, animate: false, 5);
        DetailPaper.DataContext = null;
        NodePaper.DataContext = null;
        _chainCanvasFront = false;
        _chainRootId = null;
        _chainExpanded = false;
        _chainFolding = false;
        _pendingChainToggle = false;
        ReleaseFoldGhost(ChainCanvasPaper);
        UpdateExpandedChrome();
    }

    private void PlaceDetail(UserControl paper, (RotateTransform Rot, ScaleTransform Scale) transform,
        double left, double top, double rot, double scale, bool open, bool animate, int zOpen)
    {
        var (r, s) = transform;
        var dur = PaperMotion.CurrentDuration;
        if (animate && AnimationsEnabled) CacheDuringAnimation(paper, dur);
        Choreograph(paper, Canvas.LeftProperty, left, animate, dur);
        Choreograph(paper, Canvas.TopProperty, top, animate, dur);
        Choreograph(r, RotateTransform.AngleProperty, rot, animate, dur);
        Choreograph(s, ScaleTransform.ScaleXProperty, scale, animate, dur);
        Choreograph(s, ScaleTransform.ScaleYProperty, scale, animate, dur);
        Choreograph(paper, UIElement.OpacityProperty, open ? 1 : 0, animate, dur);

        paper.IsHitTestVisible = open;
        Panel.SetZIndex(paper, open ? zOpen : 5);
        if (!open && paper is DetailSheet ds) ds.TryClosePopups();
    }

    private static DetailViewModel? RootDetail(DetailViewModel? detail)
    {
        var root = detail;
        while (root?.Back is { } back) root = back;
        return root;
    }

    /// <summary>Detail 变化 → 分配两张详情纸：根时间线留在主详情纸，节点详情抽到右侧 NodePaper。</summary>
    private void SyncDetailSheets()
    {
        var d = _vm.Detail;
        var root = RootDetail(d);
        if (root?.TaskId != _chainRootId)
        {
            _chainRootId = root?.TaskId;
            _chainCanvasFront = false;
            _chainExpanded = false;
            _chainFolding = false;
            _pendingChainToggle = false;
            ReleaseFoldGhost(ChainCanvasPaper);
            CloseChainPicker(); // 换根任务/关详情：背纸放置面板一并收掉（SetData 也会清宿主兜底）
            UpdateExpandedChrome();
        }
        var dual = d is not null && root is not null && !ReferenceEquals(d, root) && root.ShowTimeline;
        DetailPaper.DataContext = dual ? root : d;
        NodePaper.DataContext = dual ? d : null;
        if (root is not null && root.ShowTimeline)
            ChainCanvasPaper.SetData(root.TaskId, _vm.AllTasks());
        ApplyLayout();
    }

    /// <summary>DayDate 变化 → 填充/清空当日纸并重排级联。</summary>
    private void SyncDaySheet()
    {
        if (_vm.DayDate is { } day) FillDayPaper(day);
        else DayPaper.Body.Children.Clear();
        ApplyLayout();
    }

    private void FillDayPaper(DateTime day)
    {
        // 当日纸同样按截止时间从早到晚（R2 扩展：日历侧）
        var tasks = _vm.TasksDueOn(day)
            .OrderBy(t => t.DueAt ?? DateTimeOffset.MaxValue)
            .ToList();
        DayPaper.SetHeader(day.Month + " 月 " + day.Day + " 日 · 周" + Wd(new DateTimeOffset(day)),
            tasks.Count + " 项 · 点任务抽详情纸");
        DayPaper.Body.Children.Clear();
        if (tasks.Count == 0)
        {
            DayPaper.Body.Children.Add(new TextBlock
            {
                Text = "这一天没有安排",
                FontFamily = (FontFamily)FindResource("SerifFont"),
                FontSize = 12,
                Foreground = (Brush)FindResource("Ink3Brush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 16, 0, 0),
            });
            return;
        }
        foreach (var t in tasks)
        {
            var itemVm = new TaskItemViewModel(t);
            itemVm.RefreshChips(new DateTimeOffset(day), "local");
            DayPaper.Body.Children.Add(BuildItemRow(itemVm, trash: false));
        }
    }

    /// <summary>时间线 ⇄ 画布交换：列表纸不动，节点详情纸收回，前后纸互换槽位。</summary>
    private void SwapChainSheets()
    {
        if (_vm.Detail is null) return;
        if (_chainExpanded)
        {
            ToggleChainExpand();
            return;
        }
        _vm.CloseNodeDetail();
        _chainCanvasFront = !_chainCanvasFront;
        ApplyLayout();
    }

    /// <summary>点击背纸露出的边 = 与切换按钮同效。</summary>
    private void OnBackPaperEdgeClick(object sender, MouseButtonEventArgs e)
    {
        if (_chainPickerOpen) return; // 放置面板开着：面板内/画板上的点击不做前后交换
        if (RootDetail(_vm.Detail) is not { ShowTimeline: true }) return;
        if (_chainExpanded)
        {
            if (ChainCanvasPaper.IsBoardSource(e.OriginalSource as DependencyObject)) return;
            ToggleChainExpand();
            e.Handled = true;
            return;
        }
        var isBack = _chainCanvasFront
            ? ReferenceEquals(sender, DetailPaper)
            : ReferenceEquals(sender, ChainCanvasPaper);
        if (!isBack) return;
        SwapChainSheets();
        e.Handled = true;
    }

    /// <summary>R4 级联：点击时间线纸/画布背纸纸面 = 焦点在该纸，右侧节点详情纸收回（单纸态无右侧，不动）。</summary>
    private void OnChainPaperFocusClick(object sender, MouseButtonEventArgs e)
    {
        if (_chainExpanded || _chainFolding || _chainPickerOpen) return; // 放置面板开着不参与级联收回
        if (_vm.Detail is not { Back: not null }) return;
        var isBack = _chainCanvasFront
            ? ReferenceEquals(sender, DetailPaper)
            : ReferenceEquals(sender, ChainCanvasPaper);
        if (isBack) return; // 背纸露边点击 = 交换前后，不是聚焦
        if (ClickRoutesItself(e.OriginalSource as DependencyObject, (DependencyObject)sender)) return;
        _vm.CloseNodeDetail();
    }

    /// <summary>点击源是否自带交互路由——这些点击不做级联收回，由控件自身处理。
    /// 任务行/完成圆（Tag=TaskItemViewModel）、日历格（Tag=DateTime）、全局画布卡片（Tag=CanvasCardViewModel）、
    /// 背纸卡片/铜点（Tag=Guid）、背纸连线（Tag=值元组）、时间线节点/分步行（DataContext）、按钮/输入框/滚动条。</summary>
    private bool ClickRoutesItself(DependencyObject? source, DependencyObject paper)
    {
        for (var d = source; d is not null && !ReferenceEquals(d, paper); d = ParentSafely(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase
                or System.Windows.Controls.Primitives.TextBoxBase
                or System.Windows.Controls.Primitives.ScrollBar
                or System.Windows.Controls.ListBoxItem)
                return true;
            if (d is FrameworkElement fe)
            {
                switch (fe.Tag)
                {
                    case TaskItemViewModel:
                    case DateTime:
                    case CanvasCardViewModel:
                    case Guid:
                    case ValueTuple<Guid, Guid>:
                        return true;
                }
                if (fe.DataContext is TimelineNodeViewModel or TaskItemViewModel) return true;
            }
            if (ReferenceEquals(d, _canvasCardLayer) || ReferenceEquals(d, _canvasLinkLayer)) return true;
        }
        return false;
    }

    // ===== 画布展开 / 折叠（真实改尺寸 + Clip 矩形单段平滑动画，缩放恒 1 不压扁文字） =====
    private static string ExpandLabel(bool expanded) => expanded ? "⤡ 收起画布" : "⤢ 展开画布";

    private void ToggleCanvasExpand()
    {
        // 折叠动画收尾中：排队一次切换请求，动画结束自动执行（?23：FoldSettleMs 内按钮不响应）
        if (_canvasFolding)
        {
            _pendingCanvasToggle = true;
            return;
        }
        _pendingCanvasToggle = false;
        if (LayoutWidth <= 10 || LayoutHeight <= 10) return;
        var w = LayoutWidth;
        var h = LayoutHeight;
        var t = _sheetTransforms[SheetCanvas];
        if (!_canvasExpanded)
        {
            _canvasExpanded = true;
            StartUnfold(SheetCanvas, t, w, h);
        }
        else
        {
            _canvasExpanded = false;
            _canvasFolding = true;
            var mob = w < 760;
            var sw = mob ? w * .94 : Math.Min(620, w * .92);
            var sh = mob ? h * .78 : Math.Min(640, h * .84);
            StartFold(SheetCanvas, t, sw, sh);
            _ = FinishCanvasFoldAsync(sw, sh);
        }
        if (_canvasExpandBtn is not null) _canvasExpandBtn.Content = ExpandLabel(_canvasExpanded);
        UpdateExpandedChrome();
    }

    private void ToggleChainExpand()
    {
        if (_chainFolding)
        {
            _pendingChainToggle = true;
            return;
        }
        _pendingChainToggle = false;
        if (LayoutWidth <= 10 || LayoutHeight <= 10) return;
        var w = LayoutWidth;
        var h = LayoutHeight;
        if (!_chainExpanded)
        {
            _chainExpanded = true;
            StartUnfold(ChainCanvasPaper, _chainTransform, w, h);
        }
        else
        {
            _chainExpanded = false;
            _chainFolding = true;
            var mob = w < 760;
            var dw = mob ? w * .93 : Math.Min(560, w * .93);
            var dh = mob ? h * .78 : Math.Min(660, h * .84);
            StartFold(ChainCanvasPaper, _chainTransform, dw, dh);
            _ = FinishChainFoldAsync(dw, dh);
        }
        ChainCanvasPaper.SetExpandState(_chainExpanded);
        UpdateExpandedChrome();
    }

    /// <summary>画布/画布背纸展开占满窗口时，收回标题栏与底部提示，避免浮在画布上层（?23）；撤销纸条保留（撤销操作须始终可见）。
    /// 标题栏收起时同步把顶部 caption 拖拽带（WindowChrome.CaptionHeight）归零：画布/时间线纸的头部工具行就在窗口顶部
    /// 38px 内，若保留 caption 带，该区域的点击会被 WindowChrome 当成拖拽而收不到。</summary>
    private void UpdateExpandedChrome()
    {
        var hide = _canvasExpanded || _chainExpanded;
        if (hide)
        {
            CloseNotificationCenter();
            DismissNotificationToast();
        }
        TitleBar.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;

        // 最大化时窗口客户区会向上偏移，留出安全内边距，避免搜索框上边框被屏幕裁切。
        var maximized = WindowState == WindowState.Maximized;
        TitleBar.Height = maximized ? TitleBarMaximizedHeight : TitleBarHeight;
        TitleBarGrid.Margin = maximized && !hide
            ? new Thickness(14, TitleBarMaximizedTopInset, 0, 0)
            : new Thickness(14, 0, 0, 0);
        // 标题栏内容整体下移安全内边距时，系统按钮反向顶出，保持按钮与标题栏等高
        TitleRightStack.Margin = maximized && !hide
            ? new Thickness(0, -TitleBarMaximizedTopInset, 0, 0)
            : new Thickness(0);

        var chrome = WindowChrome.GetWindowChrome(this);
        if (chrome is not null) chrome.CaptionHeight = hide ? 0 : TitleBar.Height * CurrentUiScale;
        if (IsLoaded) UpdateTitleBarLayout();
    }

    /// <summary>展开：纸面立即改窗口大小，Clip 矩形从旧视觉尺寸平滑敞开到整纸（缩放恒 1，文字全程不压扁）。</summary>
    private void StartUnfold(FrameworkElement paper, (RotateTransform Rot, ScaleTransform Scale) t, double w, double h)
    {
        var (r, s) = t;
        FreezeTransform(paper, r, s);
        var oldW = paper.Width;
        var oldH = paper.Height;
        var visW = oldW * s.ScaleX;
        var visH = oldH * s.ScaleY;
        var cx = Canvas.GetLeft(paper) + oldW / 2;
        var cy = Canvas.GetTop(paper) + oldH / 2;
        paper.Width = w;
        paper.Height = h;
        s.ScaleX = 1;
        s.ScaleY = 1;
        Canvas.SetLeft(paper, cx - w / 2);
        Canvas.SetTop(paper, cy - h / 2);
        Panel.SetZIndex(paper, 60);
        // 首帧与展开前视觉同大同位：Clip 取旧视觉矩形（中心对齐），再平滑敞开
        var clip = new RectangleGeometry(new Rect((w - visW) / 2, (h - visH) / 2, Math.Max(1, visW), Math.Max(1, visH)));
        paper.Clip = clip;
        if (AnimationsEnabled)
        {
            var dur = PaperMotion.CurrentDuration;
            CacheDuringAnimation(paper, dur);
            clip.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(new Rect(0, 0, w, h), dur)
            {
                EasingFunction = CubicBezierEase.Paper,
                FillBehavior = FillBehavior.HoldEnd,
            });
        }
        else
        {
            // 动画关闭：目标值直接赋给 Clip 矩形，不播动画
            clip.Rect = new Rect(0, 0, w, h);
        }
        var foldDurMs = (int)PaperMotion.CurrentDuration.TotalMilliseconds;
        FoldAnim(r, RotateTransform.AngleProperty, 0, foldDurMs);
        FoldAnim(paper, Canvas.LeftProperty, 0, foldDurMs);
        FoldAnim(paper, Canvas.TopProperty, 0, foldDurMs);
        _animTargets[(s, ScaleTransform.ScaleXProperty)] = 1;
        _animTargets[(s, ScaleTransform.ScaleYProperty)] = 1;
    }

    /// <summary>折叠：截一张展开态纸面快照压在原位，真纸同帧落回基础尺寸（内容重排被快照盖住），
    /// 快照再等比收拢并淡出交给已就位的小纸——纸面里的文字/按钮随窗口一起动，不再是裁切窗口内内容静止、收尾瞬移。</summary>
    private void StartFold(FrameworkElement paper, (RotateTransform Rot, ScaleTransform Scale) t, double restoreW, double restoreH)
    {
        var w = paper.Width;
        var h = paper.Height;
        var ghost = AnimationsEnabled ? CaptureFoldGhost(paper) : null;
        // 同帧铁律：快照上屏与 RestoreFolded（恢复尺寸 + 清 Clip + 缩放归 1）在同一同步块，第一帧与折叠前视觉一致
        RestoreFolded(paper, t, restoreW, restoreH);
        if (ghost is not null) PlayFoldGhost(paper, ghost, w, h, restoreW, restoreH);
    }

    private readonly Dictionary<FrameworkElement, Image> _foldGhosts = new();

    /// <summary>把展开态纸面连同内容渲染成位图，按原位置摆进不可命中的飞行层（FlyLayer 整体压在所有纸之上）。</summary>
    private Image CaptureFoldGhost(FrameworkElement paper)
    {
        ReleaseFoldGhost(paper); // 同纸重入：先撤旧快照，旧动画的 Completed 回调靠身份比对不会再动新快照
        var dpi = VisualTreeHelper.GetDpi(paper);
        var rtb = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(paper.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(paper.ActualHeight * dpi.DpiScaleY)),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(paper);
        var ghost = new Image
        {
            Source = rtb,
            Width = paper.Width,
            Height = paper.Height,
            RenderTransformOrigin = new Point(.5, .5),
        };
        Canvas.SetLeft(ghost, Canvas.GetLeft(paper));
        Canvas.SetTop(ghost, Canvas.GetTop(paper));
        FlyLayer.Children.Add(ghost);
        _foldGhosts[paper] = ghost;
        return ghost;
    }

    /// <summary>幽灵飞回：等比收拢（非等比会压扁文字，见 lore 坑点）+ 尾段淡出。中心不动——RestoreFolded 已把小纸落在同一中心。</summary>
    private void PlayFoldGhost(FrameworkElement paper, Image ghost, double w, double h, double restoreW, double restoreH)
    {
        var k = Math.Min(restoreW / w, restoreH / h);
        var dur = TimeSpan.FromMilliseconds(FoldDurMs);
        var scale = new ScaleTransform(1, 1);
        ghost.RenderTransform = scale;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(k, dur) { EasingFunction = CubicBezierEase.Paper, FillBehavior = FillBehavior.HoldEnd });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(k, dur) { EasingFunction = CubicBezierEase.Paper, FillBehavior = FillBehavior.HoldEnd });
        // 快照保持展开态长宽比，等比收拢落不进基础纸的方正比例，尾段淡出把这点差异交给已经就位的小纸
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(FoldDurMs * .45))
        {
            BeginTime = TimeSpan.FromMilliseconds(FoldDurMs * .55),
            EasingFunction = CubicBezierEase.Paper,
        };
        void OnDone(object? sender, EventArgs e)
        {
            fade.Completed -= OnDone;
            ReleaseFoldGhost(paper, ghost);
        }
        fade.Completed += OnDone;
        ghost.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>撤掉在飞的折叠幽灵（动画收尾，或展开标志被切页/关详情/换根复位时）。</summary>
    private void ReleaseFoldGhost(FrameworkElement paper, Image? ghost = null)
    {
        if (!_foldGhosts.TryGetValue(paper, out var cur)) return;
        if (ghost is not null && !ReferenceEquals(cur, ghost)) return;
        _foldGhosts.Remove(paper);
        cur.BeginAnimation(UIElement.OpacityProperty, null);
        FlyLayer.Children.Remove(cur);
    }

    private void FoldAnim(DependencyObject target, DependencyProperty prop, double to, int durMs)
    {
        if (!AnimationsEnabled)
        {
            // 动画关闭：清掉在播动画后把目标值直接赋给属性，不播动画
            _animTargets.Remove((target, prop));
            (target as IAnimatable)?.BeginAnimation(prop, null);
            target.SetValue(prop, to);
            return;
        }
        _animTargets[(target, prop)] = to;
        (target as IAnimatable)?.BeginAnimation(prop, new DoubleAnimation(to, TimeSpan.FromMilliseconds(durMs))
        {
            EasingFunction = CubicBezierEase.Paper,
            FillBehavior = FillBehavior.HoldEnd,
        });
    }

    private async Task FinishCanvasFoldAsync(double sw, double sh)
    {
        await Task.Delay(FoldSettleMs);
        if (_canvasExpanded || !_canvasFolding) return;
        _canvasFolding = false;
        if (_vm.CurrentView != SheetViewId.Canvas) return;
        RestoreFolded(SheetCanvas, _sheetTransforms[SheetCanvas], sw, sh);
        if (_pendingCanvasToggle)
        {
            _pendingCanvasToggle = false;
            ToggleCanvasExpand();
        }
    }

    private async Task FinishChainFoldAsync(double dw, double dh)
    {
        await Task.Delay(FoldSettleMs);
        if (_chainExpanded || !_chainFolding) return;
        _chainFolding = false;
        if (!_vm.DetailOpen) return;
        RestoreFolded(ChainCanvasPaper, _chainTransform, dw, dh);
        if (_pendingChainToggle)
        {
            _pendingChainToggle = false;
            ToggleChainExpand();
        }
    }

    private void RestoreFolded(FrameworkElement paper, (RotateTransform Rot, ScaleTransform Scale) t, double rw, double rh)
    {
        var (r, s) = t;
        FreezeTransform(paper, r, s);
        var cx = Canvas.GetLeft(paper) + paper.Width / 2;
        var cy = Canvas.GetTop(paper) + paper.Height / 2;
        // 恢复尺寸、清 Clip、缩放归 1 必须同帧：收尾帧视觉尺寸 = 基础尺寸 × 1，与折叠末帧连续
        paper.Width = rw;
        paper.Height = rh;
        paper.Clip = null;
        s.ScaleX = 1;
        s.ScaleY = 1;
        Canvas.SetLeft(paper, cx - rw / 2);
        Canvas.SetTop(paper, cy - rh / 2);
        ApplyLayout(true);
    }

    /// <summary>把动画中的位姿落为基础值并清除动画，避免后续赋值被 HoldEnd 动画吞掉。</summary>
    private void FreezeTransform(FrameworkElement paper, RotateTransform r, ScaleTransform s)
    {
        var left = Canvas.GetLeft(paper);
        var top = Canvas.GetTop(paper);
        var rot = r.Angle;
        var sx = s.ScaleX;
        var sy = s.ScaleY;
        paper.BeginAnimation(Canvas.LeftProperty, null);
        paper.BeginAnimation(Canvas.TopProperty, null);
        r.BeginAnimation(RotateTransform.AngleProperty, null);
        s.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        s.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        if (paper.Clip is RectangleGeometry rg)
        {
            var rect = rg.Rect;
            rg.BeginAnimation(RectangleGeometry.RectProperty, null);
            rg.Rect = rect;
        }
        Canvas.SetLeft(paper, left);
        Canvas.SetTop(paper, top);
        r.Angle = rot;
        s.ScaleX = sx;
        s.ScaleY = sy;
        _animTargets.Remove((paper, Canvas.LeftProperty));
        _animTargets.Remove((paper, Canvas.TopProperty));
        _animTargets.Remove((r, RotateTransform.AngleProperty));
        _animTargets.Remove((s, ScaleTransform.ScaleXProperty));
        _animTargets.Remove((s, ScaleTransform.ScaleYProperty));
    }

    private void Choreograph(DependencyObject target, DependencyProperty prop, double to, bool animate, TimeSpan dur)
    {
        // 首次布局前 Canvas.Left/Top 尚未赋值（NaN），无有效动画起点，直接落位；
        // 全局动画开关关闭（AnimationsEnabled=false）时同样直接落位，不播放动画。
        var current = target.GetValue(prop);
        if (!animate || !AnimationsEnabled || double.IsNaN(to) || (current is double d && double.IsNaN(d)))
        {
            _animTargets.Remove((target, prop));
            (target as IAnimatable)?.BeginAnimation(prop, null);
            if (!double.IsNaN(to)) target.SetValue(prop, to);
            return;
        }

        // 目标值未变时不重启动画：数据刷新会反复触发布局，重启时钟会造成卡顿与抖动。
        if (_animTargets.TryGetValue((target, prop), out var last) && last == to) return;
        _animTargets[(target, prop)] = to;

        (target as IAnimatable)?.BeginAnimation(prop, new DoubleAnimation(to, new Duration(dur))
        {
            EasingFunction = CubicBezierEase.Paper,
            FillBehavior = FillBehavior.HoldEnd,
        });
    }

    private void PositionDecorations(double w, double h, bool mob)
    {
        Canvas.SetLeft(Scrap1, w * .12);
        Canvas.SetTop(Scrap1, h * .06);
        Canvas.SetLeft(Scrap2, w * .91 - 250);
        Canvas.SetTop(Scrap2, h * .92 - 180);
        Scrap2.Visibility = mob ? Visibility.Collapsed : Visibility.Visible;
        Canvas.SetLeft(Scrap3, w * .20);
        Canvas.SetTop(Scrap3, h * .96 - 140);

        Canvas.SetLeft(DecorStain1, w * .07);
        Canvas.SetTop(DecorStain1, h * .64);
        Canvas.SetLeft(DecorStain2, w * .90 - 70);
        Canvas.SetTop(DecorStain2, h * .16);
        DecorStain2.Visibility = mob ? Visibility.Collapsed : Visibility.Visible;

        Canvas.SetLeft(DecorPencil, w * .56);
        Canvas.SetTop(DecorPencil, h * .955 - 11);
        DecorPencil.Visibility = mob ? Visibility.Collapsed : Visibility.Visible;

        Canvas.SetLeft(Clip1, w * .16);
        Canvas.SetTop(Clip1, h * .12);
        Canvas.SetLeft(Clip2, w * .80 - 14);
        Canvas.SetTop(Clip2, h * .86 - 44);

        // 旧铜牌（Plaque）已被全宽自绘标题栏（TitleBar）替代：标题栏为固定 38px 顶条，无需随窄窗调整边距
    }

    // ===== 页身构建（HTML body()/item()/listBody() 移植） =====
    private void OnListRefreshed() => Dispatcher.Invoke(RefreshAllSheets);

    private void RefreshAllSheets()
    {
        _canvas.Refresh();
        if (RootDetail(_vm.Detail) is { ShowTimeline: true } root)
            ChainCanvasPaper.SetData(root.TaskId, _vm.AllTasks());
        if (_vm.DayDate is { } day) FillDayPaper(day);
        UpdateHeaders();
        BuildBodies();
        ApplyLayout();
    }

    private void UpdateHeaders()
    {
        var now = _clock.GetLocalNow();
        var counts = new Dictionary<SheetViewId, int>(_vm.PreviewCounts)
        {
            [SheetViewId.Canvas] = _canvas.Cards.Count,
        };

        for (var i = 0; i < ViewOrder.Length; i++)
        {
            var sheet = SheetFor(ViewOrder[i]);
            if (sheet is null) continue;
            var v = ViewOrder[i];

            (string Num, string Title, string Sub, string Count)? head = null;
            var suffix = "项";
            var greenNum = false;
            switch (v)
            {
                case SheetViewId.Today:
                case SheetViewId.Tomorrow:
                {
                    var d = now.AddDays(v == SheetViewId.Today ? 0 : 1);
                    var weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                    greenNum = !weekend;
                    head = ($"{d.Day}", v == SheetViewId.Today ? "今天" : "明天",
                        $"{d.Month} 月 · 星期{Wd(d)} · {d.Year}", $"{counts.GetValueOrDefault(v)} 项");
                    break;
                }
                case SheetViewId.Week:
                    head = ("7", "近 7 天", "今天起一周", $"{counts.GetValueOrDefault(v)} 项");
                    break;
                case SheetViewId.Calendar:
                    // 任务9：台历红头右上角不显示待办数量，该位置换成 wifi 手动刷新钮（BuildCalendarBody 挂 HeadRightHost）
                    head = ("历", "日历","", "");
                    break;
                case SheetViewId.Canvas:
                    suffix = "张卡片";
                    head = ("布", "画布", "连线定父子", $"{counts.GetValueOrDefault(v)} 张");
                    break;
                case SheetViewId.Undated:
                    head = ("随", "未定时", "没有指定时间的待办", $"{counts.GetValueOrDefault(v)} 项");
                    break;
                case SheetViewId.Trash:
                    head = ("篓", "已删除", "30 天内可恢复", $"{counts.GetValueOrDefault(v)} 项");
                    break;
            }

            sheet.SetCalendarMode(v == SheetViewId.Calendar);
            sheet.SetWhiteboardMode(v == SheetViewId.Canvas);
            sheet.ApplyTone(KeyOf(v));
            sheet.ApplyTexts(counts.GetValueOrDefault(v), suffix, head, greenNum);
        }
    }

    private static string Wd(DateTimeOffset d) => d.DayOfWeek switch
    {
        DayOfWeek.Sunday => "日", DayOfWeek.Monday => "一", DayOfWeek.Tuesday => "二",
        DayOfWeek.Wednesday => "三", DayOfWeek.Thursday => "四", DayOfWeek.Friday => "五",
        _ => "六",
    };

    // 纸面控件树缓存：按 (视图, 数据版本) 复用——切纸只是把已构建的树挂回中央位，零重建（2026-11-19 内存优化）。
    // 数据变化（TasksChangedMessage → DataVersion++）使缓存失效，仅当前视图重建；其它视图切到时按各自版本重建一次。
    private readonly Dictionary<SheetViewId, (object Body, object? Footer, int Version)> _sheetBodyCache = new();

    private void BuildBodies()
    {
        var v = _vm.CurrentView;
        var sheet = SheetFor(v);
        if (sheet is null) return;

        if (_sheetBodyCache.TryGetValue(v, out var cached) && cached.Version == _vm.DataVersion)
        {
            sheet.SetBody(cached.Body, cached.Footer);
            return;
        }

        object body;
        object? footer = null;
        switch (v)
        {
            case SheetViewId.Today:
            case SheetViewId.Tomorrow:
            case SheetViewId.Week:
            case SheetViewId.Undated:
                body = BuildListBody(v);
                break;
            case SheetViewId.Trash:
                body = BuildListBody(v);
                footer = BuildTrashFooter();
                break;
            case SheetViewId.Calendar:
                body = BuildCalendarBody();
                break;
            case SheetViewId.Canvas:
                body = BuildCanvasBody();
                break;
            default:
                return;
        }
        _sheetBodyCache[v] = (body, footer, _vm.DataVersion);
        sheet.SetBody(body, footer);
    }

    /// <summary>已删除纸右下角的清空按钮：点击立即物理清理全部墓碑（复用保留期 0 的清理通道）。</summary>
    private FrameworkElement BuildTrashFooter()
    {
        var clear = new Button
        {
            Content = "🗑",
            Width = 30,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 26, 6),
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = (Brush)FindResource("Ink3Brush"),
            FontSize = 14,
            ToolTip = "清空已删除",
        };
        clear.MouseEnter += (_, _) =>
        {
            clear.Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xB0, 0x3A, 0x3A));
            clear.Foreground = (Brush)FindResource("RedBrush");
        };
        clear.MouseLeave += (_, _) =>
        {
            clear.Background = Brushes.Transparent;
            clear.Foreground = (Brush)FindResource("Ink3Brush");
        };
        clear.Click += async (_, _) => await _vm.ClearDeletedAsync();
        return new Grid { Children = { clear } };
    }

    private FrameworkElement BuildListBody(SheetViewId view)
    {
        var trash = view == SheetViewId.Trash;
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 0, 0),
        };
        // 任务6 活页纸：横格挂在内容背景上随滚动走（行恒坐线）；左缘 66 让开 46px 朱红装订线，右缘 26 对齐原型 .pc；
        // 相位 0：顶边即第一条 42px 档的起点（行高 42，线在每档最后 1px；档距原型 28px 增大 1/2）
        var panel = new StackPanel
        {
            Margin = new Thickness(trash ? 26 : 66, 0, trash ? 16 : 26, 18),
            Background = trash ? null : ArtBrushes.LooseLeafRuling,
        };
        scroll.Content = panel;

        var items = _vm.Items;

        var showOverdueGroup = view is SheetViewId.Today or SheetViewId.Week && _vm.OverdueItems.Count > 0;
        if (showOverdueGroup)
        {
            // 「逾期」分类（2026-12-11）：不再把时间芯片染红，改为纸张顶部单独成组
            panel.Children.Add(BuildGroupHeader(OverdueGroupPolicy.Header, dateHeader: true));
            foreach (var item in _vm.OverdueItems)
                panel.Children.Add(BuildItemRow(item, trash: false));
        }

        if (view == SheetViewId.Week)
        {
            string? lastGroup = null;
            foreach (var item in items)
            {
                var group = item.WeekGroup; // 组标签按行设置（2026-11-22 重复任务虚拟展开：同任务多行各有发生日组）
                if (group != lastGroup)
                {
                    lastGroup = group;
                    panel.Children.Add(BuildGroupHeader(group ?? "", dateHeader: true));
                }
                panel.Children.Add(BuildItemRow(item, trash));
            }
        }
        else
        {
            foreach (var item in items)
                panel.Children.Add(BuildItemRow(item, trash));

            if (view == SheetViewId.Today && _vm.CompletedItems.Count > 0)
            {
                // 「已完成」组头（2026-11-22 用户口径）：与近7天日期头同款——冒号收尾、加粗、比待办项大 1 号，无分隔线
                panel.Children.Add(BuildGroupHeader("已完成", dateHeader: true));
                foreach (var item in _vm.CompletedItems)
                    panel.Children.Add(BuildItemRow(item, trash: false));
            }
        }

        // 2026-11-22：列表尾部 chainhide 提示（「另有 N 项排在后续顺序里…」）按用户口径移除；
        // 被前置挡住的任务仍隐藏，分步进度改由行内「i/N」序号芯片表达

        if (items.Count == 0 && _vm.OverdueItems.Count == 0 &&
            (view != SheetViewId.Today || _vm.CompletedItems.Count == 0))
        {
            var (icon, text) = view switch
            {
                SheetViewId.Today => ("☕", "今天暂无安排，写下第一件事"),
                SheetViewId.Tomorrow => ("🌙", "明天还没有安排"),
                SheetViewId.Week => ("🍃", "近 7 天清清静静"),
                SheetViewId.Undated => ("📥", "没有未定时的待办"),
                SheetViewId.Trash => ("🧺", "回收站是空的"),
                _ => ("☕", "暂无内容"),
            };
            var empty = new StackPanel { Margin = new Thickness(16, 42, 16, 16), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(new TextBlock
            {
                Text = icon,
                FontSize = 30,
                Opacity = 0.6,
                Height = 42,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            empty.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = (FontFamily)FindResource("SerifFont"),
                FontSize = 12,
                Foreground = (Brush)FindResource("Ink3Brush"),
                Height = 42,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            if (view is SheetViewId.Today or SheetViewId.Tomorrow or SheetViewId.Week or SheetViewId.Undated)
            {
                var gesture = _hotkeys.GestureFor("task.create");
                var shortcut = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Height = 42,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                };
                shortcut.Children.Add(new TextBlock
                {
                    Text = "按下",
                    FontFamily = (FontFamily)FindResource("ReadableFont"),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Ink2Brush"),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                var keyCap = new Button
                {
                    Content = gesture,
                    Tag = "task-composer-shortcut",
                    Height = 26,
                    MinWidth = 48,
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(7, 0, 7, 0),
                    FontFamily = (FontFamily)FindResource("ReadableFont"),
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    Foreground = (Brush)FindResource("InkBrush"),
                    Background = (Brush)FindResource("PaperGradient"),
                    BorderBrush = (Brush)FindResource("Ink3Brush"),
                    BorderThickness = new Thickness(1, 1, 1, 2),
                    Cursor = Cursors.Hand,
                    Focusable = false,
                    ToolTip = "添加待办",
                };
                var keyTemplate = new ControlTemplate(typeof(Button));
                keyTemplate.VisualTree = new FrameworkElementFactory(typeof(Border));
                var keyChrome = keyTemplate.VisualTree;
                keyChrome.Name = "Chrome";
                keyChrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
                keyChrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
                keyChrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
                keyChrome.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
                keyChrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
                keyChrome.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
                var keyHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
                keyHover.Setters.Add(new Setter(Border.BackgroundProperty, (Brush)FindResource("WhiteBrush")));
                keyHover.Setters.Add(new Setter(Control.ForegroundProperty, (Brush)FindResource("RedBrush")));
                keyTemplate.Triggers.Add(keyHover);
                var keyPressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
                keyPressed.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2, 2, 1, 1)));
                keyTemplate.Triggers.Add(keyPressed);
                keyCap.Template = keyTemplate;
                keyCap.Click += (_, e) =>
                {
                    e.Handled = true;
                    ShowTaskComposer();
                };
                shortcut.Children.Add(keyCap);
                shortcut.Children.Add(new TextBlock
                {
                    Text = "添加待办",
                    FontFamily = (FontFamily)FindResource("ReadableFont"),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Ink2Brush"),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                empty.Children.Add(shortcut);
            }
            panel.Children.Add(empty);
        }

        return scroll;
    }

    /// <summary>列表分组头。dateHeader=true 为近7天日期类别头（2026-11-21 用户口径）：加粗、比待办项(16)大 1 号、
    /// 文本冒号收尾、后面不接分隔线；其余分组头（今天纸「已完成」）保持小字+渐隐分隔线。</summary>
    private FrameworkElement BuildGroupHeader(string text, bool dateHeader = false)
    {
        // 任务6 活页纸：分组头恰占一档 42px，保住列表的格线节奏
        var grid = new Grid { Height = 42, Margin = new Thickness(4, 0, 4, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var tb = new TextBlock
        {
            Text = dateHeader ? text + ":" : text,
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = dateHeader ? 17 : 11,
            FontWeight = dateHeader ? FontWeights.Bold : FontWeights.SemiBold,
            Foreground = dateHeader ? (Brush)FindResource("InkBrush") : (Brush)FindResource("Ink2Brush"),
            // 分类标题在 42px 组头内垂直居中（此前贴顶）
            VerticalAlignment = VerticalAlignment.Center,
        };
        grid.Children.Add(tb);
        if (dateHeader) return grid;
        var line = new Rectangle
        {
            Height = 1,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0xFF, 0xA5, 0x94, 0x7C), 0),
                    new GradientStop(Color.FromArgb(0x00, 0xA5, 0x94, 0x7C), 1),
                },
            },
        };
        Grid.SetColumn(line, 1);
        grid.Children.Add(line);
        return grid;
    }

    private FrameworkElement BuildItemRow(TaskItemViewModel item, bool trash)
    {
        var selected = _vm.Detail?.TargetId == item.Id;
        var mob = LayoutWidth < 760;
        var baseBackground = selected
            ? new SolidColorBrush(Color.FromArgb(0x1A, 0x2F, 0x5D, 0x8A))
            : (Brush)Brushes.Transparent;
        var row = new Border
        {
            Padding = selected ? new Thickness(3, 0, 6, 0) : new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(6),
            Cursor = Cursors.Hand,
            Margin = new Thickness(0),
            Background = baseBackground,
            BorderThickness = selected ? new Thickness(3, 0, 0, 0) : new Thickness(0),
            BorderBrush = (Brush)FindResource("BlueBrush"),
            Tag = item,
        };
        row.MouseLeftButtonDown += OnItemClick;

        // 一行 = 一档 42px（任务6 活页纸，档距 28px 增大 1/2）：完成圆 | 标题(超长省略) | 芯片 | ✕/恢复——贴 HTML 原型 .p-row
        // 行高由 MinHeight=LooseLeafPitch 撑出，子元素各自 VerticalAlignment.Center 真居中；
        // 禁止用标题 LineHeight=Pitch 撑高——WPF 把字形按基线贴在行盒底部，行盒加大后字面偏上不居中
        var panel = new Grid { VerticalAlignment = VerticalAlignment.Center, MinHeight = ArtBrushes.LooseLeafPitch };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 完成圆（.ck）
        var ck = new Border
        {
            Width = 21,
            Height = 21,
            Margin = new Thickness(0, 0, 10, 0),
            Cursor = Cursors.Hand,
            CornerRadius = new CornerRadius(11),
            Tag = item, // OnToggleClick 靠 Tag 取任务；缺了它点击静默空转
            Background = item.IsDone ? (Brush)FindResource("GreenBrush") : new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(2),
            BorderBrush = item.IsDone ? (Brush)FindResource("GreenBrush") : (Brush)FindResource("Ink2Brush"),
            VerticalAlignment = VerticalAlignment.Center,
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
        if (!item.IsDone)
        {
            ck.MouseEnter += (_, _) =>
            {
                ck.BorderBrush = (Brush)FindResource("GreenBrush");
            };
            ck.MouseLeave += (_, _) =>
            {
                ck.BorderBrush = (Brush)FindResource("Ink2Brush");
            };
        }
        panel.Children.Add(ck);

        // 标题（单行坐线，超长省略；全文在详情纸可见）——自然行高 + 垂直居中，不用 LineHeight 撑行高
        var title = new TextBlock
        {
            Text = item.Title,
            FontFamily = (FontFamily)FindResource("ReadableFont"),
            FontSize = 16,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = trash ? (Brush)FindResource("Ink2Brush") : (Brush)FindResource("InkBrush"),
        };
        if (item.IsDone)
        {
            title.Foreground = (Brush)FindResource("Ink3Brush");
            title.TextDecorations = new TextDecorationCollection
            {
                new TextDecoration
                {
                    Location = TextDecorationLocation.Strikethrough,
                    Pen = new Pen(new SolidColorBrush(Color.FromArgb(0x8C, 0xB0, 0x3A, 0x3A)), 1),
                },
            };
        }
        Grid.SetColumn(title, 1); // 四列 Grid：完成圆 | 标题 | 芯片 | ✕——漏设列号会全部叠进第 0 列
        panel.Children.Add(title);

        // 芯片（行右侧横排）
        if (item.Chips.Count > 0)
        {
            var chips = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            foreach (var chip in item.Chips)
                chips.Children.Add(BuildChip(chip));
            Grid.SetColumn(chips, 2);
            panel.Children.Add(chips);
        }

        // 删除/恢复按钮（默认隐藏，行 hover 显示）
        var tx = new Button
        {
            Content = trash ? "↩" : "✕",
            Width = 24,
            Height = 24,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Tag = item,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = (Brush)FindResource("Ink3Brush"),
            FontSize = 12,
            Opacity = mob ? 1 : 0,
        };
        tx.Click += trash ? OnRestoreClick : OnDeleteClick;
        tx.MouseEnter += (_, _) =>
        {
            tx.Background = trash
                ? new SolidColorBrush(Color.FromArgb(0x1F, 0x3E, 0x7A, 0x5E))
                : new SolidColorBrush(Color.FromArgb(0x1F, 0xB0, 0x3A, 0x3A));
            tx.Foreground = trash ? (Brush)FindResource("GreenBrush") : (Brush)FindResource("RedBrush");
        };
        tx.MouseLeave += (_, _) =>
        {
            tx.Background = Brushes.Transparent;
            tx.Foreground = (Brush)FindResource("Ink3Brush");
        };
        if (trash)
        {
            // 已删除纸：恢复按钮统一对齐到行右缘（col0=* 放原行内容，col1=Auto 放按钮）
            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.Children.Add(panel);
            Grid.SetColumn(tx, 1);
            rowGrid.Children.Add(tx);
            row.Child = rowGrid;
        }
        else
        {
            Grid.SetColumn(tx, 3);
            panel.Children.Add(tx);
            row.Child = panel;
        }

        void FadeTx(double to)
        {
            if (!AnimationsEnabled)
            {
                // 动画关闭：直接把目标值赋给属性，不播动画
                tx.BeginAnimation(UIElement.OpacityProperty, null);
                tx.Opacity = to;
                return;
            }
            tx.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(to, PaperMotion.Scale(TimeSpan.FromMilliseconds(150))) { FillBehavior = FillBehavior.HoldEnd });
        }

        row.MouseEnter += (_, _) =>
        {
            row.Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xC9, 0xA2, 0x27));
            FadeTx(1);
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = baseBackground;
            FadeTx(mob ? 1 : 0);
        };

        return row;
    }

    private FrameworkElement BuildChip(ChipViewModel chip)
    {
        var (foreground, border, background) = chip.Kind switch
        {
            "time" => ((Brush)FindResource("BlueBrush"), Color.FromArgb(0x66, 0x2F, 0x5D, 0x8A), Color.FromArgb(0x12, 0x2F, 0x5D, 0x8A)),
            "nd" => ((Brush)FindResource("Ink3Brush"), Color.FromArgb(0x80, 0xA5, 0x94, 0x7C), Color.FromArgb(0x1A, 0xA5, 0x94, 0x7C)),
            "rem" => ((Brush)FindResource("RemBrush"), Color.FromArgb(0x80, 0xD9, 0x8E, 0x32), Color.FromArgb(0x1A, 0xD9, 0x8E, 0x32)),
            "rep" => ((Brush)FindResource("GreenBrush"), Color.FromArgb(0x66, 0x3E, 0x7A, 0x5E), Color.FromArgb(0x12, 0x3E, 0x7A, 0x5E)),
            "step" => ((Brush)FindResource("RedBrush"), Color.FromArgb(0x66, 0xB0, 0x3A, 0x3A), Color.FromArgb(0x0F, 0xB0, 0x3A, 0x3A)),
            "stepidx" => ((Brush)FindResource("InkBrush"), Color.FromArgb(0x80, 0x5F, 0x4B, 0x10), Color.FromArgb(0x1A, 0xC9, 0xA2, 0x27)),
            "chain" => ((Brush)FindResource("ChainBrush"), Color.FromArgb(0x73, 0x6B, 0x4F, 0xA0), Color.FromArgb(0x12, 0x6B, 0x4F, 0xA0)),
            _ => ((Brush)FindResource("Ink3Brush"), Color.FromArgb(0x80, 0xA5, 0x94, 0x7C), Color.FromArgb(0x1A, 0xA5, 0x94, 0x7C)),
        };

        var borderEl = new Border
        {
            Padding = new Thickness(8, 1, 8, 1),
            Margin = new Thickness(0, 0, 5, 3),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(border),
            Background = new SolidColorBrush(background),
            VerticalAlignment = VerticalAlignment.Center,
        };
        borderEl.Child = new TextBlock
        {
            Text = chip.Text,
            FontSize = 10,
            Foreground = foreground,
        };
        return borderEl;
    }

    private void ShowTaskComposer()
    {
        if (_vm.CurrentView is not (SheetViewId.Today or SheetViewId.Tomorrow or SheetViewId.Week or SheetViewId.Undated))
            return;
        _addInputBox = TaskComposer.TitleBox;
        TaskComposer.Open();
    }

    private async Task AddFromComposerAsync(NewTaskDraft draft)
    {
        _addInputBox = TaskComposer.TitleBox;
        await _vm.AddFromDraftAsync(draft);
        TaskComposer.Close();
    }

    /// <summary>AI 拆解建任务（8.6）：首次使用前隐私确认（任务内容将发送至厂商）；降级链结果经撤销纸条回显。</summary>
    private async Task AddViaAiAsync(NewTaskDraft draft)
    {
        var settings = _settings.Settings;
        if (!settings.AiPrivacyConfirmed)
        {
            var provider = App.Services.GetRequiredService<Ai.AiConfigFileService>().ActiveProvider();
            var confirm = MessageBox.Show(
                $"AI 拆解会把任务标题和细节发送至所配置的服务商（{provider?.Label ?? "未配置"}）。{Environment.NewLine}" +
                "继续使用即视为同意；随时可在设置页一键切换本地隐私模式。",
                "首次使用 AI（隐私确认）", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.OK) return;
            settings.AiPrivacyConfirmed = true;
            _settings.Save();
        }

        TaskComposer.SetAiBusy(true);
        Ai.FallbackLevel result;
        try
        {
            result = await App.Services.GetRequiredService<Ai.AiTaskGenerator>().GenerateAsync(draft.Title, draft.Details);
        }
        finally
        {
            TaskComposer.SetAiBusy(false);
        }
        if (result == Ai.FallbackLevel.Ai)
            _vm.ShowSnackManual("AI 已拆解为分步任务");
        TaskComposer.Close();
    }

    private TextBox? _addInputBox;

    // ===== 日历（台历形态，HTML calBody() 移植） =====
    private int _calMonthOffset;
    private DateTime _calSelected = TimeProvider.System.GetLocalNow().LocalDateTime.Date;
    private readonly List<Border> _calCells = [];

    // wifi 手动刷新节假日（日历右上角，Core 层 ManualRefreshAsync 记每天一次额度）：
    // body 按 (视图,数据版本) 缓存复用，三态（正常/拉取中/失败）存主窗字段，BuildCalendarBody 重建后 ApplyWifiVisual 恢复。
    private bool _wifiBusy;    // 拉取中：信号低→高循环动画 + 按钮禁用防连点
    private bool _wifiFailed;  // 上次拉取失败：图标中央红色「!」，保留到下次点击开始时清除
    private readonly DispatcherTimer _wifiAnim = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private int _wifiAnimStep;
    private Button? _wifiBtn;      // 当前日历页身 wifi 钮（缓存复用时为同一实例）
    private List<Path>? _wifiArcs; // 三段信号弧（自下而上，拉取中依次点亮）
    private TextBlock? _wifiBang;  // 失败感叹号

    private FrameworkElement BuildCalendarBody()
    {
        _calCells.Clear();
        var root = new Grid { Margin = new Thickness(26, 10, 18, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // 月份导航（calnav）
        var today = _clock.GetLocalNow().LocalDateTime.Date;
        var baseMonth = new DateTime(today.Year, today.Month, 1).AddMonths(_calMonthOffset);
        _ = EnsureCalendarHolidaysAsync(baseMonth.Year); // 台历年节假日预热（官方 API，失败降级内置；数据就位后重建绘制假/班角标）
        var nav = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        // 翻月改变 _calMonthOffset（body 内部状态），须显式失效日历缓存再刷新（缓存按 (视图,数据版本) 复用，否则翻月不动）
        var prevBtn = RoundNavButton("‹", () => { _calMonthOffset--; _sheetBodyCache.Remove(SheetViewId.Calendar); RefreshAllSheets(); });
        var nextBtn = RoundNavButton("›", () => { _calMonthOffset++; _sheetBodyCache.Remove(SheetViewId.Calendar); RefreshAllSheets(); });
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

        // 导航行：两翼等宽列（* / Auto / *）让月份导航保持整行居中观感
        var navRow = new Grid { Margin = new Thickness(0, 4, 0, 8) };
        navRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        navRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        navRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(nav, 1);
        navRow.Children.Add(nav);
        root.Children.Add(navRow);
        // wifi 手动刷新钮挂台历红头右上角（SheetView.HeadRightHost，任务9）；year 闭包捕获当前 baseMonth，翻月重建换新钮
        var wifiBtn = BuildWifiRefreshButton(baseMonth.Year);
        SheetCalendar.HeadRightHost.Content = wifiBtn;
        ApplyWifiVisual(); // body 重建后按成员字段恢复 wifi 三态（正常/拉取中/失败）

        // 月格（cgrid）
        var grid = new UniformGrid { Columns = 7 };
        var cellBorder = new SolidColorBrush(Color.FromArgb(0x38, 0x8A, 0x6D, 0x1A));
        var gridHost = new Border
        {
            Background = (Brush)FindResource("WhiteBrush"),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, 0x8A, 0x6D, 0x1A)),
            BorderThickness = new Thickness(1),
            Child = grid,
        };
        gridHost.VerticalAlignment = VerticalAlignment.Stretch;
        Grid.SetRow(gridHost, 1);
        root.Children.Add(gridHost);

        string[] weekdays = { "一", "二", "三", "四", "五", "六", "日" };
        for (var i = 0; i < 7; i++)
        {
            grid.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF6, 0xF0, 0xE2)),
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
        for (var i = 0; i < firstOffset; i++)
        {
            grid.Children.Add(new Border
            {
                Background = ArtBrushes.CalendarDim,
                BorderBrush = cellBorder,
                BorderThickness = new Thickness(1),
            });
        }

        var days = DateTime.DaysInMonth(baseMonth.Year, baseMonth.Month);
        for (var d = 1; d <= days; d++)
        {
            var date = new DateTime(baseMonth.Year, baseMonth.Month, d);
            var dayTasks = _vm.TasksDueOn(date);
            var isWeekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var isToday = date == _clock.GetLocalNow().LocalDateTime.Date;
            var isSelected = date.Date == _calSelected.Date;

            var cell = new Border
            {
                Background = (Brush)FindResource("WhiteBrush"),
                BorderBrush = cellBorder,
                BorderThickness = new Thickness(1),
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

            // 假/班角标（任务7）：官方放假日右上角「假」（红）、调休上班日右上角「班」（蓝）
            var holidayKind = _holidays.GetKind(new DateOnly(date.Year, date.Month, date.Day));
            if (holidayKind == Core.Scheduling.HolidayKind.None)
            {
                cell.Child = stack;
            }
            else
            {
                var cellGrid = new Grid();
                cellGrid.Children.Add(stack);
                cellGrid.Children.Add(new TextBlock
                {
                    Text = holidayKind == Core.Scheduling.HolidayKind.Holiday ? "假" : "班",
                    FontFamily = (FontFamily)FindResource("SerifFont"),
                    FontSize = 9,
                    FontWeight = FontWeights.Black,
                    Foreground = holidayKind == Core.Scheduling.HolidayKind.Holiday
                        ? (Brush)FindResource("RedBrush")
                        : (Brush)FindResource("BlueBrush"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 2, 3, 0),
                    IsHitTestVisible = false, // 纯视觉角标：点击来源保持日历格本身，级联兜底/日期路由不受影响（INV-010）
                });
                cell.Child = cellGrid;
            }

            Brush defaultBg = (Brush)FindResource("WhiteBrush");
            if (isSelected)
            {
                defaultBg = new SolidColorBrush(Color.FromArgb(0x24, 0x2F, 0x5D, 0x8A));
                cell.Background = defaultBg;
                cell.BorderBrush = (Brush)FindResource("BlueBrush");
                cell.BorderThickness = new Thickness(2);
            }
            cell.MouseEnter += (_, _) => cell.Background = new SolidColorBrush(Color.FromArgb(0x24, 0xC9, 0xA2, 0x27));
            cell.MouseLeave += (_, _) => cell.Background = defaultBg;

            _calCells.Add(cell);
            grid.Children.Add(cell);
        }

        return new ScrollViewer
        {
            Content = root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
    }

    /// <summary>本会话已因 API 数据就位触发过日历重建的年份（每年至多重建一次）。</summary>
    private readonly HashSet<int> _holidayBadgeYears = [];

    /// <summary>台历年份节假日预热（任务6）：官方 API 拉取（10 秒超时，失败降级内置/周末判断，INV-002）；
    /// 该年数据首次就位时重建日历页身以绘制「假/班」角标（任务7）。</summary>
    private async Task EnsureCalendarHolidaysAsync(int year)
    {
        var ok = await _holidays.EnsureYearAsync(year);
        if (!ok || _holidayBadgeYears.Contains(year)) return;
        _holidayBadgeYears.Add(year);
        _sheetBodyCache.Remove(SheetViewId.Calendar);
        _ = Dispatcher.BeginInvoke(RefreshAllSheets);
    }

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
            Background = (Brush)FindResource("WhiteBrush"),
            BorderBrush = (Brush)FindResource("RedBrush"),
            BorderThickness = new Thickness(1),
        };
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(cp);
        template.VisualTree = border;
        var trigger = new Trigger { Property = IsMouseOverProperty, Value = true };
        trigger.Setters.Add(new Setter(Control.BackgroundProperty, (Brush)FindResource("RedBrush")));
        trigger.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        template.Triggers.Add(trigger);
        btn.Template = template;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    // ===== wifi 手动刷新节假日（日历右上角；Core 层 ManualRefreshAsync，每天一次额度） =====

    /// <summary>构建 wifi 手动刷新钮：程序化 wifi 形状（底部信号源圆点 + 三段 ±45° 弧自下而上，无图片资源），
    /// 弧线/圆点颜色绑定按钮 Foreground（红头底上白色，悬停不变色，任务9）。</summary>
    private Button BuildWifiRefreshButton(int year)
    {
        // wifi 形状：以底部圆点 (9,13) 为圆心，半径自下而上 4.5/8/11.5 的 ±45° 弧（画布 18×14）
        const double cx = 9, cy = 13;
        const double s45 = 0.7071067811865476; // sin45°：弧端点在 ±45° 方向
        System.Windows.Data.Binding Fg() => new("Foreground")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(
                System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1),
        };

        var icon = new Canvas { Width = 18, Height = 14 };
        var arcs = new List<Path>();
        foreach (var r in new[] { 4.5, 8.0, 11.5 })
        {
            var arc = new Path
            {
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = new PathGeometry([new PathFigure(
                    new Point(cx - r * s45, cy - r * s45),
                    [new ArcSegment(new Point(cx + r * s45, cy - r * s45), new Size(r, r), 0, false, SweepDirection.Clockwise, true)],
                    false)]),
            };
            arc.SetBinding(Path.StrokeProperty, Fg());
            arcs.Add(arc);
            icon.Children.Add(arc);
        }

        var dot = new Ellipse { Width = 3, Height = 3 };
        dot.SetBinding(Shape.FillProperty, Fg());
        Canvas.SetLeft(dot, cx - 1.5);
        Canvas.SetTop(dot, cy - 1.5);
        icon.Children.Add(dot);

        // 失败态：图标中央叠加红色「!」（保留到下次点击开始时清除）
        var bang = new TextBlock
        {
            Text = "!",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 10,
            FontWeight = FontWeights.Black,
            Foreground = (Brush)FindResource("RedBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, // 纯视觉：点击来源保持按钮本身
            Visibility = Visibility.Collapsed,
        };
        var host = new Grid { Width = 18, Height = 14 };
        host.Children.Add(icon);
        host.Children.Add(bang);

        var btn = new Button
        {
            Content = host,
            Width = 30,
            Height = 30,
            Cursor = Cursors.Hand,
            Foreground = (Brush)FindResource("InkBrush"), // 白色圆片上弧线/圆点墨色；悬停不变色（任务9，无 hover 触发器）
            Background = (Brush)FindResource("WhiteBrush"),
            BorderBrush = (Brush)FindResource("BlueBrush"),
            BorderThickness = new Thickness(1),
            ToolTip = "手动更新节假日（每天一次）",
        };
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(cp);
        template.VisualTree = border;
        btn.Template = template;

        _wifiBtn = btn;
        _wifiArcs = arcs;
        _wifiBang = bang;
        btn.Click += (_, _) => OnWifiRefreshClickAsync(year);
        return btn;
    }

    /// <summary>按成员字段（_wifiBusy/_wifiFailed）恢复 wifi 钮三态：正常全亮 / 拉取中（禁用 + 信号低→高循环动画；
    /// AnimationsEnabled 关闭时不播动画，静态全亮保持状态可见）/ 失败（中央红色「!」）。body 缓存重建后调用。</summary>
    private void ApplyWifiVisual()
    {
        var btn = _wifiBtn;
        if (btn is null) return;
        if (_wifiBusy)
        {
            btn.IsEnabled = false; // 拉取中防连点
            if (_wifiBang != null) _wifiBang.Visibility = Visibility.Collapsed;
            if (AnimationsEnabled)
            {
                StartWifiAnim();
            }
            else
            {
                // 全局动画开关关闭：走停表落位路径，不播动画
                StopWifiAnim();
                SetWifiArcsAll(1);
            }
        }
        else
        {
            StopWifiAnim();
            SetWifiArcsAll(1);
            btn.IsEnabled = true;
            if (_wifiBang != null) _wifiBang.Visibility = _wifiFailed ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void StartWifiAnim()
    {
        _wifiAnimStep = 0;
        if (!_wifiAnim.IsEnabled)
        {
            _wifiAnim.Tick += OnWifiAnimTick;
            _wifiAnim.Start();
        }
        SetWifiArcsLit(0); // 首帧：最低弧先亮
    }

    private void StopWifiAnim()
    {
        if (_wifiAnim.IsEnabled)
        {
            _wifiAnim.Stop();
            _wifiAnim.Tick -= OnWifiAnimTick;
        }
    }

    /// <summary>信号自下而上循环点亮：每 160ms 依次一段 0.25→1（主窗计时器模式参考 _syncBlink）。</summary>
    private void OnWifiAnimTick(object? sender, EventArgs e)
    {
        var arcs = _wifiArcs;
        if (arcs is not { Count: 3 })
        {
            StopWifiAnim(); // 日历页身已销毁：保险停表，回日历重建时会再启
            return;
        }
        _wifiAnimStep = (_wifiAnimStep + 1) % 3;
        SetWifiArcsLit(_wifiAnimStep);
    }

    private void SetWifiArcsLit(int active)
    {
        var arcs = _wifiArcs;
        if (arcs is null) return;
        for (var i = 0; i < arcs.Count; i++) arcs[i].Opacity = i == active ? 1 : 0.25;
    }

    private void SetWifiArcsAll(double opacity)
    {
        if (_wifiArcs is null) return;
        foreach (var a in _wifiArcs) a.Opacity = opacity;
    }

    /// <summary>wifi 点击 → Core 层 ManualRefreshAsync(year)（每天一次额度由 Core 记账）：
    /// Success=数据已更新+存盘 → 失效日历缓存重建假/班角标；AlreadyFetchedToday=未发请求 → 仅提示；
    /// Failed=额度已消耗 → 提示 + 图标中央红色「!」。async void：UI 事件处理器，防重入由 _wifiBusy 守卫。</summary>
    private async void OnWifiRefreshClickAsync(int year)
    {
        if (_wifiBusy) return; // 防重入（拉取中按钮已禁用，双保险）
        _wifiBusy = true;
        _wifiFailed = false;
        ApplyWifiVisual();
        try
        {
            var result = await _holidays.ManualRefreshAsync(year);
            switch (result)
            {
                case Core.Scheduling.ManualFetchResult.Success:
                    _vm.ShowSnackManual("节假日已更新");
                    // 角标按新数据重绘：日历 body 按 (视图,数据版本) 缓存复用，须显式失效再刷新（同翻月写法）
                    _sheetBodyCache.Remove(SheetViewId.Calendar);
                    _ = Dispatcher.BeginInvoke(RefreshAllSheets);
                    break;
                case Core.Scheduling.ManualFetchResult.AlreadyFetchedToday:
                    _vm.ShowSnackManual("今日已手动更新过节假日");
                    break;
                default: // Failed：当日额度已消耗
                    _wifiFailed = true;
                    _vm.ShowSnackManual("节假日更新失败，请稍后再试");
                    break;
            }
        }
        catch // 网络/存储异常兜底：按失败处理，保证按钮恢复可点
        {
            _wifiFailed = true;
            _vm.ShowSnackManual("节假日更新失败，请稍后再试");
        }
        finally
        {
            _wifiBusy = false;
            ApplyWifiVisual(); // 恢复可点击；失败态显示红色「!」
        }
    }

    private void OnCalDayClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border { Tag: DateTime date })
        {
            _calSelected = date;
            // 点已选中日期 → 收回当日纸（?25）；聚焦日历则右侧纸条全收（R4：当日纸+详情）
            if (_vm.DayDate == date)
            {
                _vm.CloseDetail();
                _vm.CloseDay();
            }
            else if (_vm.TasksDueOn(date).Count == 0)
            {
                // R5：没有待办的日子不抽当日纸（右侧已有的详情也收——焦点回到日历）
                _vm.CloseDetail();
                _vm.CloseDay();
                ShowSnackLocal(date.ToString("M月d日") + "没有安排");
            }
            else
            {
                _vm.CloseDetail(); // R4：焦点移到新当日纸，右侧旧详情收回
                _vm.OpenDay(date);
            }
            RefreshAllSheets();
            // 吞掉冒泡：中央纸空白处理器会收当日纸，不能让它覆盖上面的 OpenDay
            e.Handled = true;
        }
    }

    // ===== 画布（HTML cvBody/board 移植；2026-11-19 交互层重写） =====
    // 坐标铁律：世界坐标一律 e.GetPosition(_canvasBoard)（WPF 自动反变换视口），
    // 屏幕坐标一律 e.GetPosition(_canvasBoardHost)；平移/缩放只改视口变换，卡片只存世界坐标。
    private const double CanvasCardWidth = 158;
    private Canvas? _canvasCardLayer;
    private Canvas? _canvasLinkLayer;
    private Canvas? _canvasBoard;
    private Grid? _canvasBoardHost;
    private TextBlock? _canvasEmptyHint;
    private TextBlock? _canvasHint;
    private Guid? _connectingFrom;
    private Path? _tempPath;
    private Guid? _dragCardId;
    private Border? _dragCardElement;
    private Point _dragGrabOffset;   // 世界坐标：按下时指针相对卡片左上角的偏移
    private Point _dragDownHost;     // 屏幕坐标：点击/拖拽判定阈值用
    private bool _dragMoved;
    private bool _canvasPickerOpen;
    private readonly Dictionary<Guid, (double X, double Y)> _cardPositions = new();
    private readonly Dictionary<Guid, (double Width, double Height)> _cardSizes = new();
    private readonly Dictionary<Guid, Ellipse> _ports = new();
    private readonly Dictionary<Guid, Border> _cardElements = new();
    // 视口缩放/平移 + 框选批量操作
    private ScaleTransform? _canvasScale;
    private TranslateTransform? _canvasView;
    private readonly HashSet<Guid> _canvasSelection = [];
    private Rectangle? _marquee;
    private Point _marqueeStart;
    private bool _panning;
    private Point _panLastHost;

    private FrameworkElement BuildCanvasBody()
    {
        _canvasPicker = null;
        _canvasPickerOpen = false;
        _connectingFrom = null;
        _tempPath = null;
        _dragCardId = null;
        _dragCardElement = null;
        _panning = false;
        _marquee = null;

        var root = new Grid { Margin = new Thickness(22, 8, 16, 14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // 工具条（cvbar）
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8) };
        var placeBtn = new Button { Content = "＋ 放置任务", Style = (Style)FindResource("BrassBtn"), Padding = new Thickness(12, 5, 12, 5) };
        placeBtn.Click += (_, _) => ShowCanvasPicker();
        var resetBtn = new Button { Content = "重置布局", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0) };
        resetBtn.Click += (_, _) =>
        {
            _canvas.ResetLayout(_canvasBoard?.ActualWidth ?? 560, _canvasBoard?.ActualHeight ?? 380);
            // ResetLayout 已把存储视口归位，这里同步屏上变换
            if (_canvasScale is not null) _canvasScale.ScaleX = _canvasScale.ScaleY = _canvas.LayoutStore.Zoom;
            if (_canvasView is not null) { _canvasView.X = _canvas.LayoutStore.PanX; _canvasView.Y = _canvas.LayoutStore.PanY; }
            _viewSaveTimer?.Stop();
            RebuildCanvas();
            ShowSnackLocal("布局已重置");
        };
        var expandBtn = new Button
        {
            Content = ExpandLabel(_canvasExpanded),
            Style = (Style)FindResource("GhostBtn"),
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(8, 0, 0, 0),
            ToolTip = "展开为窗口大小 / 折叠回纸张",
        };
        expandBtn.Click += (_, _) => ToggleCanvasExpand();
        _canvasExpandBtn = expandBtn;
        var hint = new TextBlock
        {
            Text = "拖卡片摆位 · 拖铜点连线设前置（可多条）· 点连线断开 · 滚轮缩放 · Alt拖平移 · 框选批量移动 · Delete移除",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 10,
            Foreground = (Brush)FindResource("Ink2Brush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            Visibility = LayoutWidth < 760 ? Visibility.Collapsed : Visibility.Visible,
        };
        _canvasHint = hint;
        bar.Children.Add(placeBtn);
        bar.Children.Add(resetBtn);
        bar.Children.Add(expandBtn);
        bar.Children.Add(hint);
        Grid.SetRow(bar, 0);
        root.Children.Add(bar);

        // 画板（白板板面：外壳已是铝框白板，这里只铺淡点阵）
        var board = new Border
        {
            CornerRadius = new CornerRadius(2),
            Background = ArtBrushes.WhiteboardDots,
            ClipToBounds = true,
            MinHeight = 260,
        };
        Grid.SetRow(board, 1);
        root.Children.Add(board);

        var boardGrid = new Grid();
        _canvasBoardHost = boardGrid; // 视口层：放置弹窗挂这里，不受画布缩放/平移变换拖出视野（2026-11-19）
        board.Child = boardGrid;
        _canvasBoard = new Canvas { ClipToBounds = false, Background = Brushes.Transparent }; // 透明背景让空白处可命中（框选/平移）
        boardGrid.Children.Add(_canvasBoard);

        // 视口变换：screen = scale(世界坐标) + 平移；卡片拖拽用 GetPosition(_canvasBoard) 拿世界坐标，数学不变
        _canvasScale = new ScaleTransform(_canvas.LayoutStore.Zoom, _canvas.LayoutStore.Zoom);
        _canvasView = new TranslateTransform(_canvas.LayoutStore.PanX, _canvas.LayoutStore.PanY);
        _canvasBoard.RenderTransform = new TransformGroup { Children = { _canvasScale, _canvasView } };

        _canvasBoard.MouseWheel += OnCanvasWheel;
        _canvasBoard.PreviewMouseDown += OnCanvasBoardPreviewDown;
        _canvasBoard.MouseMove += OnCanvasBoardMove;
        _canvasBoard.PreviewMouseUp += OnCanvasBoardPreviewUp;
        _canvasBoard.LostMouseCapture += OnCanvasLostCapture;

        _canvasLinkLayer = new Canvas { IsHitTestVisible = true };
        _canvasCardLayer = new Canvas();
        _canvasBoard.Children.Add(_canvasLinkLayer);
        _canvasBoard.Children.Add(_canvasCardLayer);

        _canvasEmptyHint = new TextBlock
        {
            Text = "按 空格 或「＋ 放置任务」\n把待办贴上白板",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 12,
            Foreground = (Brush)FindResource("Ink3Brush"),
            TextAlignment = TextAlignment.Center,
            LineHeight = 24,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        boardGrid.Children.Add(_canvasEmptyHint);

        RebuildCanvas();
        return root;
    }

    private void RebuildCanvas()
    {
        if (_canvasCardLayer is null || _canvasLinkLayer is null || _canvasBoard is null) return;
        _canvasCardLayer.Children.Clear();
        _canvasLinkLayer.Children.Clear();
        _cardPositions.Clear();
        _cardSizes.Clear();
        _ports.Clear();
        _cardElements.Clear();
        _marquee = null;

        if (_canvasEmptyHint is not null)
            _canvasEmptyHint.Visibility = _canvas.Cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 画布-only 变更（移除/放置/重置/连线）不触发 TasksChangedMessage，
        // 页眉计数不会走 RefreshAllSheets，这里同步刷新避免「3 张」残留
        UpdateHeaders();

        var layoutPositions = _canvas.LayoutStore.Cards.ToDictionary(c => c.TaskId, c => (c.X, c.Y));
        foreach (var card in _canvas.Cards)
        {
            var pos = layoutPositions.TryGetValue(card.TaskId, out var p) ? p : (card.X, card.Y);
            _cardPositions[card.TaskId] = pos;
        }
        _canvasSelection.RemoveWhere(id => !_cardPositions.ContainsKey(id));

        foreach (var card in _canvas.Cards)
        {
            var border = BuildCanvasCard(card);
            var pos = _cardPositions[card.TaskId];
            Canvas.SetLeft(border, pos.X);
            Canvas.SetTop(border, pos.Y);
            border.Measure(new Size(CanvasCardWidth, double.PositiveInfinity));
            var height = Math.Max(62, border.DesiredSize.Height);
            _cardSizes[card.TaskId] = (CanvasCardWidth, height);
            _canvasCardLayer.Children.Add(border);
            _cardElements[card.TaskId] = border;
            if (_canvasSelection.Contains(card.TaskId))
                border.BorderBrush = (Brush)FindResource("RedBrush");

            var port = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = (Brush)FindResource("BrassButton"),
                Stroke = new SolidColorBrush(Color.FromRgb(0x5F, 0x4B, 0x10)),
                StrokeThickness = 1.5,
                Cursor = Cursors.Cross,
                Tag = card,
                ToolTip = "拖到目标卡片上设为它的前置（可多条）",
                RenderTransformOrigin = new Point(.5, .5),
                RenderTransform = new ScaleTransform(1, 1),
            };
            var scale = (ScaleTransform)port.RenderTransform;
            port.MouseEnter += (_, _) => scale.ScaleX = scale.ScaleY = 1.25;
            port.MouseLeave += (_, _) => scale.ScaleX = scale.ScaleY = 1;
            port.MouseLeftButtonDown += OnCanvasPortDown;
            Canvas.SetLeft(port, pos.X + CanvasCardWidth - 7);
            Canvas.SetTop(port, pos.Y + height / 2 - 7);
            _canvasCardLayer.Children.Add(port);
            _ports[card.TaskId] = port;
        }

        DrawLinks();
    }

    /// <summary>当前可见视口对应的世界坐标矩形（屏幕矩形反变换）。</summary>
    private Rect CanvasVisibleWorldRect()
    {
        var zoom = _canvasScale?.ScaleX ?? 1;
        var hw = _canvasBoardHost?.ActualWidth ?? 0;
        var hh = _canvasBoardHost?.ActualHeight ?? 0;
        if (hw <= 1 || hh <= 1 || _canvasView is null) return new Rect(0, 0, 560, 380);
        return new Rect(-_canvasView.X / zoom, -_canvasView.Y / zoom, hw / zoom, hh / zoom);
    }

    /// <summary>卡片落位：世界坐标字典 + 卡片元素 + 铜点三者同步，连线由调用方重画。</summary>
    private void MoveCanvasCard(Guid id, double x, double y)
    {
        _cardPositions[id] = (x, y);
        if (_cardElements.TryGetValue(id, out var el))
        {
            Canvas.SetLeft(el, x);
            Canvas.SetTop(el, y);
        }
        if (_ports.TryGetValue(id, out var port))
        {
            var h = _cardSizes.TryGetValue(id, out var s) ? s.Height : 62;
            Canvas.SetLeft(port, x + CanvasCardWidth - 7);
            Canvas.SetTop(port, y + h / 2 - 7);
        }
    }

    private Brush CanvasCardBorderBrush(Guid id) =>
        _canvas.Cards.FirstOrDefault(c => c.TaskId == id) is { IsFree: true }
            ? ArtBrushes.CanvasCardFreeBorder : ArtBrushes.CanvasCardBorder;

    private void DrawLinks()
    {
        if (_canvasLinkLayer is null) return;
        _canvasLinkLayer.Children.Clear();
        foreach (var link in _canvas.Links)
        {
            if (!_cardPositions.TryGetValue(link.FromId, out var from) || !_cardPositions.TryGetValue(link.ToId, out var to)) continue;
            var fromH = _cardSizes.TryGetValue(link.FromId, out var fs) ? fs.Height : 62;
            var toH = _cardSizes.TryGetValue(link.ToId, out var ts) ? ts.Height : 62;
            var x1 = from.X + CanvasCardWidth;
            var y1 = from.Y + fromH / 2;
            var x2 = Math.Max(3, to.X - 3);
            var y2 = to.Y + toH / 2;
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

            // 2026-11-21 DAG 改版：前置边浅灰（参考图），树边仍马克笔蓝——两种边断开语义不同，视觉可辨
            var stroke = link.Kind == CanvasEdgeKind.Prerequisite ? ArtBrushes.CanvasPrereqStroke : ArtBrushes.MarkerStroke;
            _canvasLinkLayer.Children.Add(new Path
            {
                Data = pathData,
                Stroke = stroke,
                StrokeThickness = 2.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false,
            });

            // 终点箭头：曲线端点切线方向恒为水平向右（P3 - P2）
            var arrow = new Polygon
            {
                Fill = stroke,
                IsHitTestVisible = false,
                Points = new PointCollection { new(-7, -3.5), new(0, 0), new(-7, 3.5) },
            };
            Canvas.SetLeft(arrow, x2);
            Canvas.SetTop(arrow, y2);
            _canvasLinkLayer.Children.Add(arrow);
        }
    }

    private Border BuildCanvasCard(CanvasCardViewModel card)
    {
        var grid = new Grid();
        // 2026-11-21 DAG 改版（参考图）：白底/薄荷绿底圆角卡片，标题加粗，状态行「↳ 等 N 项」
        var title = new TextBlock
        {
            Text = card.Title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(0, 0, 14, 0),
            Foreground = (Brush)FindResource("InkBrush"),
        };
        var status = new TextBlock
        {
            Text = card.StatusText,
            FontSize = 11,
            Margin = new Thickness(0, 3, 0, 0),
            Foreground = card.IsFree ? (Brush)FindResource("GreenBrush") : (Brush)FindResource("Ink2Brush"),
            TextWrapping = TextWrapping.Wrap,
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
        close.MouseEnter += (_, _) => close.Foreground = (Brush)FindResource("RedBrush");
        close.MouseLeave += (_, _) => close.Foreground = (Brush)FindResource("Ink3Brush");
        var closeTemplate = new ControlTemplate(typeof(Button));
        var closeBorder = new FrameworkElementFactory(typeof(Border));
        closeBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        closeBorder.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var closeContent = new FrameworkElementFactory(typeof(ContentPresenter));
        closeContent.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        closeContent.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        closeBorder.AppendChild(closeContent);
        closeTemplate.VisualTree = closeBorder;
        close.Template = closeTemplate;
        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(status);
        grid.Children.Add(stack);
        grid.Children.Add(close);

        var border = new Border
        {
            Width = CanvasCardWidth,
            MinHeight = 62,
            Padding = new Thickness(13, 10, 13, 10),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = card.IsFree ? ArtBrushes.CanvasCardFreeBorder : ArtBrushes.CanvasCardBorder,
            Background = card.IsFree ? ArtBrushes.CanvasCardFreeFill : Brushes.White,
            Effect = new DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.18,
            },
            Cursor = Cursors.Hand,
            Tag = card,
            Child = grid,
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
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) return; // Alt 平移由画板隧道接管
        if (!_cardPositions.TryGetValue(card.TaskId, out var pos)) return;
        var world = e.GetPosition(_canvasBoard);
        _dragCardId = card.TaskId;
        _dragCardElement = el;
        // 偏移基于「当前_live_位置」而非 VM 快照：快照在拖拽落盘后即过期，用它会在下次按下时瞬移
        _dragGrabOffset = new Point(world.X - pos.X, world.Y - pos.Y);
        _dragDownHost = e.GetPosition(_canvasBoardHost);
        _dragMoved = false;
        el.CaptureMouse();
        Panel.SetZIndex(el, 9);
        el.BorderBrush = (Brush)FindResource("BrassBrush");
        e.Handled = true;
    }

    private void OnCanvasCardDragMove(object sender, MouseEventArgs e)
    {
        if (_dragCardId is not { } id || _dragCardElement is null || _canvasBoard is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var host = e.GetPosition(_canvasBoardHost);
        if (!_dragMoved)
        {
            if (Math.Abs(host.X - _dragDownHost.X) + Math.Abs(host.Y - _dragDownHost.Y) <= 3)
            {
                e.Handled = true;
                return; // 阈值内不动卡片：点击开详情不会先跳一下
            }
            _dragMoved = true;
        }

        var world = e.GetPosition(_canvasBoard);
        var vis = CanvasVisibleWorldRect();
        var size = _cardSizes.TryGetValue(id, out var s) ? s : (Width: CanvasCardWidth, Height: 62d);
        var x = Math.Clamp(world.X - _dragGrabOffset.X, vis.X + 2, Math.Max(vis.X + 2, vis.Right - size.Width - 2));
        var y = Math.Clamp(world.Y - _dragGrabOffset.Y, vis.Y + 2, Math.Max(vis.Y + 2, vis.Bottom - size.Height - 2));
        var old = _cardPositions[id];
        var dx = x - old.X;
        var dy = y - old.Y;
        MoveCanvasCard(id, x, y);
        // 批量移动：整组用同一位移（不逐卡 clamp，否则靠边时队形被压散）
        if (_canvasSelection.Contains(id) && _canvasSelection.Count > 1)
        {
            foreach (var other in _canvasSelection.Where(o => o != id))
            {
                if (_cardPositions.TryGetValue(other, out var op))
                    MoveCanvasCard(other, op.X + dx, op.Y + dy);
            }
        }
        DrawLinks();
        e.Handled = true;
    }

    private void OnCanvasCardDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (_dragCardId is not { } id || _dragCardElement is null) return;
        var el = _dragCardElement;
        _dragCardId = null;
        _dragCardElement = null;
        el.ReleaseMouseCapture();
        Panel.SetZIndex(el, 0);
        el.BorderBrush = _canvasSelection.Contains(id) ? (Brush)FindResource("RedBrush") : CanvasCardBorderBrush(id);

        if (_dragMoved)
        {
            var moved = _canvasSelection.Contains(id) && _canvasSelection.Count > 1
                ? _canvasSelection.ToList()
                : [id];
            _canvas.LayoutStore.UpsertMany(moved
                .Where(m => _cardPositions.ContainsKey(m))
                .Select(m => new CanvasLayoutStore.CardLayout(m, _cardPositions[m].X, _cardPositions[m].Y)));
        }
        else
        {
            // 画布点击直接看任务详情，不路由时间线/画布背纸（2026-11-22 用户口径）
            WidgetLog.Write($"画布点击任务 {id}，打开详情纸（仅字段形态）");
            _vm.OpenDetail(id, fieldsOnly: true);
        }
        e.Handled = true;
    }

    // ===== 视口：滚轮缩放（以鼠标为中心）+ Alt/中键平移 + 框选批量操作 =====
    private void OnCanvasWheel(object sender, MouseWheelEventArgs e)
    {
        if (_canvasScale is null || _canvasView is null || _canvasBoardHost is null) return;
        var f = e.Delta > 0 ? 1.1 : 1 / 1.1;
        var zoom = _canvasScale.ScaleX;
        var newZoom = Math.Clamp(zoom * f, 0.5, 2.5);
        if (Math.Abs(newZoom - zoom) < 1e-6) return;

        // 屏幕点 q 固定：世界点 w = (q - t)/s；t' = q - w * s'（q 必须取屏幕坐标，取世界坐标会自反馈）
        var q = e.GetPosition(_canvasBoardHost);
        var wx = (q.X - _canvasView.X) / zoom;
        var wy = (q.Y - _canvasView.Y) / zoom;
        _canvasScale.ScaleX = _canvasScale.ScaleY = newZoom;
        _canvasView.X = q.X - wx * newZoom;
        _canvasView.Y = q.Y - wy * newZoom;
        PersistCanvasView();
        e.Handled = true;
    }

    private System.Windows.Threading.DispatcherTimer? _viewSaveTimer;

    /// <summary>视口变更：只更新内存；300ms 内无后续变更才落盘（逐帧写盘会卡成幻灯片）。</summary>
    private void PersistCanvasView()
    {
        if (_canvasScale is null || _canvasView is null) return;
        _canvas.LayoutStore.SetView(_canvasScale.ScaleX, _canvasView.X, _canvasView.Y);
        if (_viewSaveTimer is null)
        {
            _viewSaveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _viewSaveTimer.Tick += (_, _) =>
            {
                _viewSaveTimer.Stop();
                _canvas.LayoutStore.PersistView();
            };
        }
        _viewSaveTimer.Stop();
        _viewSaveTimer.Start();
    }

    private void FlushCanvasView()
    {
        _viewSaveTimer?.Stop();
        PersistCanvasView();
        _canvas.LayoutStore.PersistView();
    }

    /// <summary>空白处按下：Alt+左键（任意命中源）→ 平移；普通左键空白 → 框选。卡片/铜点/连线自身路由不受影响。</summary>
    private void OnCanvasBoardPreviewDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle) OnCanvasMiddleDown(sender, e);
        else if (e.ChangedButton == MouseButton.Left) OnCanvasBoardDown(sender, e);
    }

    private void OnCanvasBoardPreviewUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle) OnCanvasMiddleUp(sender, e);
        else if (e.ChangedButton == MouseButton.Left) OnCanvasBoardUp(sender, e);
    }

    private void OnCanvasBoardDown(object sender, MouseButtonEventArgs e)
    {
        if (_canvasBoard is null || _canvasBoardHost is null) return;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            StartCanvasPan(e);
            return;
        }
        if (!ReferenceEquals(e.OriginalSource, _canvasBoard)) return;

        ClearCanvasSelectionVisual();
        _canvasSelection.Clear();
        _marqueeStart = e.GetPosition(_canvasBoard);
        _marquee = new Rectangle
        {
            Stroke = (Brush)FindResource("BrassBrush"),
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Fill = new SolidColorBrush(Color.FromArgb(0x18, 0xD9, 0xB0, 0x3A)),
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(_marquee, _marqueeStart.X);
        Canvas.SetTop(_marquee, _marqueeStart.Y);
        _canvasCardLayer!.Children.Add(_marquee);
        Panel.SetZIndex(_marquee, 20);
        _canvasBoard.CaptureMouse(); // 捕获：拖出画板外再松手也能收尾，不留幽灵框
        e.Handled = true;
    }

    private void OnCanvasMiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (_canvasBoard is null) return;
        StartCanvasPan(e);
    }

    private void StartCanvasPan(MouseButtonEventArgs e)
    {
        _panning = true;
        _panLastHost = e.GetPosition(_canvasBoardHost);
        _canvasBoard!.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>画板统一 MouseMove：连线临时线 &gt; 平移 &gt; 框选（同一时刻至多一种手势）。</summary>
    private void OnCanvasBoardMove(object sender, MouseEventArgs e)
    {
        if (_canvasBoard is null || _canvasBoardHost is null) return;
        if (_connectingFrom is not null)
        {
            UpdateTempCanvasLink(e);
            return;
        }
        if (_panning)
        {
            if (e.LeftButton != MouseButtonState.Pressed && e.MiddleButton != MouseButtonState.Pressed)
            {
                EndCanvasPan();
                return;
            }
            // 平移增量必须取屏幕坐标：世界坐标会随视口变换自反馈，zoom≠1 时速度错乱且抖动
            var p = e.GetPosition(_canvasBoardHost);
            _canvasView!.X += p.X - _panLastHost.X;
            _canvasView.Y += p.Y - _panLastHost.Y;
            _panLastHost = p;
            PersistCanvasView();
            e.Handled = true;
            return;
        }
        if (_marquee is not null)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishCanvasMarquee(e);
                return;
            }
            var pos = e.GetPosition(_canvasBoard);
            Canvas.SetLeft(_marquee, Math.Min(pos.X, _marqueeStart.X));
            Canvas.SetTop(_marquee, Math.Min(pos.Y, _marqueeStart.Y));
            _marquee.Width = Math.Abs(pos.X - _marqueeStart.X);
            _marquee.Height = Math.Abs(pos.Y - _marqueeStart.Y);
            e.Handled = true;
        }
    }

    private void OnCanvasBoardUp(object sender, MouseButtonEventArgs e)
    {
        if (_panning)
        {
            EndCanvasPan();
            e.Handled = true;
            return;
        }
        if (_marquee is not null)
        {
            FinishCanvasMarquee(e);
            e.Handled = true;
            return;
        }
        if (_connectingFrom is not null)
        {
            FinishCanvasConnect(e);
            e.Handled = true;
        }
    }

    private void OnCanvasMiddleUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning) return;
        EndCanvasPan();
        e.Handled = true;
    }

    private void OnCanvasLostCapture(object sender, MouseEventArgs e)
    {
        _panning = false;
        if (_marquee is not null)
        {
            _canvasCardLayer?.Children.Remove(_marquee);
            _marquee = null;
        }
        if (_connectingFrom is not null)
        {
            _connectingFrom = null;
            if (_tempPath is not null)
            {
                _canvasLinkLayer?.Children.Remove(_tempPath);
                _tempPath = null;
            }
        }
    }

    private void EndCanvasPan()
    {
        _panning = false;
        _canvasBoard?.ReleaseMouseCapture();
        FlushCanvasView();
    }

    private void FinishCanvasMarquee(MouseEventArgs e)
    {
        if (_marquee is null || _canvasBoard is null) return;
        var pos = e.GetPosition(_canvasBoard);
        var rect = new Rect(
            Math.Min(pos.X, _marqueeStart.X),
            Math.Min(pos.Y, _marqueeStart.Y),
            Math.Abs(pos.X - _marqueeStart.X),
            Math.Abs(pos.Y - _marqueeStart.Y));
        _canvasCardLayer!.Children.Remove(_marquee);
        _marquee = null;
        _canvasBoard.ReleaseMouseCapture();
        // 相交即选中（框选宽容语义）；命中卡片包围盒
        foreach (var (id, p) in _cardPositions)
        {
            var h = _cardSizes.TryGetValue(id, out var size) ? size.Height : 62;
            if (new Rect(p.X, p.Y, CanvasCardWidth, h).IntersectsWith(rect)) _canvasSelection.Add(id);
        }
        if (_canvasSelection.Count > 0)
        {
            ApplyCanvasSelectionVisual();
            ShowSnackLocal($"已选 {_canvasSelection.Count} 张卡片（Delete 移除 · 拖动批量移动）");
        }
    }

    private void ApplyCanvasSelectionVisual()
    {
        foreach (var id in _canvasSelection)
        {
            if (_cardElements.TryGetValue(id, out var el))
                el.BorderBrush = (Brush)FindResource("RedBrush");
        }
    }

    private void ClearCanvasSelectionVisual()
    {
        foreach (var id in _canvasSelection)
        {
            if (_cardElements.TryGetValue(id, out var el))
                el.BorderBrush = CanvasCardBorderBrush(id);
        }
    }

    /// <summary>Delete 键：移除选中卡片（批量，任务保留），仅画布在中央且无文本焦点时生效。</summary>
    public void TryDeleteCanvasSelection()
    {
        if (_vm.CurrentView != SheetViewId.Canvas || _canvasSelection.Count == 0) return;
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;
        _ = RemoveSelectedCardsAsync();
    }

    private async Task RemoveSelectedCardsAsync()
    {
        var ids = _canvasSelection.ToList();
        _canvasSelection.Clear();
        await _canvas.RemoveCardsAsync(ids);
        ShowSnackLocal($"已从画布移除 {ids.Count} 张卡片（任务保留）");
        RebuildCanvas();
    }

    /// <summary>Shift+Delete（可自定义）：删除选中卡片对应的待办任务本体（墓碑 → 「已删除」纸，可在该纸恢复），
    /// 与「移除卡片」的区别是任务真的从清单消失；卡片连线随任务一起撤下。</summary>
    private async Task HardDeleteSelectedCardsAsync()
    {
        var ids = _canvasSelection.ToList();
        if (ids.Count == 0) return;
        _canvasSelection.Clear();
        foreach (var id in ids)
        {
            MarkLastDeleted(id); // 撤销纸条沿用列表删除同一套（多张时撤销最后一项）
            await _vm.DeleteAsync(id);
        }
        await _canvas.RemoveCardsAsync(ids);
        RebuildCanvas();
        ShowSnackLocal($"已删除 {ids.Count} 项待办（进「已删除」纸）");
    }

    private async void OnCanvasCardRemove(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not CanvasCardViewModel card) return;
        _canvasSelection.Remove(card.TaskId);
        await _canvas.RemoveCardsAsync([card.TaskId]);
        ShowSnackLocal("已从画布移除（任务仍在）");
        RebuildCanvas();
        e.Handled = true;
    }

    private void OnCanvasPortDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as Ellipse)?.Tag is not CanvasCardViewModel card || _canvasBoard is null) return;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;
        _connectingFrom = card.TaskId;
        _tempPath = new Path
        {
            Stroke = (Brush)FindResource("RedBrush"),
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 5, 4 },
            IsHitTestVisible = false,
        };
        _canvasLinkLayer!.Children.Add(_tempPath);
        _canvasBoard.CaptureMouse();
        e.Handled = true;
    }

    private void UpdateTempCanvasLink(MouseEventArgs e)
    {
        if (_connectingFrom is not { } fromId || _tempPath is null || _canvasBoard is null) return;
        if (!_cardPositions.TryGetValue(fromId, out var fromPos)) return;
        var pos = e.GetPosition(_canvasBoard);
        var fromH = _cardSizes.TryGetValue(fromId, out var fs) ? fs.Height : 62;
        var x1 = fromPos.X + CanvasCardWidth;
        var y1 = fromPos.Y + fromH / 2;
        var dx = Math.Max(28, Math.Abs(pos.X - x1) * 0.4);
        _tempPath.Data = Geometry.Parse($"M{x1},{y1} C{x1 + dx},{y1} {pos.X - dx},{pos.Y} {pos.X},{pos.Y}");
    }

    private async void FinishCanvasConnect(MouseEventArgs e)
    {
        if (_canvasBoard is null) return;
        // 必须先清状态再释放捕获：ReleaseMouseCapture 同步触发 LostMouseCapture，
        // 兜底会把 _connectingFrom 清空，先释放则下方取不到起点、连线永远不成立
        var fromId = _connectingFrom;
        _connectingFrom = null;
        if (_tempPath is { } temp)
        {
            _canvasLinkLayer!.Children.Remove(temp);
            _tempPath = null;
        }
        _canvasBoard.ReleaseMouseCapture();
        if (fromId is not { } from) return;

        var pos = e.GetPosition(_canvasBoard);
        var hitId = _cardPositions
            .Where(kv =>
            {
                var h = _cardSizes.TryGetValue(kv.Key, out var s) ? s.Height : 62;
                return kv.Key != from &&
                       pos.X >= kv.Value.X - 6 && pos.X <= kv.Value.X + CanvasCardWidth + 6 &&
                       pos.Y >= kv.Value.Y - 6 && pos.Y <= kv.Value.Y + h + 6;
            })
            .Select(kv => (Guid?)kv.Key)
            .FirstOrDefault();
        if (hitId is not { } toId) return;
        var hit = _canvas.Cards.FirstOrDefault(c => c.TaskId == toId);
        if (hit is null) return;

        var ok = await _canvas.ConnectAsync(from, toId);
        if (!ok && !string.IsNullOrEmpty(_canvas.LastError))
            ShowSnackLocal("连线无效：" + _canvas.LastError); // 用户主动取消（时间顺序冲突选了取消连线）不算无效，不弹纸条
        else
        {
            var fromTask = await _canvas.GetTaskAsync(from);
            ShowSnackLocal($"已设前置：「{fromTask?.Title}」→「{hit.Title}」");
        }
        RebuildCanvas();
    }

    private async void OnCanvasLinkClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as Path)?.Tag is not CanvasLinkViewModel link) return;
        await _canvas.DisconnectAsync(link.FromId, link.ToId, link.Kind);
        RebuildCanvas();
        e.Handled = true;
    }

    // ===== 放置面板（picker） =====
    /// <summary>放置面板各分组的展开状态（面板重开时保留）。</summary>
    private sealed class PickerListState
    {
        public bool RecentOpen { get; set; } = true;
        public bool CompletedOpen { get; set; }
    }

    private readonly PickerListState _canvasPickerList = new();
    private Grid? _canvasPicker;

    private void ShowCanvasPicker()
    {
        if (_canvasPickerOpen || _canvasBoard is null) return;
        _canvasPickerOpen = true;
        _canvas.Refresh();

        var panel = new Border
        {
            Width = Math.Min(300, Math.Max(180, _canvasBoard.ActualWidth * .92)),
            Background = (Brush)FindResource("WhiteBrush"),
            BorderBrush = (Brush)FindResource("BrassBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(11),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 12, 0, 0),
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "放置到画布",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 7),
        });

        var pickable = _canvas.PickableTasks().ToList();
        var list = new StackPanel();
        void Pick(Guid id)
        {
            RememberRecentPlaced(id);
            PlaceWithStepFamily(id);
            CloseCanvasPicker();
            RebuildCanvas();
        }
        void Refill(string text) => FillPickerList(list, _canvasPickerList, pickable, text, Pick);
        Refill(string.Empty);
        stack.Children.Add(new ScrollViewer
        {
            Content = list,
            MaxHeight = 132,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        var (newRow, input) = MakePickerNewRow(async title =>
        {
            var anchor = PlacePoint(); // await 前先取落点：数据广播可能重建画布页身
            var task = await _canvas.CreateAsync(title);
            if (task is not null) PlaceWithStepFamily(task.Id, anchor);
            CloseCanvasPicker();
            RebuildCanvas();
        }, Refill);
        stack.Children.Add(newRow);

        panel.Child = stack;
        // 挂视口层（无缩放/平移变换）：此前挂世界坐标层会被画布平移/缩放拖出视野外（2026-11-19 修复）
        var wrap = new Grid
        {
            Width = Math.Max(1, _canvasBoardHost?.ActualWidth ?? _canvasBoard.ActualWidth),
            Height = Math.Max(1, _canvasBoardHost?.ActualHeight ?? _canvasBoard.ActualHeight),
            Background = Brushes.Transparent,
        };
        wrap.Children.Add(panel);
        _canvasBoardHost?.Children.Add(wrap);
        _canvasPicker = wrap;
        input.Focus();
    }

    private (double X, double Y) PlacePoint()
    {
        // 落在「当前可见视口」中心的世界坐标（视口反变换），平移/缩放后新卡仍在屏幕中央
        var vis = CanvasVisibleWorldRect();
        var x = Math.Clamp(vis.X + vis.Width / 2 - CanvasCardWidth / 2 + _rng.Next(-25, 26),
            vis.X + 4, Math.Max(vis.X + 4, vis.Right - CanvasCardWidth - 4));
        var y = Math.Clamp(vis.Y + vis.Height / 2 - 28 + _rng.Next(-20, 21),
            vis.Y + 4, Math.Max(vis.Y + 4, vis.Bottom - 64));
        return (x, y);
    }

    /// <summary>放置任务并把其所在分步树家族一并摆上画布（未上画布的成员按 3 列网格排在锚点卡下方，
    /// 全部 clamp 在当前可视世界矩形内）；已上画布的成员原地不动。新建任务路径的锚点在 await 前
    /// 先取好——数据广播会同步重建画布页身，事后取坐标会拿到重建中的控件树。</summary>
    private void PlaceWithStepFamily(Guid anchorId, (double X, double Y)? anchor = null)
    {
        var (ax, ay) = anchor ?? PlacePoint();
        var vis = CanvasVisibleWorldRect();
        var placements = new List<(Guid, double, double)> { (anchorId, ax, ay) };
        var slot = 0;
        foreach (var id in _canvas.StepFamilyIds(anchorId))
        {
            if (id == anchorId || _canvas.LayoutStore.IsPlaced(id)) continue;
            var x = Math.Clamp(ax + slot % 3 * 190, vis.X + 4, Math.Max(vis.X + 4, vis.Right - CanvasCardWidth - 4));
            var y = Math.Clamp(ay + 104 + slot / 3 * 104, vis.Y + 4, Math.Max(vis.Y + 4, vis.Bottom - 64));
            placements.Add((id, x, y));
            slot++;
        }
        _canvas.PlaceMany(placements);
        WidgetLog.Write($"画布放置：锚点任务 {anchorId}，落位 ({ax:F0}, {ay:F0})，同族一并放置 {placements.Count - 1} 个成员（已在画布上的跳过）");
    }

    private void CloseCanvasPicker()
    {
        if (_canvasPicker is not null)
        {
            _canvasBoard?.Children.Remove(_canvasPicker);
            _canvasBoardHost?.Children.Remove(_canvasPicker); // 视口层挂载点（2026-11-19 起弹窗挂这里）
        }
        _canvasPicker = null;
        _canvasPickerOpen = false;
    }

    /// <summary>放置面板候选列表装配（全局画布/背纸共用）：按输入过滤，最近放置置顶、未完成其次，已完成默认折叠为一行可展开。</summary>
    private void FillPickerList(
        StackPanel list,
        PickerListState state,
        IReadOnlyList<TodoTask> pickable,
        string query,
        Action<Guid> onPick)
    {
        list.Children.Clear();
        if (pickable.Count == 0)
        {
            list.Children.Add(PickerHint("所有任务都已在画布上"));
            return;
        }
        var matched = pickable.Where(t => TaskSearchOrder.MatchesTitle(t, query)).ToList();
        if (matched.Count == 0)
        {
            list.Children.Add(PickerHint("没有匹配的待办"));
            return;
        }

        void Refill() => FillPickerList(list, state, pickable, query, onPick);
        var recent = _recentPlacedIds.Where(id => matched.Any(t => t.Id == id)).Take(RecentPlacedLimit).ToList();
        var rest = matched.Where(t => !recent.Contains(t.Id)).ToList();
        var active = TaskSearchOrder.Sort(rest.Where(t => t.Status == TaskStatus.Active));
        var completed = TaskSearchOrder.Sort(rest.Where(t => t.Status != TaskStatus.Active));

        void AddItems(IEnumerable<TodoTask> items)
        {
            foreach (var t in items)
            {
                var id = t.Id;
                list.Children.Add(MakePickerItem(t.Title, () => onPick(id)));
            }
        }

        if (recent.Count > 0)
        {
            list.Children.Add(MakePickerSectionHeader("最近放置", recent.Count, state.RecentOpen, () =>
            {
                state.RecentOpen = !state.RecentOpen;
                Refill();
            }));
            if (state.RecentOpen) AddItems(recent.Select(id => matched.First(t => t.Id == id)));
        }
        AddItems(active);
        if (completed.Count == 0) return;
        list.Children.Add(MakePickerSectionHeader("已完成", completed.Count, state.CompletedOpen, () =>
        {
            state.CompletedOpen = !state.CompletedOpen;
            Refill();
        }));
        if (state.CompletedOpen) AddItems(completed);
    }

    private TextBlock PickerHint(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Foreground = (Brush)FindResource("Ink3Brush"),
        Padding = new Thickness(5),
    };

    private void RememberRecentPlaced(Guid id)
    {
        _recentPlacedIds.Remove(id);
        _recentPlacedIds.Insert(0, id);
        if (_recentPlacedIds.Count > RecentPlacedLimit)
            _recentPlacedIds.RemoveRange(RecentPlacedLimit, _recentPlacedIds.Count - RecentPlacedLimit);
    }

    /// <summary>放置面板候选项（全局画布/画布背纸共用）：hover 高亮 + 点击回调。</summary>
    private Button MakePickerItem(string title, Action onClick) =>
        MakePickerRow(new TextBlock
        {
            Text = title,
            FontFamily = (FontFamily)FindResource("ReadableFont"),
            FontSize = 13,
        }, onClick);

    /// <summary>分组标题（「最近放置」「已完成」）：三角在标签左侧，整行可点开合。</summary>
    private Button MakePickerSectionHeader(string label, int count, bool expanded, Action onToggle)
    {
        var header = MakePickerRow(new TextBlock
        {
            Text = $"{(expanded ? "▾" : "▸")} {label}（{count}）",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 10,
            Foreground = (Brush)FindResource("Ink3Brush"),
        }, onToggle);
        header.Padding = new Thickness(8, 4, 8, 4);
        header.Margin = new Thickness(0, 2, 0, 1);
        return header;
    }

    private static Button MakePickerRow(object content, Action onClick)
    {
        var item = new Button
        {
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Padding = new Thickness(8, 6, 8, 6),
        };
        var itemTemplate = new ControlTemplate(typeof(Button));
        var itemBorder = new FrameworkElementFactory(typeof(Border));
        itemBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        itemBorder.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        itemBorder.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var itemContent = new FrameworkElementFactory(typeof(ContentPresenter));
        itemContent.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        itemContent.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        itemBorder.AppendChild(itemContent);
        itemTemplate.VisualTree = itemBorder;
        item.Template = itemTemplate;
        item.MouseEnter += (_, _) => item.Background = new SolidColorBrush(Color.FromArgb(0x29, 0xC9, 0xA2, 0x27));
        item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
        item.Click += (_, _) => onClick();
        return item;
    }

    /// <summary>放置面板输入行（两处画布共用）：输入即过滤候选（onFilter），Enter/点新建触发 onCreate(title)，返回 (行, 输入框)。</summary>
    private (StackPanel Row, TextBox Input) MakePickerNewRow(Func<string, Task> onCreate, Action<string>? onFilter = null)
    {
        var newRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
        var input = new TextBox
        {
            FontFamily = (FontFamily)FindResource("ReadableFont"),
            FontSize = 13,
            Padding = new Thickness(8, 5, 8, 5),
            BorderBrush = (Brush)FindResource("Ink3Brush"),
            BorderThickness = new Thickness(1),
            MaxLength = 40,
        };
        var placeholder = new TextBlock
        {
            Text = "搜索已有待办，或新建一条…",
            FontFamily = (FontFamily)FindResource("ReadableFont"),
            FontSize = 13,
            Foreground = (Brush)FindResource("Ink3Brush"),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var inputHost = new Grid { Width = 200 };
        inputHost.Children.Add(input);
        inputHost.Children.Add(placeholder);
        // 输入法组合期间不过滤，避免拼音中间态让候选列表反复重排（INV-025 同款守卫）
        var composing = false;
        void ApplyFilter() => onFilter?.Invoke(input.Text.Trim());
        input.TextChanged += (_, _) =>
        {
            placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!composing) ApplyFilter();
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(input, (_, _) => composing = true);
        TextCompositionManager.AddPreviewTextInputHandler(input, (_, _) =>
        {
            composing = false;
            ApplyFilter();
        });
        var newBtn = new Button { Content = "新建", Style = (Style)FindResource("BrassBtn"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 5, 12, 5) };
        newBtn.Click += async (_, _) =>
        {
            if (input.Text.Trim().Length > 0) await onCreate(input.Text.Trim());
        };
        input.KeyDown += async (_, args) =>
        {
            if (args.Key == Key.Enter && input.Text.Trim().Length > 0) await onCreate(input.Text.Trim());
        };
        newRow.Children.Add(inputHost);
        newRow.Children.Add(newBtn);
        return (newRow, input);
    }

    // ===== 画布背纸放置面板（2026-11-22）：时间线 ⇄ 画布的背纸也有「放置任务」，面板装配与全局画布同款 =====
    private bool _chainPickerOpen;
    private readonly PickerListState _chainPickerList = new();

    private void ShowChainPlacePicker()
    {
        if (_chainPickerOpen) return;
        if (RootDetail(_vm.Detail) is not { ShowTimeline: true }) return;
        _chainPickerOpen = true;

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
            Margin = new Thickness(0, 12, 0, 0),
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "放置到画布",
            FontFamily = (FontFamily)FindResource("SerifFont"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 7),
        });

        var pickable = _vm.AllTasks().Where(t => !ChainCanvasPaper.ContainsTask(t.Id)).ToList();
        var list = new StackPanel();
        void Pick(Guid id)
        {
            RememberRecentPlaced(id);
            ChainCanvasPaper.PlaceTask(id);
            CloseChainPicker();
        }
        void Refill(string text) => FillPickerList(list, _chainPickerList, pickable, text, Pick);
        Refill(string.Empty);
        stack.Children.Add(new ScrollViewer
        {
            Content = list,
            MaxHeight = 132,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        var (newRow, input) = MakePickerNewRow(async title =>
        {
            var task = await _canvas.CreateAsync(title);
            if (task is not null) ChainCanvasPaper.PlaceTask(task.Id);
            CloseChainPicker();
        }, Refill);
        stack.Children.Add(newRow);

        panel.Child = stack;
        ChainCanvasPaper.HostPicker(panel);
        input.Focus();
    }

    private void CloseChainPicker()
    {
        _chainPickerOpen = false;
        ChainCanvasPaper.ClearPicker();
    }

    private void ShowSnackLocal(string text) => _vm.ShowSnackManual(text);

    // ===== 交互 =====
    private void OnPileSheetClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is SheetView { IsCenter: false } sheet)
        {
            var id = ViewOrder.First(v => KeyOf(v) == sheet.ViewKey);
            _vm.SwitchView(id);
        }
    }

    private void OnItemClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border { Tag: TaskItemViewModel item })
        {
            // R4 级联：点「正显示的同一任务行」= 焦点回到所在纸，收回右侧详情（toggle）。
            // 三纸态下根任务行也需要命中：否则点中央纸的根任务行会重抽时间线，看起来像收不回。
            if (_vm.Detail?.TargetId == item.Id || RootDetail(_vm.Detail)?.TaskId == item.Id)
            {
                _vm.CloseDetail();
                e.Handled = true;
                return;
            }
            _vm.OpenDetail(item.Id);
            // 必须吞掉冒泡：否则当日纸/中央纸的「空白点击收详情」处理器会把刚开的详情立即收回
            e.Handled = true;
        }
    }

    private async void OnToggleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if ((sender as Border)?.Tag is TaskItemViewModel item)
        {
            await _vm.ToggleAsync(item.Id);
        }
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not TaskItemViewModel item) return;
        if (item.Task.Recurrence != RecurrenceRule.None)
        {
            // 重复任务：先选删除范围；Skip/Stop 不设 _lastDeletedId（无可撤销）
            var choice = RecurrenceDeleteDialog.Show(this, item.Task.Title);
            if (choice is null) return;
            if (choice == RecurrenceDeleteChoice.SkipCurrent)
            {
                await _vm.SkipOccurrenceAsync(item.Id);
                return;
            }
            if (choice == RecurrenceDeleteChoice.StopFuture)
            {
                await _vm.StopRecurrenceAsync(item.Id);
                return;
            }
            // DeleteAll → 原逻辑
        }

        var dependents = _vm.DependentCount(item.Id);
        if (dependents > 0)
        {
            var deleteChoice = StepDeleteDialog.Show(this, item.Task.Title, dependents);
            if (deleteChoice is null) return;
            var includeDependents = deleteChoice == StepDeleteChoice.DeleteWithDependents;
            var deletedIds = await _vm.DeleteAsync(item.Id, includeDependents);
            if (includeDependents) MarkLastDeleted(deletedIds);
            else MarkLastDeleted(item.Id);
            return;
        }

        MarkLastDeleted(item.Id);
        await _vm.DeleteAsync(item.Id);
    }

    private async void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is TaskItemViewModel item)
        {
            ClearLastDeleted();
            await _vm.RestoreAsync(item.Id);
        }
    }

    private void OnSnackUndo(object sender, RoutedEventArgs e)
    {
        _ = UndoAsync();
    }

    /// <summary>记录单条删除的撤销目标，并清掉上一轮批量目标。</summary>
    private void MarkLastDeleted(Guid id)
    {
        _lastDeletedId = id;
        _lastDeletedIds = null;
    }

    /// <summary>记录连同后置删除的整批撤销目标（根任务同时作为详情还原锚点）。</summary>
    private void MarkLastDeleted(IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0) return;
        _lastDeletedId = ids[0];
        _lastDeletedIds = ids;
    }

    private void ClearLastDeleted()
    {
        _lastDeletedId = null;
        _lastDeletedIds = null;
    }

    private async Task UndoAsync()
    {
        IReadOnlyList<Guid>? ids = _lastDeletedIds ?? (_lastDeletedId is { } single ? new[] { single } : null);
        if (ids is { Count: > 0 })
        {
            await _vm.RestoreAsync(ids);
            ClearLastDeleted();
            if (_vm.Detail is { } d && ids.Contains(d.TargetId))
            {
                // 作文式撤销：删除印章淡出、文字复原，保留「已恢复」纸条
                DetailPaper.ClearDeleted();
                NodePaper.ClearDeleted();
                d.RefreshCollections();
                return;
            }
        }
        SnackBar.Visibility = Visibility.Collapsed;
        _snackShown = false;
    }

    private void UpdateSnack()
    {
        if (_vm.SnackVisible)
        {
            SnackText.Text = _vm.SnackText ?? "";
            SnackUndo.Visibility = SnackText.Text.StartsWith("已删除") ? Visibility.Visible : Visibility.Collapsed;
            if (!_snackShown)
            {
                _snackShown = true;
                SnackBar.Visibility = Visibility.Visible;
                SnackTranslate.BeginAnimation(TranslateTransform.YProperty, null);
                if (AnimationsEnabled)
                {
                    SnackTranslate.Y = 90;
                    SnackTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, PaperMotion.CurrentDuration)
                    {
                        EasingFunction = CubicBezierEase.Snack,
                        FillBehavior = FillBehavior.HoldEnd,
                    });
                }
                else
                {
                    // 动画关闭：直接落位，不播升降动画
                    SnackTranslate.Y = 0;
                }
            }
        }
        else
        {
            if (!_snackShown) return;
            _snackShown = false;
            if (!AnimationsEnabled)
            {
                // 动画关闭：直接归位隐藏，不播升降动画
                SnackTranslate.BeginAnimation(TranslateTransform.YProperty, null);
                SnackTranslate.Y = 90;
                SnackBar.Visibility = Visibility.Collapsed;
                return;
            }
            var anim = new DoubleAnimation(90, PaperMotion.CurrentDuration)
            {
                EasingFunction = CubicBezierEase.Snack,
                FillBehavior = FillBehavior.Stop,
            };
            anim.Completed += (_, _) =>
            {
                if (!_snackShown) SnackBar.Visibility = Visibility.Collapsed;
            };
            SnackTranslate.BeginAnimation(TranslateTransform.YProperty, anim);
        }
    }

    // ===== 同步状态机（设计文档 §8.5） =====
    private readonly DispatcherTimer _syncBlink = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private bool _syncBlinkOn;
    private readonly RotateTransform _syncIconRotate = new();
    private bool _syncIconSpinForever;

    private void ApplySyncState()
    {
        SyncChipText.Text = _vm.SyncText;
        var icon = SyncIcon;
        if (_vm.SyncBusy)
        {
            icon.Stroke = (Brush)FindResource("AmberBrush");
            if (icon.Effect is DropShadowEffect effect) effect.Color = Color.FromRgb(0xD9, 0x8E, 0x32);
            if (!_syncIconSpinForever) StartSyncIconSpin();
            if (!_syncBlink.IsEnabled)
            {
                _syncBlinkOn = false;
                _syncBlink.Tick += OnSyncBlinkTick;
                _syncBlink.Start();
            }
        }
        else
        {
            _syncBlink.Stop();
            _syncBlink.Tick -= OnSyncBlinkTick;
            icon.Opacity = 1;
            icon.Stroke = new SolidColorBrush(Color.FromRgb(0x5B, 0xA3, 0x82));
            if (icon.Effect is DropShadowEffect effect) effect.Color = Color.FromRgb(0x5B, 0xA3, 0x82);
            StopSyncIconSpin();
        }
    }

    private void OnSyncBlinkTick(object? sender, EventArgs e)
    {
        _syncBlinkOn = !_syncBlinkOn;
        SyncIcon.Opacity = _syncBlinkOn ? 0.25 : 1;
    }

    /// <summary>点击反馈：一次整圈旋转（不随动画档位关闭，否则用户无法确认已点击）。</summary>
    private void SpinSyncIconOnce()
    {
        _syncIconRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        _syncIconRotate.Angle = 0;
        var animation = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(700))
        {
            FillBehavior = FillBehavior.Stop,
        };
        _syncIconRotate.BeginAnimation(RotateTransform.AngleProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void StartSyncIconSpin()
    {
        _syncIconSpinForever = true;
        var animation = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900))
        {
            RepeatBehavior = RepeatBehavior.Forever,
        };
        _syncIconRotate.BeginAnimation(RotateTransform.AngleProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void StopSyncIconSpin()
    {
        _syncIconSpinForever = false;
        _syncIconRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        _syncIconRotate.Angle = 0;
    }

    /// <summary>标题栏同步芯片（图标或时间）：客户端立即对账；主机向已连接客户端广播当前版本。</summary>
    private async void OnSyncChipClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SpinSyncIconOnce();
        var syncUi = App.Services.GetService<Infrastructure.Sync.SyncUiService>();
        if (syncUi is null) return;
        var message = await syncUi.ManualSyncAsync();
        _vm.ShowSnackManual(message);
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ToggleSettings();

    /// <summary>开合设置资料卷（「设置」按钮与自定义快捷键同一入口）：资料卷的抛出/收回以按钮中心为起点。</summary>
    private void ToggleSettings()
    {
        var origin = SettingsButton.TranslatePoint(
            new Point(SettingsButton.ActualWidth / 2, SettingsButton.ActualHeight / 2), RootGrid);
        _settingsDocs.Toggle(origin);
    }

    /// <summary>快捷键命中：Alt 组合下 WPF 把实体键报成 Key.System，真键在 SystemKey，这里还原。</summary>
    private bool HotkeyHit(string actionId, KeyEventArgs e, bool textInputFocused = false)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        return _hotkeys.Matches(actionId, key, Keyboard.Modifiers, textInputFocused);
    }

    /// <summary>资料卷摊开：搜索框常驻标题栏不移宿（2026-11-23 重构），只清残留查询并切换占位提示为搜设置条目。</summary>
    private void OnSettingsOpened()
    {
        CloseNotificationCenter();
        DismissNotificationToast();
        ShowSettingsBackdropBlur();
        TitleSearch.ClearQuery();
        TitleSearch.SetPlaceholder("搜索设置项…");
    }

    private void OnSettingsClosed()
    {
        HideSettingsBackdropBlur();
        TitleSearch.ClearQuery();
        TitleSearch.SetPlaceholder("搜索待办或设置…");
        _sheetBodyCache.Remove(_vm.CurrentView);
        RefreshAllSheets();
    }

    /// <summary>设置摊开时把桌面场景冻结成一张模糊底图：设置页的飞行/换页动画不再触发背景重绘。</summary>
    private void ShowSettingsBackdropBlur()
    {
        if (_deskBlurSnapshot is not null || _deskBlurLive) return;
        var width = DeskScene.ActualWidth;
        var height = DeskScene.ActualHeight;
        if (width < 2 || height < 2)
        {
            DeskScene.Effect = _deskSceneBlur;
            _deskBlurLive = true;
            return;
        }

        try
        {
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(DeskScene);
            bitmap.Freeze();
            var snapshot = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false,
                Effect = _deskSceneBlur,
                CacheMode = new BitmapCache(),
            };
            RenderOptions.SetBitmapScalingMode(snapshot, BitmapScalingMode.LowQuality);
            Panel.SetZIndex(snapshot, 1);
            _deskBlurSnapshot = snapshot;
            RootGrid.Children.Add(snapshot);
            DeskScene.Visibility = Visibility.Hidden;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "设置背景快照失败，回退实时模糊");
            DeskScene.Effect = _deskSceneBlur;
            _deskBlurLive = true;
        }
    }

    private void HideSettingsBackdropBlur()
    {
        DeskScene.Effect = null;
        _deskBlurLive = false;
        if (_deskBlurSnapshot is { } snapshot)
        {
            RootGrid.Children.Remove(snapshot);
            _deskBlurSnapshot = null;
        }
        DeskScene.Visibility = Visibility.Visible;
    }

    // ===== 标题栏随窗口宽度自适应（2026-11-22 用户口径：搜索框与左侧设置等元素同步变化） =====

    /// <summary>窄窗收纳 + 搜索框宽度自适应：窗口变窄先收同步状态芯片、再收动画开关（阈值只依赖窗口宽，
    /// 收纳态稳定不抖动）；搜索框宽度 = 中央剩余空间 clamp 到 [180, 320]，变宽自动恢复 320。
    /// 搜索框常驻标题栏（2026-11-23 资料卷重构后不再移宿封口）。</summary>
    private void UpdateTitleBarLayout()
    {
        SyncChip.Visibility = LayoutWidth < 940 ? Visibility.Collapsed : Visibility.Visible;
        AnimModeControl.Visibility = LayoutWidth < 780 ? Visibility.Collapsed : Visibility.Visible;

        var leftWidth = TitleLeftStack.ActualWidth;
        var rightWidth = TitleRightStack.ActualWidth > 0 ? TitleRightStack.ActualWidth : 138;
        var available = LayoutWidth - leftWidth - rightWidth - 48;
        var searchWidth = Math.Clamp(available, 180, 320);
        var searchLeft = leftWidth + 12 + Math.Max(0, (available - searchWidth) / 2);
        SearchHostBar.Margin = new Thickness(searchLeft, 0, 0, 0);
        TitleSearch.Width = searchWidth;
        if (_notificationCenterPopup.IsOpen)
            ConfigureNotificationPopupPlacement(_notificationCenterPopup, _notificationCenter.Width);
        if (_notificationToastPopup.IsOpen && _currentNotificationToast is { } toast)
            ConfigureNotificationPopupPlacement(_notificationToastPopup, toast.Width + 6);
    }

    // ===== 搜索（任务1）：待办清单态搜待办项，资料卷开着时搜设置条目 =====

    private void OnSearchQueryChanged(string query)
    {
        if (query.Length == 0)
        {
            _searchCompletedOpen = false;
            TitleSearch.CloseResults();
            return;
        }
        if (_settingsDocs.IsOpen)
        {
            // 资料卷态：设置条目检索，结果按设置项分类分组，点击把该资料换到中央
            var matches = _settingsDocs.MatchEntries(query).Take(8).ToList();
            _searchCatKeys = matches.Select(m => m.Key).ToList();
            _searchTaskIds.Clear();
            TitleSearch.SetResults(matches.Select(m => new SearchRow(m.Category, m.Entry, "设置项")).ToList());
            return;
        }
        var now = _clock.GetLocalNow();
        var matched = _vm.AllTasks().Where(t => TaskSearchOrder.MatchesTitle(t, query)).ToList();
        var completedCount = matched.Count(t => t.Status != TaskStatus.Active);
        var pool = _searchCompletedOpen ? matched : matched.Where(t => t.Status == TaskStatus.Active).ToList();
        var hits = TaskSearchOrder.Sort(pool).Take(8).ToList();
        _searchTaskIds = hits.Select(t => t.Id).ToList();
        _searchCatKeys.Clear();
        var footers = new List<SearchFooter>();
        if (pool.Count > hits.Count)
            footers.Add(new SearchFooter($"还有 {pool.Count - hits.Count} 条，继续输入缩小范围"));
        if (!_searchCompletedOpen && completedCount > 0)
            footers.Add(new SearchFooter($"已完成 {completedCount} 条，点击展开", () =>
            {
                _searchCompletedOpen = true;
                OnSearchQueryChanged(query);
            }));
        TitleSearch.SetResults(hits.Select(t =>
            new SearchRow(ViewTitleOf(_vm.ViewForDue(t.DueAt, now)), t.Title,
                t.DueAt is { } d ? d.LocalDateTime.ToString("M/d HH:mm") : "未定时")).ToList(), footers);
    }

    private void OnSearchResultActivated(int index)
    {
        TitleSearch.CloseResults();
        if (_settingsDocs.IsOpen)
        {
            if (index < _searchCatKeys.Count) _settingsDocs.ShowCategory(_searchCatKeys[index]);
            return;
        }
        if (index >= _searchTaskIds.Count) return;
        var id = _searchTaskIds[index];
        var task = _vm.AllTasks().FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        // 跳到归属纸再抽详情（待办不在当前纸显示范围时用户也能一眼看到它落在哪张纸）
        var target = _vm.ViewForDue(task.DueAt, _clock.GetLocalNow());
        if (_vm.CurrentView != target) _vm.SwitchView(target);
        _vm.OpenDetail(id);
        TitleSearch.ClearQuery();
    }

    /// <summary>搜索结果弹层的外部点击自收（RootGrid 隧道）：点击来源不在弹层子树（可视树上溯根为 Window）
    /// 且不在搜索框本体 → 收弹层；绝不设 Handled，纸面级联兜底（INV-010）照常工作。
    /// 通知弹窗的关闭不走这里：Popup 是独立可视树，统一由窗级类处理器 OnGlobalPreviewMouseDownForNotification 兜底。</summary>
    private void OnRootPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        if (_notificationToastPopup.IsOpen && IsInWindowSubtree(e.OriginalSource as DependencyObject))
            DismissNotificationToast();

        if (TitleSearch.PopupOpen)
        {
            if (ClickRoutesItself(e.OriginalSource as DependencyObject, TitleSearch)) return;
            if (!IsInWindowSubtree(e.OriginalSource as DependencyObject)) return; // 弹层子树（根为 PopupRoot）放行
            TitleSearch.CloseResults();
        }

        if (ReferenceEquals(e.OriginalSource, RootGrid) ||
            ReferenceEquals(e.OriginalSource, DeskCanvas) ||
            ReferenceEquals(e.OriginalSource, DecorLayer) ||
            ReferenceEquals(e.OriginalSource, this))
            RootGrid.Focus();
    }

    private static bool IsInWindowSubtree(DependencyObject? d)
    {
        while (d is not null)
        {
            if (d is Window) return true;
            d = ParentSafely(d);
        }
        return false;
    }

    /// <summary>Run 等 ContentElement 不是 Visual，直接调用 VisualTreeHelper.GetParent 会抛异常。</summary>
    private static DependencyObject? ParentSafely(DependencyObject node)
    {
        try
        {
            return node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>通知弹窗关闭统一规则（用户口径 2026-12-01）：点击非弹窗区域一律关闭。
    /// 信纸打开时：点信纸保持；点通知中心播放装回动画并只关信纸；其余区域两者一起关闭。
    /// 通知中心 Popup、信纸、搜索/吐司弹层各自是独立可视树，RootGrid 隧道覆盖不到跨 HWND 的点击路径，
    /// 因此注册 FrameworkElement 类级隧道处理器；只处理路由根（可视父级为空）的那一次，兜住所有窗口的按下事件。</summary>
    private void OnGlobalPreviewMouseDownForNotification(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Visual visual || VisualTreeHelper.GetParent(visual) is not null) return;
        if (_notificationCenterPopup is not { IsOpen: true }) return;
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        var source = e.OriginalSource as DependencyObject;
        if (source is null) return;
        // 通知按钮由 Click 事件负责开合切换
        if (IsDescendantOf(source, NotificationButton)) return;
        if (_notificationLetterWindow is { IsVisible: true } letter)
        {
            if (IsDescendantOf(source, letter)) return;
            if (IsDescendantOf(source, _notificationCenter))
            {
                letter.CloseLetter();
                return;
            }
            CloseNotificationCenter();
            return;
        }
        if (IsDescendantOf(source, _notificationCenter)) return;
        CloseNotificationCenter();
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject target)
    {
        for (var current = source; current is not null; current = ParentSafely(current))
        {
            if (ReferenceEquals(current, target)) return true;
        }
        return false;
    }

    // ===== 记下越界小纸条（任务7）：小纸条从建任务栏飞向目标纸张 =====

    private void FlyStripToSheet(SheetViewId target, string title)
    {
        var sheet = SheetFor(target);
        if (sheet is null) return;
        _vm.ShowSnackManual($"已记到「{ViewTitleOf(target)}」纸");
        if (!AnimationsEnabled) return;
        // 记下瞬间 TasksChangedMessage 同步重建纸张，_addInputBox 仍是中央输入区的标题框——
        // 若输入区已关闭，TransformToVisual 可能失败；推迟到 Loaded 优先级执行并在动画入口兜底。
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => FlyStripRun(target, title)));
    }

    /// <summary>飞纸条动画本体（FlyStripToSheet 的 Loaded 延迟续体）；失败仅跳过动画，撤销纸条已先行出示。</summary>
    private void FlyStripRun(SheetViewId target, string title)
    {
        var sheet = SheetFor(target);
        if (sheet is null || _addInputBox is null || !sheet.IsLoaded || !_addInputBox.IsLoaded) return;
        try
        {
            var start = _addInputBox.TransformToVisual(RootGrid).Transform(new Point(_addInputBox.ActualWidth / 2, 0));
            var end = sheet.TransformToVisual(RootGrid).Transform(new Point(sheet.ActualWidth / 2, sheet.ActualHeight / 2));

            // 纸条尺寸 = 输入区标题框的 1.5 倍；表面不放文字，就是素纸条
            var stripW = _addInputBox.ActualWidth * 1.5;
            const double stripH = 26 * 1.5;
            var strip = new Border
            {
                Width = stripW,
                Height = stripH,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF1, 0xE1)),
                BorderBrush = (Brush)FindResource("BrassBrush"),
                BorderThickness = new Thickness(1),
                Opacity = 0.96,
                RenderTransformOrigin = new Point(.5, .5),
            };
            var rot = new RotateTransform(-6);
            var scale = new ScaleTransform(1, 1);
            strip.RenderTransform = new TransformGroup { Children = { rot, scale } };
            FlyLayer.Children.Add(strip);
            Canvas.SetLeft(strip, start.X - stripW / 2);
            Canvas.SetTop(strip, start.Y - stripH / 2);

            var dur = PaperMotion.Scale(TimeSpan.FromMilliseconds(560));
            var ease = CubicBezierEase.Snack;
            void Go(IAnimatable o, DependencyProperty p, double to)
            {
                o.BeginAnimation(p, null);
                o.BeginAnimation(p, new DoubleAnimation(to, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
            }
            // 面积与移动距离成反比（用户口径）：面积 = 1/(1+3p)，线性尺寸 = 1/√(1+3p)，到达时缩至 1/2（面积 1/4）；
            // 关键帧线性取样近似反比曲线（位置走 Snack 缓动，收缩单调平滑）
            DoubleAnimationUsingKeyFrames Shrink()
            {
                double[] samples = [1, 0.756, 0.632, 0.555, 0.5];
                var kf = new DoubleAnimationUsingKeyFrames();
                for (var i = 0; i < samples.Length; i++)
                    kf.KeyFrames.Add(new LinearDoubleKeyFrame(samples[i],
                        KeyTime.FromPercent(i / (samples.Length - 1.0))));
                return kf;
            }
            Go(strip, Canvas.LeftProperty, end.X - stripW / 2);
            Go(strip, Canvas.TopProperty, end.Y - stripH / 2);
            Go(rot, RotateTransform.AngleProperty, 12);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Shrink(), HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Shrink(), HandoffBehavior.SnapshotAndReplace);
            Go(strip, UIElement.OpacityProperty, 0);

            var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = dur + TimeSpan.FromMilliseconds(80) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                FlyLayer.Children.Remove(strip);
                sheet.PlayFlip(); // 到达：目标纸张翻转一周
            };
            t.Start();
        }
        catch (Exception ex)
        {
            // 兜底：坐标/挂接失败只丢动画不冒泡（App 全局 CRASH 日志同记录现场）
            Log.Warning(ex, "飞纸条动画跳过");
        }
    }

    private static string TruncateTitle(string title, int max)
        => title.Length <= max ? title : title[..max] + "…";

    private static string ViewTitleOf(SheetViewId id) => id switch
    {
        SheetViewId.Today => "今天",
        SheetViewId.Tomorrow => "明天",
        SheetViewId.Week => "近7天",
        SheetViewId.Calendar => "日历",
        SheetViewId.Canvas => "画布",
        SheetViewId.Undated => "未定时",
        SheetViewId.Trash => "已删除",
        _ => "",
    };

    // ===== 自绘标题栏（WindowChrome.CaptionHeight=38 提供拖拽/双击最大化；下方为三枚系统按钮 + 动画开关） =====

    private void OnApplicationDeactivated(object? sender, EventArgs e)
    {
        if (!_suppressNotificationDeactivate) CloseNotificationCenter();
    }

    private void SuppressNotificationDeactivate()
    {
        _suppressNotificationDeactivate = true;
        _notificationDeactivateTimer?.Stop();
        _notificationDeactivateTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _notificationDeactivateTimer.Tick += (_, _) =>
        {
            _notificationDeactivateTimer?.Stop();
            _notificationDeactivateTimer = null;
            _suppressNotificationDeactivate = false;
        };
        _notificationDeactivateTimer.Start();
    }

    private void OnNotificationClick(object sender, RoutedEventArgs e)
    {
        if (_notificationCenterPopup.IsOpen) CloseNotificationCenter();
        else OpenNotificationCenter();
    }

    private void OpenNotificationCenter()
    {
        TitleSearch.CloseResults();
        DismissNotificationToast();
        _notificationLetterWindow.HideInstant();
        _notificationCenter.LayoutTransform = _notificationScaleTransform;
        _notificationCenter.LayoutScale = CurrentUiScale;
        _notificationCenter.FitToWorkArea();
        RefreshNotificationCenter();
        ConfigureNotificationPopupPlacement(_notificationCenterPopup, _notificationCenter.Width);
        _notificationCenterPopup.IsOpen = true;
        // Popup 默认是工具窗，Win+Tab 时不会随主窗收起；改为挂主窗 owner 的普通浮层
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_notificationCenterPopup is not { IsOpen: true }) return;
            if (PresentationSource.FromVisual(_notificationCenter) is not System.Windows.Interop.HwndSource source) return;
            WindowTaskViewSupport.FollowOwner(source.Handle, new System.Windows.Interop.WindowInteropHelper(this).Handle);
        }));
    }

    private void CloseNotificationCenter()
    {
        SuppressNotificationDeactivate();
        _notificationCenter?.ResetLetter();
        _notificationLetterWindow?.HideInstant();
        _notificationCenterPopup.IsOpen = false;
    }

    private void RefreshNotificationCenter()
    {
        _notificationCenter.Refresh(_notifications.Notifications);
        UpdateNotificationBadge();
    }

    private void OnNotificationPublished(AppNotification notification)
    {
        Dispatcher.BeginInvoke(() =>
        {
            UpdateNotificationBadge();
            if (_notificationCenterPopup.IsOpen) RefreshNotificationCenter();
            if (notification.Kind == NotificationKind.TodoDue || !_settings.Settings.NotificationsShowImmediately ||
                !IsVisible || WindowState == WindowState.Minimized || _canvasExpanded || _chainExpanded ||
                _notificationCenterPopup.IsOpen)
                return;
            if (_notificationToastQueue.Any(item => item.Id == notification.Id) ||
                _currentNotificationToast?.Notification.Id == notification.Id)
                return;
            _notificationToastQueue.Enqueue(notification);
            if (!_notificationToastPopup.IsOpen) ShowNextNotificationToast();
        });
    }

    private void OnNotificationsChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            UpdateNotificationBadge();
            if (_notificationCenterPopup.IsOpen) _notificationCenter.UpdateReadStates(_notifications.Notifications);
        });
    }

    private void UpdateNotificationBadge()
    {
        var count = _notifications.UnreadCount;
        NotificationBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NotificationBadgeText.Text = count > 99 ? "99+" : count.ToString();
        NotificationBadge.ToolTip = $"{count} 条未读通知";
        NotificationButton.ToolTip = count > 0 ? $"通知（{count} 条未读）" : "通知（近 7 天）";
    }

    public void ShowNotificationToast(AppNotification notification)
    {
        if (_notificationToastQueue.Any(item => item.Id == notification.Id) ||
            _currentNotificationToast?.Notification.Id == notification.Id) return;
        _notificationToastQueue.Enqueue(notification);
        if (!_notificationToastPopup.IsOpen) ShowNextNotificationToast();
    }

    private void ShowNextNotificationToast()
    {
        _notificationToastTimer.Stop();
        _notificationToastPopup.IsOpen = false;
        _currentNotificationToast = null;
        if (_notificationToastQueue.Count == 0) return;

        var notification = _notificationToastQueue.Dequeue();
        var card = new NotificationEnvelope();
        card.SetNotification(notification, showCloseButton: true);
        card.LayoutTransform = _toastScaleTransform;
        // 点击弹窗本体不再直接消失/执行动作，改为打开通知中心查看历史与操作
        card.Activated += _ => OpenNotificationCenter();
        card.ActionRequested += async item => await ExecuteNotificationAction(item, NotificationActionOrigin.Toast);
        card.AdditionalActionRequested += async (item, action) => await ExecuteNotificationAdditionalAction(item, action);
        card.CloseRequested += _ => AdvanceNotificationToast();
        _currentNotificationToast = card;
        _notificationToastPopup.Child = card;
        ConfigureNotificationPopupPlacement(_notificationToastPopup, card.Width + 6);
        _notificationToastPopup.IsOpen = true;
        _notifications.MarkRead(notification.Id);
        _notificationToastTimer.Start();
    }

    private void AdvanceNotificationToast()
    {
        _notificationToastTimer.Stop();
        _notificationToastPopup.IsOpen = false;
        _currentNotificationToast = null;
        if (_notificationToastQueue.Count > 0) ShowNextNotificationToast();
    }

    private void DismissNotificationToast()
    {
        _notificationToastTimer.Stop();
        _notificationToastPopup.IsOpen = false;
        _currentNotificationToast = null;
        _notificationToastQueue.Clear();
    }

    private void ConfigureNotificationPopupPlacement(Popup popup, double width)
    {
        var scale = CurrentUiScale;
        var visualWidth = width * scale;
        var origin = NotificationButton.TranslatePoint(new Point(0, 0), RootGrid);
        var originX = origin.X * scale;
        var maxLeft = Math.Max(8, ActualWidth - visualWidth - 8);
        var left = Math.Clamp(originX + NotificationButton.ActualWidth * scale - visualWidth, 8, maxLeft);
        popup.HorizontalOffset = left - originX;
        popup.VerticalOffset = 6 * scale;
    }

    private enum NotificationActionOrigin
    {
        Toast,
        Center,
        Letter,
    }

    private async Task ExecuteNotificationAction(
        AppNotification notification, NotificationActionOrigin origin, bool markRead = true)
    {
        if (markRead) _notifications.MarkRead(notification.Id);
        var action = notification.Action;
        // 气泡或通知中心里点「完成」：不打开/不关闭通知中心，只删掉该通知并就地刷新卡片
        var keepCenterOpen = origin != NotificationActionOrigin.Toast &&
                             action?.Kind == NotificationActionKind.CompleteTask;
        if (origin == NotificationActionOrigin.Toast) DismissNotificationToast();
        else if (!keepCenterOpen) CloseNotificationCenter();
        if (action is null) return;
        try
        {
            switch (action.Kind)
            {
                case NotificationActionKind.OpenAiSettings:
                    OpenNotificationAiSettings();
                    break;
                case NotificationActionKind.OpenTask when notification.TaskId is { } taskId:
                    OpenNotificationTask(taskId);
                    break;
                case NotificationActionKind.CompleteTask when notification.TaskId is { } completedId:
                    await App.Services.GetRequiredService<Core.TodoService>().CompleteAsync(completedId);
                    _notifications.DeleteTaskReminders(completedId);
                    if (keepCenterOpen && _notificationCenterPopup.IsOpen) RefreshNotificationCenter();
                    _vm.ShowSnackManual("已完成通知中的待办");
                    break;
                case NotificationActionKind.RescanReminders:
                    await App.Services.GetRequiredService<Services.ReminderScheduler>().ScanAsync();
                    _vm.ShowSnackManual("提醒已重新扫描");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "通知动作执行失败，通知 {NotificationId}，动作 {ActionKind}", notification.Id, action.Kind);
            _vm.ShowSnackManual("通知操作失败，详情已写入运行日志");
        }
    }

    private async Task ExecuteNotificationAdditionalAction(AppNotification notification, NotificationAction action)
    {
        _notifications.MarkRead(notification.Id);
        try
        {
            switch (action.Kind)
            {
                case NotificationActionKind.SnoozeTask when notification.TaskId is { } taskId &&
                                                         int.TryParse(action.Payload, out var minutes):
                    await App.Services.GetRequiredService<Services.ReminderScheduler>().SnoozeAsync(taskId, minutes);
                    _vm.ShowSnackManual(minutes >= 1440 ? "已延期到明天" : $"已延期 {minutes} 分钟");
                    break;
                case NotificationActionKind.OpenLogs:
                    Directory.CreateDirectory(AppLogging.LogDirectory);
                    Process.Start(new ProcessStartInfo(AppLogging.LogDirectory) { UseShellExecute = true });
                    break;
                case NotificationActionKind.CopyErrorInfo:
                    Clipboard.SetText(notification.Detail is { Length: > 0 } detail ? detail : notification.Message);
                    _vm.ShowSnackManual("已复制报错信息");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "通知附加动作执行失败，通知 {NotificationId}，动作 {ActionKind}", notification.Id, action.Kind);
            _vm.ShowSnackManual("通知操作失败，详情已写入运行日志");
        }
    }

    private void OpenNotificationAiSettings()
    {
        if (!_settingsDocs.IsOpen) ToggleSettings();
        _settingsDocs.RequestCategory("ai");
    }

    private void OpenNotificationTask(Guid taskId)
    {
        if (_settingsDocs.IsOpen) _settingsDocs.Close();
        var task = _vm.AllTasks().FirstOrDefault(item => item.Id == taskId);
        if (task is null)
        {
            _vm.ShowSnackManual("该待办已不存在");
            return;
        }
        var target = task.DeletedAt is not null
            ? SheetViewId.Trash
            : _vm.ViewForDue(task.DueAt, _clock.GetLocalNow());
        if (_vm.CurrentView != target) _vm.SwitchView(target);
        _vm.OpenDetail(taskId);
    }

    private void OnCaptionMinClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnCaptionMaxClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>关闭 = 隐藏到托盘：Close() 仍走 OnClosing（App 未退出时取消并 Hide），关闭 ≠ 退出语义不变。</summary>
    private void OnCaptionCloseClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>最大化/还原图标与 ToolTip 随窗口状态刷新（StateChanged 挂接在 InitDesk，启动即 Maximized 时也初始化一次）。</summary>
    private void UpdateMaxButtonVisual()
    {
        var max = WindowState == WindowState.Maximized;
        if (MaxGlyph is not null) MaxGlyph.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        if (RestoreGlyph is not null) RestoreGlyph.Visibility = max ? Visibility.Visible : Visibility.Collapsed;
        if (MaxButton is not null) MaxButton.ToolTip = max ? "还原" : "最大化";
    }

    private void OnAnimModeClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string tag ||
            !Enum.TryParse<AnimationSpeed>(tag, out var mode)) return;
        AnimationMode = mode;
        ApplyAnimButtonVisual();
    }

    private void ApplyAnimButtonVisual()
    {
        var selected = new SolidColorBrush(Color.FromArgb(0x66, 0xE8, 0xC9, 0x5A));
        AnimOffButton.Background = AnimationMode == AnimationSpeed.Off ? selected : Brushes.Transparent;
        AnimFullButton.Background = AnimationMode == AnimationSpeed.Full ? selected : Brushes.Transparent;
        AnimModeControl.ToolTip = AnimationMode switch
        {
            AnimationSpeed.Off => "动画：关闭（无动画效果）",
            _ => "动画：完全（完整动画时长）",
        };
    }

    // ===== 详情纸操作 =====
    private void OnDetailAction(object? sender, DetailAction action)
    {
        // 双纸时主详情纸显示返回栈根（时间线），NodePaper 显示当前节点详情
        var detail = ReferenceEquals(sender, NodePaper) ? _vm.Detail : RootDetail(_vm.Detail);
        if (detail is null) return;
        switch (action.Kind)
        {
            case DetailActionKind.Back:
                _vm.DetailBack();
                break;
            case DetailActionKind.Close:
                // R4 修正：三纸态下 ✕ 最右节点详情纸 = 焦点回左侧时间线背纸，只关这一张（此前 CloseDetail 连时间线一起收）
                if (ReferenceEquals(sender, NodePaper) && _vm.Detail?.Back is not null)
                    _vm.CloseNodeDetail();
                else
                    _vm.CloseDetail();
                break;
            case DetailActionKind.SwitchToCanvas:
                SwapChainSheets();
                break;
            case DetailActionKind.FocusLeft:
                _vm.CloseDetail();
                break;
            case DetailActionKind.ToggleDone:
                _ = DetailToggleAsync(detail);
                break;
            case DetailActionKind.Delete:
                MarkLastDeleted(detail.TargetId);
                _ = DetailDeleteAsync(detail);
                break;
            case DetailActionKind.DeleteRecurring:
                _ = DetailDeleteRecurringAsync(detail, fromNodePaper: ReferenceEquals(sender, NodePaper));
                break;
            case DetailActionKind.OpenStep when action.Payload is TaskItemViewModel step:
                _vm.OpenStepDetail(detail, detail.TaskId, step.Id);
                break;
            case DetailActionKind.OpenNode when action.Payload is TimelineNodeViewModel node:
                _vm.OpenNodeDetail(detail, node.TargetId);
                break;
            case DetailActionKind.AddStep when action.Payload is string title:
                _ = DetailAddStepAsync(detail, title);
                break;
            case DetailActionKind.CompleteNode when action.Payload is (Guid nodeId, bool withPrereqs):
                _ = DetailCompleteNodeAsync(detail, nodeId, withPrereqs);
                break;
        }
    }

    /// <summary>时间线圆圈点击（easytodo.md 任务4）：实线=完成切换；虚线经三选弹窗后 withPrereqs=true 时
    /// 连同前置闭包一起完成（Core CompleteWithPrerequisitesAsync 单锁一次落盘广播）。</summary>
    private async Task DetailCompleteNodeAsync(DetailViewModel detail, Guid nodeId, bool withPrereqs)
    {
        try
        {
            if (withPrereqs)
            {
                var n = await detail.CompleteNodeWithPrerequisitesAsync(nodeId);
                if (n > 1) _vm.ShowSnackManual($"已连同 {n - 1} 项前置一起完成");
            }
            else
            {
                await detail.ToggleNodeAsync(nodeId);
            }
        }
        catch (InvalidOperationException ex)
        {
            _vm.ShowSnackManual(ex.Message);
        }
        detail.RefreshCollections();
    }

    private async Task DetailToggleAsync(DetailViewModel detail)
    {
        await detail.ToggleDoneAsync();
        detail.RefreshCollections();
    }

    private async Task DetailDeleteAsync(DetailViewModel detail)
    {
        var id = detail.TargetId;
        var title = detail.Title;
        await detail.DeleteCurrentAsync();

        if (detail.Mode == DetailViewModel.DetailMode.Step && detail.Back is { } back)
        {
            back.RefreshCollections();
            _vm.Detail = back;
        }
        else
        {
            // 作文式删除：纸留在中央呈删除盖章态（DetailSheet.EnterDeleted 已在点击时进入），撤销纸条可恢复
            _vm.ShowSnackManual($"已删除「{title}」");
            MarkLastDeleted(id);
        }
    }

    /// <summary>重复任务删除范围选择（详情纸入口）：弹窗选范围 → 跳过本次 / 终止重复 / 整条删除。
    /// 删除盖章态由 DetailSheet.OnDelete 在发事件前进入；弹框取消时还原发起纸的删除盖章态。</summary>
    private async Task DetailDeleteRecurringAsync(DetailViewModel detail, bool fromNodePaper)
    {
        var id = detail.TargetId;
        var task = _vm.AllTasks().FirstOrDefault(t => t.Id == id);
        if (task is null) return;

        var choice = RecurrenceDeleteDialog.Show(this, task.Title);
        if (choice is null)
        {
            (fromNodePaper ? NodePaper : DetailPaper).ClearDeleted();
            return;
        }

        switch (choice)
        {
            case RecurrenceDeleteChoice.SkipCurrent:
                var ok = await _vm.SkipOccurrenceAsync(id);
                if (ok) CloseDetailPaperFor(detail);
                // !ok：推导不出下一次 → VM 已回退整条删除并弹纸条，无需额外处理
                break;
            case RecurrenceDeleteChoice.StopFuture:
                await _vm.StopRecurrenceAsync(id);
                CloseDetailPaperFor(detail);
                break;
            case RecurrenceDeleteChoice.DeleteAll:
                // 整条墓碑删除：保持删除盖章态 + 撤销纸条原体验（DetailDeleteAsync 内部刷 _lastDeletedId）
                await DetailDeleteAsync(detail);
                break;
        }
    }

    /// <summary>收起 detail 所在的详情纸：节点详情收回到返回栈根，根详情整体关闭。</summary>
    private void CloseDetailPaperFor(DetailViewModel detail)
    {
        if (detail.Back is not null) _vm.CloseNodeDetail();
        else _vm.CloseDetail();
    }

    private async Task DetailAddStepAsync(DetailViewModel detail, string title)
    {
        await detail.AddStepAsync(title);
        detail.RefreshCollections();
    }

    // ===== 键盘（设计文档 §8.2；可自定义键位走 HotkeyService，Esc/Enter 固定） =====
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 设置页录键位期间：按键全部归录入器（窗级隧道在此不拦会先收纸/切纸）
        if (_settingsDocs.IsCapturingHotkey)
        {
            e.Handled = true;
            return;
        }

        if (_notificationCenterPopup.IsOpen || _notificationToastPopup.IsOpen)
        {
            if (e.Key == Key.Escape)
            {
                if (_notificationCenterPopup.IsOpen) CloseNotificationCenter();
                else DismissNotificationToast();
            }
            e.Handled = true;
            return;
        }

        // 搜索弹层导航（↑/↓ 高亮、Enter 激活）：窗级兜底，焦点不在输入框里也能选结果
        if (TitleSearch.PopupOpen && TitleSearch.HandleNavKey(e.Key))
        {
            e.Handled = true;
            return;
        }

        // 自定义快捷键：不带 Ctrl/Alt 的键位（Delete / Shift+Delete）只在非文本输入态生效，不打断打字
        var textFocus = IsTextInputFocused();
        if (HotkeyHit("search.focus", e, textFocus))
        {
            TitleSearch.FocusSelectAll();
            e.Handled = true;
            return;
        }
        if (HotkeyHit("settings.toggle", e, textFocus))
        {
            ToggleSettings();
            e.Handled = true;
            return;
        }
        if (HotkeyHit("app.show", e, textFocus))
        {
            (App.Current as App)?.ToggleMainWindow();
            e.Handled = true;
            return;
        }
        if (HotkeyHit("task.create", e, textFocus))
        {
            if (TaskComposer.IsOpen)
            {
                TaskComposer.Close();
            }
            else if (_vm.CurrentView == SheetViewId.Canvas)
            {
                ShowCanvasPicker();
            }
            else
            {
                ShowTaskComposer();
            }
            e.Handled = true;
            return;
        }
        if (_vm.CurrentView == SheetViewId.Canvas)
        {
            if (HotkeyHit("canvas.delete", e, textFocus) && _canvasSelection.Count > 0)
            {
                // Shift+Delete：删掉卡片对应的待办任务本身（墓碑进「已删除」纸），不是只摘卡片
                _ = HardDeleteSelectedCardsAsync();
                e.Handled = true;
                return;
            }
            if (HotkeyHit("canvas.remove", e, textFocus))
            {
                // 画布移除卡片（TD-5；无选中时不动）
                var before = _canvas.Cards.Count;
                TryDeleteCanvasSelection();
                if (_canvas.Cards.Count != before) e.Handled = true;
                return;
            }
        }
        if (!textFocus && Keyboard.Modifiers == ModifierKeys.None &&
            _pageNavigation.FindByKey(_settingsDocs.IsOpen, e.Key) is { } page)
        {
            if (page.IsSettings)
                _settingsDocs.ShowCategory(page.Id["settings.".Length..]);
            else if (Enum.TryParse<SheetViewId>(page.Id["todo.".Length..], true, out var view))
                _vm.SwitchView(view);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            // 搜索框/弹层优先（任务1）：先清字再收弹层，聚焦搜索框时不触发全局 Esc 链
            if (ReferenceEquals(Keyboard.FocusedElement, TitleSearch.InputBox) || TitleSearch.PopupOpen)
            {
                if (TitleSearch.InputBox.Text.Length > 0) TitleSearch.InputBox.Clear();
                else TitleSearch.CloseResults();
                e.Handled = true;
            }
            else if (_settingsDocs.IsOpen)
            {
                // Esc 先收 AI 模型级联纸；没有级联时退出设置页回到待办页
                if (!_settingsDocs.CloseTopLayer()) _settingsDocs.Close();
                e.Handled = true;
            }
            else if (TaskComposer.IsOpen)
            {
                TaskComposer.Close();
                e.Handled = true;
            }
            else if (_vm.CurrentView == SheetViewId.Canvas && _canvasSelection.Count > 0 && !_canvasExpanded)
            {
                ClearCanvasSelectionVisual();
                _canvasSelection.Clear();
                e.Handled = true;
            }
            else if (_chainExpanded)
            {
                ToggleChainExpand();
                e.Handled = true;
            }
            else if (_canvasExpanded && _vm.CurrentView == SheetViewId.Canvas)
            {
                ToggleCanvasExpand();
                e.Handled = true;
            }
            else if (_canvasPickerOpen)
            {
                CloseCanvasPicker();
                e.Handled = true;
            }
            else if (_chainPickerOpen)
            {
                CloseChainPicker();
                e.Handled = true;
            }
            else if (_vm.DetailOpen)
            {
                if (NodePaper.DataContext is not null)
                {
                    // 三纸态：Esc 先收右侧节点详情纸，回到时间线
                    if (NodePaper.TryClosePopups())
                    {
                        e.Handled = true;
                    }
                    else
                    {
                        _vm.DetailBack();
                        e.Handled = true;
                    }
                }
                else if (DetailPaper.TryClosePopups())
                {
                    e.Handled = true;
                }
                else
                {
                    _vm.CloseDetail();
                    e.Handled = true;
                }
            }
            else if (_vm.DayOpen)
            {
                _vm.CloseDay();
                e.Handled = true;
            }
        }
    }

    private static bool IsTextInputFocused()
    {
        var focused = Keyboard.FocusedElement;
        return focused is TextBoxBase or ComboBox or PasswordBox;
    }
}
