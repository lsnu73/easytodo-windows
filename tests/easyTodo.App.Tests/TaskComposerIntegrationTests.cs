using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using easyTodo.App;
using easyTodo.App.Ai;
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
public sealed class TaskComposerIntegrationTests
{
    [Fact]
    public void Empty_list_shows_configured_hint_and_space_opens_composer()
    {
        WpfTestRunner.Run(() =>
        {
            var animationsEnabled = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var dir = Path.Combine(Path.GetTempPath(), "easyTodo-composer-integration", Guid.NewGuid().ToString("N"));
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
                window = host.Services.GetRequiredService<MainWindow>();
                window.WindowState = WindowState.Normal;
                window.Width = 1200;
                window.Height = 800;
                window.Left = -10000;
                window.Top = -10000;
                window.ShowActivated = false;
                window.Show();
                window.UpdateLayout();

                var sheet = (SheetView)window.FindName("SheetToday");
                var footer = (ContentControl)sheet.FindName("FooterHost");
                footer.Content.ShouldBeNull();
                window.FindName("HintBar").ShouldBeNull();
                if (Environment.GetEnvironmentVariable("EASYTODO_COMPOSER_PREVIEW") == "1")
                {
                    var bitmap = new RenderTargetBitmap((int)sheet.ActualWidth, (int)sheet.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(sheet);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(Path.Combine(Path.GetTempPath(), "easyTodo-composer-shortcut.png"));
                    encoder.Save(stream);
                }

                var vm = host.Services.GetRequiredService<TaskListViewModel>();
                foreach (var view in new[]
                         {
                             SheetViewId.Today, SheetViewId.Tomorrow, SheetViewId.Week, SheetViewId.Undated,
                         })
                {
                    vm.SwitchView(view);
                    window.UpdateLayout();
                    sheet = view switch
                    {
                        SheetViewId.Today => (SheetView)window.FindName("SheetToday"),
                        SheetViewId.Tomorrow => (SheetView)window.FindName("SheetTomorrow"),
                        SheetViewId.Week => (SheetView)window.FindName("SheetWeek"),
                        _ => (SheetView)window.FindName("SheetUndated"),
                    };
                    var shortcut = Descendants<Button>(sheet).Single(button => Equals(button.Tag, "task-composer-shortcut"));
                    shortcut.Content.ShouldBe("空格");
                    ((FrameworkElement)shortcut.Parent).Height.ShouldBe(42);
                    Descendants<TextBlock>(sheet).Any(text => text.Text == "按下").ShouldBeTrue();
                    Descendants<TextBlock>(sheet).Any(text => text.Text == "添加代办").ShouldBeTrue();

                    var loopComposer = (TaskComposerOverlay)window.FindName("TaskComposer");
                    loopComposer.IsOpen.ShouldBeFalse();
                    shortcut.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    loopComposer.IsOpen.ShouldBeTrue();
                    loopComposer.Close();
                }

                vm.SwitchView(SheetViewId.Today);
                window.UpdateLayout();
                sheet = (SheetView)window.FindName("SheetToday");
                var composer = (TaskComposerOverlay)window.FindName("TaskComposer");
                composer.IsOpen.ShouldBeFalse();
                Keyboard.ClearFocus();
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Space)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent,
                };
                window.RaiseEvent(args);

                args.Handled.ShouldBeTrue();
                composer.IsOpen.ShouldBeTrue();
                ((TextBox)composer.FindName("TitleInput")).Text = "准备分享会";
                ((Button)composer.FindName("TimeFieldButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var timePopup = (Popup)composer.FindName("TimePickerPopup");
                (timePopup.Placement is PlacementMode.Bottom or PlacementMode.Top).ShouldBeTrue();
                timePopup.VerticalOffset.ShouldBe(6);

                composer.Close();
                var root = (Grid)window.FindName("RootGrid");
                Keyboard.FocusedElement.ShouldBeSameAs(root);
                root.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                });
                Keyboard.FocusedElement.ShouldBeSameAs(root);
                var reopenArgs = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Space)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent,
                };
                window.RaiseEvent(reopenArgs);
                reopenArgs.Handled.ShouldBeTrue();
                composer.IsOpen.ShouldBeTrue();
                composer.Close();

                vm.SwitchView(SheetViewId.Canvas);
                window.UpdateLayout();
                var canvasArgs = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Space)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent,
                };
                window.RaiseEvent(canvasArgs);

                canvasArgs.Handled.ShouldBeTrue();
                typeof(MainWindow).GetField("_canvasPickerOpen", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window).ShouldBe(true);
            }
            finally
            {
                window?.Close();
                host?.Dispose();
                hostField.SetValue(null, oldHost);
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                MainWindow.AnimationsEnabled = animationsEnabled;
            }
        });
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
