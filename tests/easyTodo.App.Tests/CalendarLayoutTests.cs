using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using easyTodo.App;
using easyTodo.App.Ai;
using easyTodo.App.Infrastructure;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class CalendarLayoutTests
{
    [Theory]
    [InlineData(1200, 800)]
    [InlineData(1000, 650)]
    [InlineData(800, 600)]
    public void Six_week_month_fits_calendar_paper_without_scrollbar(int width, int height)
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Off;
            var dir = Path.Combine(Path.GetTempPath(), "easyTodo-calendar-layout-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldHost = hostField.GetValue(null);
            IHost? host = null;
            MainWindow? window = null;
            try
            {
                var taskPath = Path.Combine(dir, "tasks.json");
                File.WriteAllText(taskPath, LoadConvergence.SerializeFile([]));
                host = new HostBuilder()
                    .ConfigureServices(services =>
                    {
                        services.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero)));
                        services.AddSingleton<ITodoStore>(new JsonFileStore(taskPath));
                        services.AddSingleton<TodoService>();
                        services.AddSingleton(new NotificationService(Path.Combine(dir, "notifications.json")));
                        services.AddSingleton(new SettingsStore(Path.Combine(dir, "settings.json")));
                        services.AddSingleton(new CanvasLayoutStore(Path.Combine(dir, "canvas-layout.json")));
                        services.AddSingleton(new AiConfigFileService(Path.Combine(dir, "providers.json"), _ => new byte[32]));
                        services.AddSingleton<AiModelListClient>();
                        services.AddSingleton<SettingsViewModel>();
                        services.AddSingleton<AiTaskGenerator>();
                        services.AddSingleton<HotkeyService>();
                        services.AddSingleton<PageNavigationService>();
                        services.AddSingleton<TaskListViewModel>();
                        services.AddSingleton<CanvasViewModel>();
                        services.AddSingleton<MainWindow>();
                    })
                    .Build();
                hostField.SetValue(null, host);
                window = host.Services.GetRequiredService<MainWindow>();
                window.WindowState = WindowState.Normal;
                window.Width = width;
                window.Height = height;
                window.Left = -10000;
                window.Top = -10000;
                window.ShowActivated = false;
                window.Show();
                host.Services.GetRequiredService<TaskListViewModel>().SwitchView(SheetViewId.Calendar);
                window.UpdateLayout();

                var sheet = (SheetView)window.FindName("SheetCalendar");
                var bodyHost = (ContentControl)sheet.FindName("BodyHost");
                var scroll = (ScrollViewer)bodyHost.Content;
                var root = (Grid)scroll.Content;
                var grid = (UniformGrid)((Border)root.Children[1]).Child;
                var lastCell = (Border)grid.Children[^1];
                var bounds = lastCell.TransformToVisual(scroll).TransformBounds(
                    new Rect(0, 0, lastCell.ActualWidth, lastCell.ActualHeight));

                grid.Children.Count.ShouldBe(43);
                scroll.VerticalScrollBarVisibility.ShouldBe(ScrollBarVisibility.Disabled);
                scroll.ScrollableHeight.ShouldBe(0);
                bounds.Bottom.ShouldBeLessThanOrEqualTo(scroll.ActualHeight + .5);
                lastCell.ActualHeight.ShouldBeGreaterThan(25);
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                MainWindow.AnimationMode = previousMode;
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
