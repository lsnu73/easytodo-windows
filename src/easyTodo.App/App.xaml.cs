using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.App.Infrastructure.Sync;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Storage;
using easyTodo.Sync.Composition;
using easyTodo.Sync.Contracts;
using easyTodo.Sync.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace easyTodo.App;

/// <summary>
/// 应用入口：Host 组装（开发文档 3.3）。
/// </summary>
public partial class App : Application
{
    private IHost? _host;
    private Views.ReminderPopupWindow? _popup;
    private NotificationService? _notifications;
    private Mutex? _singleInstanceMutex;
    private bool _saveFailureOpen;
    private DispatcherTimer? _notificationPruneTimer;
    private ExitReason _exitReason = ExitReason.Unknown;
    private bool _sessionMarkerOwned;
    private readonly Dictionary<string, (Core.Models.TodoTask Task, CancellationTokenSource Cancellation)> _pendingDueNotifications = [];
    private Core.TodoService? _todo;

    /// <summary>退出标记：托盘「退出」后允许主窗真正关闭。</summary>
    public static bool IsExiting { get; private set; }

    private static IHost? _hostStatic;

    /// <summary>DI 根（设置窗 / AI 入口等 UI 延迟取服务用）。</summary>
    public static IServiceProvider Services => _hostStatic!.Services;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppLogging.Configure();
        Log.Information("应用启动，版本 {Version}，运行目录 {WorkingDirectory}",
            typeof(App).Assembly.GetName().Version, Environment.CurrentDirectory);

        // 全局异常日志：UI 线程与 AppDomain 级未捕获异常全量落盘。
        DispatcherUnhandledException += (_, e) =>
        {
            Log.Error(e.Exception, "UI 线程未捕获异常");
            PublishErrorNotificationSafe("界面操作遇到错误，详情已写入运行日志", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.IsTerminating) _exitReason = ExitReason.UnhandledException;
            Log.Fatal(e.ExceptionObject as Exception, "AppDomain 未捕获异常，终止={IsTerminating}", e.IsTerminating);
            PublishErrorNotificationSafe("软件发生严重错误，详情已写入运行日志", e.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // 后台任务（如 Kestrel 绑定端口、fire-and-forget 推送）异常必须进通知中心；
            // 只写日志会让用户完全看不到故障（2026-12-11 端口占用实测）。
            Log.Error(e.Exception, "后台任务未观察异常");
            PublishErrorNotificationSafe("后台任务发生未处理异常，详情已写入运行日志", e.Exception);
            e.SetObserved();
        };
        // FailFast / 原生崩溃无法被托管事件捕获；这里只留下底层异常的线索，真正的崩溃记录由 CrashLogRecovery 在下次启动时导入。
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            if (e.Exception is AccessViolationException or SEHException or OutOfMemoryException or BadImageFormatException)
                Log.Error(e.Exception, "捕获到底层严重异常");
        };

        // 单实例保护：数据目录共用同一份 json，双开会双写竞态（TD-3）
        var restartRequested = AppRestart.IsRestartRequested(Environment.GetCommandLineArgs());
        _singleInstanceMutex = new Mutex(true, @"Local\easyTodo-single-instance", out var isNew);
        if (!isNew && restartRequested)
        {
            // 托盘“重启软件”会先拉起新进程，等旧进程释放单实例锁后再接管
            try
            {
                isNew = _singleInstanceMutex.WaitOne(TimeSpan.FromSeconds(10));
            }
            catch (AbandonedMutexException)
            {
                isNew = true;
            }
        }
        if (!isNew)
        {
            Log.Warning("检测到已有 easyTodo 实例，本次启动退出");
            MessageBox.Show("easyTodo 已在运行（请从托盘图标找回窗口）。", "easyTodo",
                MessageBoxButton.OK, MessageBoxImage.Information);
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            RequestExit(ExitReason.SecondInstance);
            return;
        }

        // 单实例检查通过后再会话标记：第二实例退出时不能清掉主实例的标记。
        _sessionMarkerOwned = CrashLogRecovery.BeginSession();

        _host = Host.CreateDefaultBuilder()
            .UseSerilog()
            .ConfigureServices(services =>
            {
                // 时钟注入（TD-1/?15）：UI 层统一走 TimeProvider，测试层可换 FakeTimeProvider
                services.AddSingleton<TimeProvider>(TimeProvider.System);

                // 存储 + 任务服务（开发文档 4、5）：同步事务层保证任务表与待发操作共用同一把写锁
                services.AddSingleton<JsonFileStore>();
                services.AddSingleton(sp => new Infrastructure.Sync.SyncTaskRepository(
                    sp.GetRequiredService<JsonFileStore>()));
                services.AddSingleton<ITodoStore>(sp => sp.GetRequiredService<Infrastructure.Sync.SyncTaskRepository>());
                // 节假日日历：用户 holidays.json 覆盖内置 2026/2027 数据（?3）；API 数据落盘缓存
                // holidays-cache.json + 按最后放假日期判断有效期（决策：节假日数据源 API 落盘缓存+有效期判断）
                services.AddSingleton(sp =>
                {
                    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "config");
                    var file = Path.Combine(dir, "holidays.json");
                    var cachePath = Path.Combine(dir, "holidays-cache.json");
                    return File.Exists(file)
                        ? new Core.Scheduling.HolidayCalendar(File.ReadAllText(file), cachePath: cachePath, clock: TimeProvider.System)
                        : new Core.Scheduling.HolidayCalendar(Core.Scheduling.HolidayCalendar.BuiltinJson, cachePath: cachePath, clock: TimeProvider.System);
                });
                services.AddSingleton(sp => new TodoService(
                    sp.GetRequiredService<ITodoStore>(),
                    sp.GetRequiredService<TimeProvider>(),
                    sp.GetRequiredService<SettingsStore>().Settings.SyncDeviceId,
                    sp.GetRequiredService<Core.Scheduling.HolidayCalendar>()));
                services.AddSingleton<ITodoService>(sp => sp.GetRequiredService<TodoService>()); // TombstonePruneService 依赖接口
                // 同步（INV-024）：全部协议/配对/发现/SSE/对账在 easyTodo.Sync；这里只映射设置与存储适配
                services.AddSingleton<TodoStoreSyncAdapter>();
                services.AddSingleton<ISyncTaskStore>(sp => sp.GetRequiredService<TodoStoreSyncAdapter>());
                services.AddSingleton<ISyncOperationStore>(sp => sp.GetRequiredService<TodoStoreSyncAdapter>());
                services.AddSingleton<SyncUiService>();
                services.AddSingleton<SyncClientBridge>();
                services.AddEasyTodoSync(sp =>
                {
                    var settings = sp.GetRequiredService<SettingsStore>().Settings;
                    var viewModel = sp.GetRequiredService<TaskListViewModel>();
                    var port = settings.SyncHostPort is >= 1 and <= 65535
                        ? settings.SyncHostPort
                        : SyncProtocol.DefaultHttpPort;
                    return new SyncOptions
                    {
                        Role = settings.Role,
                        Port = port,
                        HostUrl = string.IsNullOrWhiteSpace(settings.SyncHostUrl) ? null : settings.SyncHostUrl,
                        StoreId = string.IsNullOrWhiteSpace(settings.SyncStoreId) ? null : settings.SyncStoreId,
                        Token = string.IsNullOrWhiteSpace(settings.SyncToken) ? null : settings.SyncToken,
                        DeviceId = settings.SyncDeviceId,
                        DeviceName = string.IsNullOrWhiteSpace(settings.SyncDeviceName)
                            ? Environment.MachineName
                            : settings.SyncDeviceName.Trim(),
                        ManualDisconnect = settings.SyncManualDisconnect,
                        TaskStore = sp.GetRequiredService<ISyncTaskStore>(),
                        StatusChanged = viewModel.UpdateSyncStatus,
                        ServerStartFailed = ex =>
                            PublishErrorNotificationSafe(SyncServerFailure.Describe(ex, port), ex),
                    };
                });

                // 维护：启动 + 每 24h 物理清理 30 天墓碑（12.5）
                services.AddHostedService<TombstonePruneService>();

                // 提醒 / AI / 更新 / 组件可见性 / 设置
                services.AddSingleton<ReminderScheduler>();
                services.AddHostedService(sp => sp.GetRequiredService<ReminderScheduler>());
                services.AddSingleton<NotificationService>();
                services.AddSingleton<TrayIconService>();
                services.AddSingleton<HotkeyService>();
                services.AddSingleton<PageNavigationService>();
                services.AddSingleton<SettingsStore>();
                services.AddSingleton<AutoStartService>();
                services.AddSingleton<CanvasLayoutStore>();
                services.AddSingleton<ForegroundWatcher>();
                services.AddSingleton<DesktopZOrderService>();
                services.AddSingleton<WidgetVisibilityService>();
                services.AddSingleton<Ai.AiConfigFileService>();
                services.AddSingleton<Ai.AiModelListClient>();
                services.AddSingleton<Ai.AiTaskGenerator>();
                services.AddSingleton<UpdateService>();

                // ViewModel
                services.AddSingleton<TaskListViewModel>();
                services.AddSingleton<CalendarViewModel>();
                services.AddSingleton<CanvasViewModel>();
                services.AddSingleton<SettingsViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();

        _hostStatic = _host;
        _todo = _host.Services.GetRequiredService<Core.TodoService>();
        _host.Services.GetRequiredService<ITodoStore>().SaveFailed += (_, failure) =>
        {
            Log.Error(failure.Error, "任务保存失败，阶段 {Stage}，文件 {FilePath}，任务数 {TaskCount}",
                failure.Stage, failure.FilePath, failure.TaskCount);
            Dispatcher.BeginInvoke(() => ShowSaveFailure(failure));
        };
        // 先订阅再启动宿主，避免启动补偿扫描早于订阅而丢通知。
        var scheduler = _host.Services.GetRequiredService<ReminderScheduler>();
        var notifications = _host.Services.GetRequiredService<NotificationService>();
        _notifications = notifications;
        var appSettings = _host.Services.GetRequiredService<SettingsStore>();
        appSettings.EnsureSyncDeviceId(); // 稳定设备 GUID：首次启动生成，设备绑定与 LWW 平局使用
        _host.Services.GetRequiredService<AutoStartService>().Apply(appSettings.Settings.AutoStartEnabled);
        _host.Services.GetRequiredService<SyncClientBridge>(); // 先挂变更/网络转发，再启动同步引擎
        var clock = _host.Services.GetRequiredService<TimeProvider>();

        // 应用运行中到期：桌面右下角弹提醒；用户 5 分钟内未处理才补写通知中心（完成/延期跳过）
        scheduler.ReminderDue += task =>
            Dispatcher.Invoke(() =>
            {
                GetPopup().AddRange([task]);
                ScheduleDueNotification(task);
            });

        // 启动补偿：应用当时未运行，错过桌面提醒，直接写入通知中心
        scheduler.ReminderMissed += task =>
            Dispatcher.Invoke(() => PublishDueNotification(task));

        scheduler.TaskOverdue += task =>
            Dispatcher.Invoke(() => notifications.Publish(
                NotificationKind.Overdue,
                "待办逾期",
                task.Title,
                task.Id,
                $"{task.Id:N}@{task.DueAt:O}",
                new NotificationAction("完成待办", NotificationActionKind.CompleteTask),
                task.DueAt));

        scheduler.ScanFailed += message =>
            Dispatcher.Invoke(() => notifications.Publish(
                NotificationKind.ReminderScan,
                "提醒扫描异常",
                message,
                sourceKey: $"reminder-scan:{clock.GetLocalNow():yyyy-MM-dd}",
                action: new NotificationAction("重新扫描", NotificationActionKind.RescanReminders)));

        _notificationPruneTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromHours(1),
        };
        _notificationPruneTimer.Tick += (_, _) => notifications.PruneExpired();
        _notificationPruneTimer.Start();

        try
        {
            await _host.StartAsync();
        }
        catch (Exception ex)
        {
            // 宿主启动失败时窗口尚未创建，也要让用户看到原因（通知落盘，下次启动可在通知中心查看）
            Log.Error(ex, "应用宿主启动失败");
            PublishErrorNotificationSafe("软件启动失败，详情已写入运行日志", ex);
            MessageBox.Show($"easyTodo 启动失败：{ex.Message}", "easyTodo",
                MessageBoxButton.OK, MessageBoxImage.Error);
            RequestExit(ExitReason.UnhandledException);
            return;
        }
        Log.Information("应用宿主启动完成");

        _ = _host.Services.GetRequiredService<UpdateService>().CheckForUpdatesOnStartupAsync();

        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;

        // 托盘常驻（关主窗 = 隐藏，托盘「关闭软件」才结束进程）；主机角色附配对码菜单（§10.1）
        var syncUi = _host.Services.GetRequiredService<SyncUiService>();
        _host.Services.GetRequiredService<TrayIconService>().Initialize(
            ShowMainWindow,
            syncUi.IsHost ? () => syncUi.PairingCode : null,
            RestartApp,
            () => RequestExit(ExitReason.TrayClose));

        mainWindow.Show();

        // 桌面小组件（默认仅桌面显示，开发文档 11）
        _host.Services.GetRequiredService<WidgetVisibilityService>().Start();
    }

    private Views.ReminderPopupWindow GetPopup()
    {
        if (_popup is { IsLoaded: true }) return _popup;
        _popup = new Views.ReminderPopupWindow(
            _host!.Services.GetRequiredService<TodoService>(),
            _host.Services.GetRequiredService<ReminderScheduler>());
        return _popup;
    }

    /// <summary>弹窗显示后起 5 分钟计时；到点仍未完成/延期（提醒时刻未变化）才补写通知中心。</summary>
    private void ScheduleDueNotification(Core.Models.TodoTask task)
    {
        var key = ReminderNotifications.SourceKey(task);
        if (_pendingDueNotifications.ContainsKey(key)) return;
        var cancellation = new CancellationTokenSource();
        _pendingDueNotifications[key] = (task, cancellation);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(DueNotificationDelay.Delay, cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (!_pendingDueNotifications.Remove(key)) return;
                if (DueNotificationDelay.ShouldPublish(task, FindTask(task.Id))) PublishDueNotification(task);
            });
        });
    }

    private Core.Models.TodoTask? FindTask(Guid id) =>
        _todo?.All().FirstOrDefault(task => task.Id == id);

    /// <summary>退出前把尚未到点的到期提醒补写通知中心，避免未处理提醒丢失。</summary>
    private void FlushPendingDueNotifications()
    {
        foreach (var (task, cancellation) in _pendingDueNotifications.Values)
        {
            cancellation.Cancel();
            try
            {
                if (DueNotificationDelay.ShouldPublish(task, FindTask(task.Id))) PublishDueNotification(task);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "退出前补写到期通知失败");
            }
        }
        _pendingDueNotifications.Clear();
    }

    /// <summary>补写一条待办到期记录；同一提醒时刻经来源键去重。</summary>
    private void PublishDueNotification(Core.Models.TodoTask task)
    {
        var due = ReminderNotifications.Build(task);
        _notifications?.Publish(
            NotificationKind.TodoDue, due.Title, due.Message, task.Id, due.SourceKey, due.Action, due.OccurredAt);
    }

    /// <summary>托盘「重启软件」：拉起带 --restart 的新实例后退出当前进程。</summary>
    private void RestartApp()
    {
        try
        {
            var processPath = Environment.ProcessPath;
            if (processPath is null) return;
            var (fileName, arguments) = AppRestart.BuildCommand(processPath, Assembly.GetEntryAssembly()?.Location);
            Process.Start(new ProcessStartInfo(fileName, arguments) { UseShellExecute = true });
            RequestExit(ExitReason.TrayRestart);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "重启软件失败，保持当前实例运行");
        }
    }

    /// <summary>显示/隐藏主窗（窗口内与全局 app.show 热键）：隐藏或最小化时恢复，页面可见时收进托盘。</summary>
    public void ToggleMainWindow()
    {
        if (MainWindow is not { } window) return;
        if (!window.IsVisible || window.WindowState == WindowState.Minimized) ShowMainWindow();
        else window.Close();
    }

    /// <summary>唤回主窗（托盘菜单使用）：最小化态抬回 Normal，最大化态保持。</summary>
    public void ShowMainWindow()
    {
        if (MainWindow is not { } window) return;
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void PublishErrorNotification(string message, Exception? error = null)
    {
        try
        {
            _host?.Services.GetService<NotificationService>()?.Publish(
                NotificationKind.SoftwareError, "系统错误", message, detail: error?.ToString());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "错误通知写入失败");
        }
    }

    /// <summary>任意线程的安全入口：后台任务的未观察异常来自终结器线程，必须切回 UI 线程再发布。</summary>
    private void PublishErrorNotificationSafe(string message, Exception? error)
    {
        try
        {
            if (Dispatcher.HasShutdownStarted) return;
            if (Dispatcher.CheckAccess()) PublishErrorNotification(message, error);
            else Dispatcher.BeginInvoke(() => PublishErrorNotification(message, error));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "错误通知写入失败");
        }
    }

    private void ShowSaveFailure(Core.Abstractions.TaskSaveFailure failure)
    {
        if (_saveFailureOpen || IsExiting) return;
        _saveFailureOpen = true;
        try
        {
            PublishErrorNotification("任务保存失败，请先导出备份再关闭软件。", failure.Error);
            Views.SaveFailureDialog.Show(MainWindow, failure, _host?.Services.GetService<TimeProvider>());
        }
        finally
        {
            _saveFailureOpen = false;
        }
    }

    public void RequestExit(ExitReason reason = ExitReason.Unknown)
    {
        _exitReason = reason;
        IsExiting = true;
        Shutdown();
    }

    /// <summary>供更新等外部路径在进程结束前登记退出原因。</summary>
    internal void MarkExitReason(ExitReason reason) => _exitReason = reason;

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _exitReason = ExitReasonText.FromSessionEnding(e.ReasonSessionEnding);
        Log.Information("系统会话结束，应用即将退出，原因：{Reason}", ExitReasonText.Describe(_exitReason));
        // 关机/注销是系统正常结束会话，不作为崩溃处理。
        if (_sessionMarkerOwned) CrashLogRecovery.EndSession();
        base.OnSessionEnding(e);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        IsExiting = true;
        Log.Information("应用退出，退出原因：{Reason}，退出代码 {ExitCode}",
            ExitReasonText.Describe(_exitReason), e.ApplicationExitCode);
        try
        {
            _notificationPruneTimer?.Stop();
            FlushPendingDueNotifications();
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // 非持有线程释放（如 Shutdown 路径），忽略
            }
            _singleInstanceMutex?.Dispose();

            if (_host is not null)
            {
                await _host.StopAsync();
                _host.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "应用退出时清理失败");
        }
        finally
        {
            if (_sessionMarkerOwned) CrashLogRecovery.EndSession();
            AppLogging.Close();
        }

        base.OnExit(e);
    }
}
