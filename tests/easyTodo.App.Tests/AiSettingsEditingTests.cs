using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using easyTodo.App;
using easyTodo.App.Ai;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class AiSettingsEditingTests
{
    [Fact]
    public void Adding_items_and_toggling_params_preserves_ai_page_scroll_offset()
    {
        WpfTestRunner.Run(() =>
        {
            var previousAnimations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var dir = TempDir();
            Window? window = null;
            SettingsDocumentsOverlay? overlay = null;
            try
            {
                var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
                var config = new AiConfigFileService(Path.Combine(dir, "providers.json"), _ => new byte[32]);
                config.Load();
                var vm = new SettingsViewModel(settings, config);
                overlay = new SettingsDocumentsOverlay(vm, new HotkeyService(settings), new PageNavigationService(settings));
                window = new Window
                {
                    Width = 1089,
                    Height = 600,
                    Left = -10000,
                    Top = -10000,
                    ShowActivated = false,
                    Content = overlay,
                };
                window.Show();
                overlay.Open(new Point(600, 20));
                overlay.ShowCategory("ai").ShouldBeTrue();
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                Click(FindByTag(overlay, "ai-provider-toggle:a"));
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                Click(FindByTag(overlay, "ai-provider-advanced:a"));
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                for (var i = 0; i < 12; i++)
                {
                    Click(FindByTag(overlay, "ai-provider-param:add"));
                    window.UpdateLayout();
                    overlay.UpdateLayout();
                    PumpDispatcher();
                }
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();

                var front = GetField<FrameworkElement>(overlay, "_frontDoc");
                var frontHost = GetField<ContentControl>(front, "BodyHost");
                var frontScroll = (ScrollViewer)frontHost.Content;
                frontScroll.ScrollableHeight.ShouldBeGreaterThan(0);
                frontScroll.ScrollToEnd();
                PumpDispatcher();
                var offset = frontScroll.VerticalOffset;
                offset.ShouldBeGreaterThan(0);

                Click(FindByTag(overlay, "ai-provider-param:toggle:0"));
                PumpDispatcher();
                frontScroll = (ScrollViewer)frontHost.Content;
                frontScroll.VerticalOffset.ShouldBe(offset, 2);

                Click(FindByTag(overlay, "ai-provider-param:add"));
                PumpDispatcher();
                frontScroll = (ScrollViewer)frontHost.Content;
                frontScroll.VerticalOffset.ShouldBe(offset, 2);

                Click(FindByTag(overlay, "ai-model-edit:m1"));
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                var detail = GetField<FrameworkElement>(overlay, "_aiDetailDoc");
                var detailHost = GetField<ContentControl>(detail, "BodyHost");
                for (var i = 0; i < 12; i++)
                {
                    Click(FindByTag(detail, "ai-model-param:add"));
                    window.UpdateLayout();
                    overlay.UpdateLayout();
                    PumpDispatcher();
                }
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                var detailScroll = (ScrollViewer)detailHost.Content;
                detailScroll.ScrollableHeight.ShouldBeGreaterThan(0);
                detailScroll.ScrollToEnd();
                PumpDispatcher();
                var detailOffset = detailScroll.VerticalOffset;
                detailOffset.ShouldBeGreaterThan(0);

                Click(FindByTag(detail, "ai-model-level:add"));
                PumpDispatcher();
                detailScroll = (ScrollViewer)detailHost.Content;
                detailScroll.VerticalOffset.ShouldBe(detailOffset, 2);

                Click(FindByTag(detail, "ai-model-param:toggle:0"));
                PumpDispatcher();
                detailScroll = (ScrollViewer)detailHost.Content;
                detailScroll.VerticalOffset.ShouldBe(detailOffset, 2);
            }
            finally
            {
                window?.Close();
                if (overlay?.IsOpen == true) overlay.Close();
                MainWindow.AnimationsEnabled = previousAnimations;
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void Model_and_parameter_delete_actions_require_a_second_click()
    {
        WpfTestRunner.Run(() =>
        {
            var previousAnimations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var dir = TempDir();
            Window? window = null;
            SettingsDocumentsOverlay? overlay = null;
            try
            {
                var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
                var config = new AiConfigFileService(Path.Combine(dir, "providers.json"), _ => new byte[32]);
                config.Load();
                var vm = new SettingsViewModel(settings, config);
                overlay = new SettingsDocumentsOverlay(vm, new HotkeyService(settings), new PageNavigationService(settings));
                window = new Window
                {
                    Width = 1089,
                    Height = 900,
                    Left = -10000,
                    Top = -10000,
                    ShowActivated = false,
                    Content = overlay,
                };
                window.Show();
                overlay.Open(new Point(600, 20));
                overlay.ShowCategory("ai").ShouldBeTrue();
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                Click(FindByTag(overlay, "ai-provider-toggle:a"));
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();

                var providerDelete = (Button)FindByTag(overlay, "ai-provider-delete:a");
                providerDelete.Content.ShouldBe("删除");
                Click(providerDelete);
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                ((Button)FindByTag(overlay, "ai-provider-delete:a")).Content.ShouldBe("再点删除");
                vm.AiProviders.ShouldNotBeEmpty();

                Click(FindByTag(overlay, "ai-model-edit:m1"));
                window.UpdateLayout();
                overlay.UpdateLayout();
                var detail = GetField<FrameworkElement>(overlay, "_aiDetailDoc");
                var paramDelete = (Button)FindByTag(detail, "ai-model-param:remove:0");
                paramDelete.Content.ShouldBe("删除");
                Click(paramDelete);
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                ((Button)FindByTag(detail, "ai-model-param:remove:0")).Content.ShouldBe("再点删除");
                vm.AiModelParamDrafts.Count.ShouldBe(1);
                Click(FindByTag(detail, "ai-model-param:remove:0"));
                vm.AiModelParamDrafts.ShouldBeEmpty();

                Click(FindByTag(detail, "ai-model-back"));
                window.UpdateLayout();
                overlay.UpdateLayout();
                var modelDelete = (Button)FindByTag(overlay, "ai-model-delete:m1");
                modelDelete.Content.ShouldBe("删除");
                Click(modelDelete);
                window.UpdateLayout();
                overlay.UpdateLayout();
                PumpDispatcher();
                ((Button)FindByTag(overlay, "ai-model-delete:m1")).Content.ShouldBe("再点删除");
                vm.AiModels.ShouldNotBeEmpty();
                Click(FindByTag(overlay, "ai-model-delete:m1"));
                vm.AiModels.ShouldBeEmpty();
            }
            finally
            {
                window?.Close();
                if (overlay?.IsOpen == true) overlay.Close();
                MainWindow.AnimationsEnabled = previousAnimations;
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-editing-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "providers.json"), """
            { "activeVendorId": "a", "vendors": [{
              "id": "a", "label": "厂商 A", "baseUrl": "https://a.test/v1", "defaultModelId": "m1",
              "models": [{ "id": "m1", "label": "模型一", "staticParams": [{ "key": "temperature", "value": 0.2, "enabled": true }] }]
            }] }
            """);
        return dir;
    }

    private static FrameworkElement FindByTag(DependencyObject root, string tag) =>
        Descendants<FrameworkElement>(root).Single(element => Equals(element.Tag, tag));

    private static void Click(FrameworkElement element)
    {
        if (element is Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return;
        }
        element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
        });
    }

    private static T GetField<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target)!;

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void PumpDispatcher()
    {
        for (var i = 0; i < 3; i++)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }
}
