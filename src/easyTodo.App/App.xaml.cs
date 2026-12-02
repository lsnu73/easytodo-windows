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
    private Mutex? _singleInstanceMutex;
    private bool _saveFailureOpen;
    private DispatcherTimer? _notificationPruneTimer;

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
            PublishErrorNotification("界面操作遇到错误，详情已写入运行日志", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Fatal(e.ExceptionObject as Exception, "AppDomain 未捕获异常，终止={IsTerminating}", e.IsTerminating);
            PublishErrorNotification("软件发生严重错误，详情已写入运行日志", e.ExceptionObject as Exception);
        };

        // 单实例保护：数据目录共用同一份 json，双开会双写竞态（TD-3）
        _singleInstanceMutex = new Mutex(true, @"Local\easyTodo-single-instance", out var isNew);
        if (!isNew)
        {
            Log.Warning("检测到已有 easyTodo 实例，本次启动退出");
            MessageBox.Show("easyTodo 已在运行（请从托盘图标找回窗口）。", "easyTodo",
                MessageBoxButton.OK, MessageBoxImage.Information);
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            AppLogging.Close();
            Shutdown();
            return;
        }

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
                    return new SyncOptions
                    {
                        Role = settings.Role,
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
                services.AddSingleton<CanvasLayoutStore>();
                services.AddSingleton<ForegroundWatcher>();
                services.AddSingleton<WidgetVisibilityService>();
                services.AddSingleton<ToastService>();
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
        _host.Services.GetRequiredService<ITodoStore>().SaveFailed += (_, failure) =>
        {
            Log.Error(failure.Error, "任务保存失败，阶段 {Stage}，文件 {FilePath}，任务数 {TaskCount}",
                failure.Stage, failure.FilePath, failure.TaskCount);
            Dispatcher.BeginInvoke(() => ShowSaveFailure(failure));
        };
        // 先订阅再启动宿主，避免启动补偿扫描早于订阅而丢通知。
        var scheduler = _host.Services.GetRequiredService<ReminderScheduler>();
        var toast = _host.Services.GetRequiredService<ToastService>();
        var notifications = _host.Services.GetRequiredService<NotificationService>();
        var appSettings = _host.Services.GetRequiredService<SettingsStore>();
        appSettings.EnsureSyncDeviceId(); // 稳定设备 GUID：首次启动生成，设备绑定与 LWW 平局使用
        _host.Services.GetRequiredService<SyncClientBridge>(); // 先挂变更/网络转发，再启动同步引擎
        var clock = _host.Services.GetRequiredService<TimeProvider>();

        scheduler.ReminderDue += task =>
            Dispatcher.Invoke(() =>
            {
                var notification = notifications.Publish(
                    NotificationKind.TodoDue,
                    "待办到期",
                    task.Title,
                    task.Id,
                    $"{task.Id:N}@{task.ReminderAt:O}",
                    new NotificationAction("查看代办", NotificationActionKind.OpenTask));
                if (!appSettings.Settings.NotificationsShowImmediately) return;
                if (notification is not null) notifications.MarkRead(notification.Id);
                toast.ShowReminder(task.Title, task.Id);
                GetPopup().AddRange([task]);
            });

        scheduler.TaskOverdue += task =>
            Dispatcher.Invoke(() => notifications.Publish(
                NotificationKind.Overdue,
                "待办逾期",
                $"{task.Title}{Views.NotificationEnvelope.OverdueMessageTail}",
                task.Id,
                $"{task.Id:N}@{task.DueAt:O}",
                new NotificationAction("完成代办", NotificationActionKind.CompleteTask),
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

        await _host.StartAsync();
        Log.Information("应用宿主启动完成");

        _ = _host.Services.GetRequiredService<UpdateService>().CheckForUpdatesOnStartupAsync();

        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;

        // 托盘常驻（关主窗 = 隐藏，托盘「退出」才结束进程）；主机角色附配对码与设备撤销菜单（§10.1）
        var syncUi = _host.Services.GetRequiredService<SyncUiService>();
        _host.Services.GetRequiredService<TrayIconService>().Initialize(
            ShowMainWindow,
            syncUi.IsHost ? () => syncUi.PairingCode : null,
            syncUi.IsHost ? syncUi.RegeneratePairingCode : null,
            syncUi.IsHost ? () => syncUi.RevokeAllDevices() : null,
            ShowTestReminder,
            ShowTestNotification);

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

    /// <summary>托盘「测试提醒」：用未落库的演示任务手动弹一封信封通知（预览版式与交互；
    /// 演示任务不进存储，对它点 完成/延期 只有动画反馈，不写数据）。</summary>
    private void ShowTestReminder()
    {
        Dispatcher.Invoke(() =>
        {
            var demo = new Core.Models.TodoTask
            {
                Id = Guid.NewGuid(),
                Title = "测试提醒（预览信封通知）",
                DeviceId = Environment.MachineName,
                ReminderAt = TimeProvider.System.GetLocalNow(),
            };
            GetPopup().AddRange([demo]);
        });
    }

    private void ShowTestNotification()
    {
        Dispatcher.Invoke(() =>
        {
            ShowMainWindow();
            var timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(150),
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                var item = _host?.Services.GetService<NotificationService>()?.Publish(
                    NotificationKind.TodoDue,
                    "测试提醒（预览信封通知）",
                    "这是一条测试通知，用于预览航空信封通知中心。");
                if (item is not null && MainWindow is easyTodo.App.MainWindow main)
                    main.ShowNotificationToast(item);
            };
            timer.Start();
        });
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

    public void RequestExit()
    {
        IsExiting = true;
        Shutdown();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        IsExiting = true;
        Log.Information("应用退出");
        try
        {
            _notificationPruneTimer?.Stop();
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
            AppLogging.Close();
        }

        base.OnExit(e);
    }
}
