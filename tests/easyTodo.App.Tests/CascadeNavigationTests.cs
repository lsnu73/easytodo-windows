using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using easyTodo.App;
using easyTodo.App.Ai;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using easyTodo.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class CascadeNavigationTests
{
    [Fact]
    public void Left_navigation_and_narrow_canvas_visibility_follow_cascade_state()
    {
        WpfTestRunner.Run(VerifyOnStaThread);
    }

    private static void VerifyOnStaThread()
    {
        var animationsEnabled = MainWindow.AnimationsEnabled;
        MainWindow.AnimationsEnabled = false;
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-cascade-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var hostField = typeof(App).GetField("_hostStatic", BindingFlags.Static | BindingFlags.NonPublic)!;
        var oldHost = hostField.GetValue(null);
        IHost? host = null;
        MainWindow? window = null;
        var wasExiting = App.IsExiting;
        try
        {
            var parentId = Guid.NewGuid();
            var childId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var parent = new TodoTask
            {
                Id = parentId,
                Title = "父任务",
                UpdatedAt = now,
                DeviceId = "test",
                DueAt = now.AddDays(1),
            };
            var child = new TodoTask
            {
                Id = childId,
                ParentTaskId = parentId,
                Kind = TaskKind.Step,
                Title = "子步骤",
                UpdatedAt = now,
                DeviceId = "test",
                DueAt = now.AddDays(2),
            };
            var taskPath = Path.Combine(dir, "tasks.json");
            File.WriteAllText(taskPath, LoadConvergence.SerializeFile([parent, child]));

            host = new HostBuilder()
                .ConfigureServices(services =>
                {
                    services.AddSingleton<TimeProvider>(TimeProvider.System);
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
            var vm = host.Services.GetRequiredService<TaskListViewModel>();
            window = host.Services.GetRequiredService<MainWindow>();
            window.WindowState = WindowState.Normal;
            window.Width = 1200;
            window.Height = 800;
            window.Left = -10000;
            window.Top = -10000;
            window.ShowActivated = false;
            window.Show();
            window.UpdateLayout();

            var day = (DaySheet)window.FindName("DayPaper");
            var detail = (DetailSheet)window.FindName("DetailPaper");
            var chain = (ChainCanvasSheet)window.FindName("ChainCanvasPaper");
            var node = (DetailSheet)window.FindName("NodePaper");

            vm.OpenDay(DateTime.Today);
            vm.OpenDetail(parentId);
            window.UpdateLayout();
            var dayLeft = (Button)day.FindName("LeftBtn");
            var detailLeft = (Button)detail.FindName("BackButton");
            dayLeft.Visibility.ShouldBe(Visibility.Visible);
            ((TextBlock)dayLeft.Content).Text.ShouldBe("← 今天");
            detailLeft.Visibility.ShouldBe(Visibility.Visible);
            ((TextBlock)detailLeft.Content).Text.ShouldBe("← 当日待办");
            dayLeft.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            vm.DayDate.ShouldBeNull();
            vm.Detail.ShouldBeNull();

            vm.OpenDay(DateTime.Today);
            vm.OpenDetail(parentId);
            window.UpdateLayout();
            detailLeft.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            vm.Detail.ShouldBeNull();
            vm.DayDate.ShouldNotBeNull();

            vm.OpenDetail(parentId);
            window.UpdateLayout();
            var canvasSwitch = (Button)detail.FindName("CanvasSwitchBtn");
            canvasSwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var chainLeft = (Button)chain.FindName("LeftBtn");
            chainLeft.Visibility.ShouldBe(Visibility.Visible);
            ((TextBlock)chainLeft.Content).Text.ShouldBe("← 当日待办");
            chainLeft.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            vm.Detail.ShouldBeNull();
            vm.DayDate.ShouldNotBeNull();
            vm.CloseDay();

            vm.OpenDetail(parentId);
            window.UpdateLayout();
            canvasSwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.Width = 600;
            window.Height = 800;
            window.UpdateLayout();
            PumpDispatcher();
            GetField<bool>(window, "_chainCanvasFront").ShouldBeTrue();
            chain.IsHitTestVisible.ShouldBeTrue();
            chain.Opacity.ShouldBe(1);
            detail.IsHitTestVisible.ShouldBeFalse();
            ((FrameworkElement)chain.FindName("HeaderHint")).Visibility.ShouldBe(Visibility.Collapsed);
            ((TextBlock)chain.FindName("PlaceText")).Text.ShouldBe("＋");
            ((TextBlock)chain.FindName("SwitchText")).Text.ShouldBe("⇄");
            ((TextBlock)chain.FindName("LeftText")).Text.ShouldBe("←");

            var chainSwitch = (Button)chain.FindName("SwitchBtn");
            chainSwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            detail.IsHitTestVisible.ShouldBeTrue();
            chain.IsHitTestVisible.ShouldBeFalse();

            window.Width = 1200;
            window.UpdateLayout();
            PumpDispatcher();
            vm.OpenNodeDetail(vm.Detail!, childId);
            window.UpdateLayout();
            var nodeBack = (Button)node.FindName("ComposeBack");
            ((TextBlock)nodeBack.Content).Text.ShouldBe("← 时间线");
            vm.CloseNodeDetail();
            canvasSwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            vm.OpenNodeDetail(vm.Detail!, childId);
            window.UpdateLayout();
            ((TextBlock)nodeBack.Content).Text.ShouldBe("← 画布");

            vm.SwitchView(SheetViewId.Tomorrow);
            GetField<bool>(window, "_chainCanvasFront").ShouldBeFalse();
            GetField<bool>(window, "_chainExpanded").ShouldBeFalse();
        }
        finally
        {
            typeof(App).GetProperty(nameof(App.IsExiting))!.SetValue(null, true);
            window?.Close();
            typeof(App).GetProperty(nameof(App.IsExiting))!.SetValue(null, wasExiting);
            host?.Dispose();
            hostField.SetValue(null, oldHost);
            MainWindow.AnimationsEnabled = animationsEnabled;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static void PumpDispatcher()
    {
        for (var i = 0; i < 4; i++)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }

    private static T GetField<T>(object target, string name)
    {
        var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        field.ShouldNotBeNull();
        return (T)field.GetValue(target)!;
    }
}
