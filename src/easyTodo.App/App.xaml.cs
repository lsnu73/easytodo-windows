using System.Windows;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Storage;
using easyTodo.Core.Sync;
using easyTodo.SyncServer;
using easyTodo.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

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

    /// <summary>退出标记：托盘「退出」后允许主窗真正关闭。</summary>
    public static bool IsExiting { get; private set; }

    private static IHost? _hostStatic;

    /// <summary>DI 根（设置窗 / AI 入口等 UI 延迟取服务用）。</summary>
    public static IServiceProvider Services => _hostStatic!.Services;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Views.ToolTipHint.Initialize();

        // 全局异常日志（安全网，保留）：UI 线程与 AppDomain 级未捕获异常全量落盘 widget.log
        // （复用组件诊断通道）。Handled=true 记录后保活——曾实锤定位「记下飞纸条 TransformToVisual
        // 不共享共同的上级」崩溃（2026-11-21），保留兜底防止未捕获异常静默杀进程。
        DispatcherUnhandledException += (_, e) =>
        {
            WidgetLog.Write($"CRASH(UI) {e.Exception.GetType().Name}: {e.Exception.Message}\n{e.Exception.StackTrace}");
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WidgetLog.Write($"CRASH(AppDomain, terminating={e.IsTerminating}) {e.ExceptionObject}");

        // 单实例保护：数据目录共用同一份 json，双开会双写竞态（TD-3）
        _singleInstanceMutex = new Mutex(true, @"Local\easyTodo-single-instance", out var isNew);
        if (!isNew)
        {
            MessageBox.Show("easyTodo 已在运行（请从托盘图标找回窗口）。", "easyTodo",
                MessageBoxButton.OK, MessageBoxImage.Information);
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown();
            return;
        }

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                // 时钟注入（TD-1/?15）：UI 层统一走 TimeProvider，测试层可换 FakeTimeProvider
                services.AddSingleton<TimeProvider>(TimeProvider.System);

                // 存储 + 任务服务（开发文档 4、5）
                services.AddSingleton<ITodoStore, JsonFileStore>();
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
                services.AddSingleton<TodoService>();
                services.AddSingleton<ITodoService>(sp => sp.GetRequiredService<TodoService>()); // TombstonePruneService 依赖接口
                // 同步（角色为运行时配置：Settings.Role == host / client，开发文档 12.1；默认 client + 本机地址）
                services.AddSingleton(sp =>
                {
                    var settings = sp.GetRequiredService<SettingsStore>();
                    return new SyncOptions
                    {
                        Role = settings.Settings.Role,
                        HostUrl = string.IsNullOrWhiteSpace(settings.Settings.SyncHostUrl)
                            ? "http://127.0.0.1:58080"
                            : settings.Settings.SyncHostUrl,
                        Token = string.IsNullOrWhiteSpace(settings.Settings.SyncToken) ? null : settings.Settings.SyncToken,
                        DeviceId = Environment.MachineName,
                        StoreFactory = () => sp.GetRequiredService<ITodoStore>(),
                    };
                });
                services.AddTodoSyncServer(sp => sp.GetRequiredService<SyncOptions>());
                services.AddTodoSyncClient(sp => sp.GetRequiredService<SyncOptions>());

                // 维护：启动 + 每 24h 物理清理 30 天墓碑（12.5）
                services.AddHostedService<TombstonePruneService>();

                // 提醒 / AI / 更新 / 组件可见性 / 设置
                services.AddSingleton<ReminderScheduler>();
                services.AddHostedService(sp => sp.GetRequiredService<ReminderScheduler>());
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
            Dispatcher.BeginInvoke(() => ShowSaveFailure(failure));
        await _host.StartAsync();

        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;

        // 托盘常驻（关主窗 = 隐藏，托盘「退出」才结束进程）；主机角色附配对码菜单（12.2-3）
        var syncServer = _host.Services.GetServices<IHostedService>().OfType<SyncServerHostedService>().FirstOrDefault();
        _host.Services.GetRequiredService<TrayIconService>().Initialize(ShowMainWindow, syncServer?.PairingCode, ShowTestReminder);

        // mDNS（12.2-1）：主机注册广告；客户端扫描自动填默认地址（未手编 SyncHostUrl 时）
        if (syncServer is not null)
        {
            var advertiser = new easyTodo.Client.Discovery.MdnsAdvertiser();
            advertiser.Start(Environment.MachineName, 58080);
        }
        else
        {
            var discovery = new easyTodo.Client.Discovery.MdnsDiscovery();
            discovery.HostFound += (deviceId, ip, port) => Console.WriteLine($"[easyTodo][mdns] 发现主机 {deviceId} → {ip}:{port}");
            discovery.Start();
        }

        // 到期提醒 → 应用内弹窗 + 系统 Toast（绿色版自动降级，开发文档 10.2）
        var scheduler = _host.Services.GetRequiredService<ReminderScheduler>();
        var toast = _host.Services.GetRequiredService<ToastService>();
        
        scheduler.ReminderDue += task =>
            Dispatcher.Invoke(() =>
            {
                toast.ShowReminder(task.Title, task.Id);
                GetPopup().AddRange([task]);
            });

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

    private void ShowSaveFailure(Core.Abstractions.TaskSaveFailure failure)
    {
        if (_saveFailureOpen || IsExiting) return;
        _saveFailureOpen = true;
        try
        {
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

        base.OnExit(e);
    }
}
