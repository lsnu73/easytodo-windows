using System.Windows;
using easyTodo.App.ViewModels;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Storage;
using easyTodo.App.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace easyTodo.App;

/// <summary>
/// 应用入口：Host 组装（开发文档 3.3）。
/// </summary>
public partial class App : Application
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                // 存储 + 任务服务（开发文档 4、5）
                services.AddSingleton<ITodoStore, JsonFileStore>();
                services.AddSingleton<TodoService>();

                // 同步（角色为运行时配置：Settings.Role == Host / Client，第 12 章实现）
                // services.AddTodoSyncServer(new SyncOptions());
                // services.AddTodoSyncClient(new SyncOptions());

                // 提醒 / AI / 更新 / 组件可见性
                services.AddHostedService<ReminderScheduler>();
                services.AddSingleton<AiTaskGenerator>();
                services.AddSingleton<UpdateService>();
                services.AddSingleton<WidgetVisibilityService>();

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
        mainWindow.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
