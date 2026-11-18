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

    /// <summary>退出标记：托盘「退出」后允许主窗真正关闭。</summary>
    public static bool IsExiting { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                // 存储 + 任务服务（开发文档 4、5）
                services.AddSingleton<ITodoStore, JsonFileStore>();
                services.AddSingleton<TodoService>();

                // 同步（角色为运行时配置：Settings.Role == host / client，开发文档 12.1；默认 client + 本机地址）
                services.AddSingleton(sp =>
                {
                    var settings = sp.GetRequiredService<SettingsStore>();
                    return new SyncOptions
                    {
                        Role = settings.Settings.Role,
                        HostUrl = "http://127.0.0.1:58080", // ? 主机地址配置 UI 未做（手编 settings.json 后接入）
                        DeviceId = Environment.MachineName,
                        StoreFactory = () => sp.GetRequiredService<ITodoStore>(),
                    };
                });
                services.AddTodoSyncServer(sp => sp.GetRequiredService<SyncOptions>());
                services.AddTodoSyncClient(sp => sp.GetRequiredService<SyncOptions>());

                // 提醒 / AI / 更新 / 组件可见性 / 设置
                services.AddSingleton<ReminderScheduler>();
                services.AddHostedService(sp => sp.GetRequiredService<ReminderScheduler>());
                services.AddSingleton<TrayIconService>();
                services.AddSingleton<SettingsStore>();
                services.AddSingleton<CanvasLayoutStore>();
                services.AddSingleton<ForegroundWatcher>();
                services.AddSingleton<WidgetVisibilityService>();
                services.AddSingleton<ToastService>();
                services.AddSingleton<Ai.AiConfigFileService>();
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

        await _host.StartAsync();

        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;

        // 托盘常驻（关主窗 = 隐藏，托盘「退出」才结束进程）
        _host.Services.GetRequiredService<TrayIconService>().Initialize(() =>
        {
            mainWindow.Show();
            mainWindow.WindowState = WindowState.Normal;
            mainWindow.Activate();
        });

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

    protected override async void OnExit(ExitEventArgs e)
    {
        IsExiting = true;
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
