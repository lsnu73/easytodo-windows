using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using easyTodo.App;
using easyTodo.App.Ai;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class SettingsDocumentStyleTests
{
    [Fact]
    public void Preview_skeleton_widths_are_deterministic_and_within_page()
    {
        var widths = SettingsDocumentsOverlay.PreviewSkeletonWidths(550);
        widths.Length.ShouldBe(4);
        widths.ShouldBe([550 * .72, 550 * .58, 550 * .66, 550 * .40]);
        widths.ShouldAllBe(width => width > 0 && width <= 550);
        SettingsDocumentsOverlay.PreviewSkeletonWidths(10)
            .ShouldBe([120 * .72, 120 * .58, 120 * .66, 120 * .40]);
        SettingsDocumentsOverlay.PreviewSkeletonWidths(550).ShouldBe(widths);
    }

    [Fact]
    public void Settings_documents_keep_real_categories_and_use_archive_paper_structure()
    {
        WpfTestRunner.Run(() =>
        {
            var animations = MainWindow.AnimationsEnabled;
            MainWindow.AnimationsEnabled = false;
            var dir = Path.Combine(Path.GetTempPath(), "easyTodo-settings-style-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            Window? window = null;
            SettingsDocumentsOverlay? overlay = null;
            try
            {
                var settingsPath = Path.Combine(dir, "settings.json");
                var settings = new SettingsStore(settingsPath);
                var aiConfig = new AiConfigFileService(Path.Combine(dir, "providers.json"), _ => new byte[32]);
                var vm = new SettingsViewModel(settings, aiConfig);
                overlay = new SettingsDocumentsOverlay(vm, new HotkeyService(settings), new PageNavigationService(settings));
                window = new Window
                {
                    Width = 1089,
                    Height = 1129,
                    Left = -10000,
                    Top = -10000,
                    ShowActivated = false,
                    Content = overlay,
                };
                window.Show();
                overlay.Open(new Point(600, 20));

                var docs = ((System.Collections.IEnumerable)GetField<object>(overlay, "_docs"))
                    .Cast<FrameworkElement>().ToList();
                docs.Select(doc => GetField<SettingsCategory>(doc, "Category").Key).ToArray()
                    .ShouldBe(new[] { "sync", "widget", "ai", "hotkey", "about" });
                var punchBands = Descendants<FrameworkElement>(overlay)
                    .Where(element => Equals(element.Tag, "settings-punch-band")).ToArray();
                punchBands.Length.ShouldBe(6);
                foreach (var band in punchBands)
                {
                    var grid = (Grid)band;
                    grid.RowDefinitions.Count.ShouldBe(4);
                    grid.Children.OfType<System.Windows.Shapes.Ellipse>().Count().ShouldBe(4);
                }
                Descendants<FrameworkElement>(overlay).Count(element => Equals(element.Tag, "settings-archive-tab")).ShouldBe(6);
                Descendants<FrameworkElement>(overlay).Count(element => Equals(element.Tag, "settings-paperclip")).ShouldBe(6);
                Descendants<FrameworkElement>(overlay).Count(element => Equals(element.Tag, "settings-archive-meta")).ShouldBe(6);
                foreach (var doc in docs)
                {
                    doc.Opacity.ShouldBe(1);
                    GetField<double>(doc, "SlotOpacity").ShouldBe(1);
                    var background = (LinearGradientBrush)((Border)doc).Background;
                    background.GradientStops.All(stop => stop.Color.A == 255).ShouldBeTrue();
                }

                var front = GetField<FrameworkElement>(overlay, "_frontDoc");
                GetField<SettingsCategory>(front, "Category").Key.ShouldBe("sync");
                GetField<SettingsCategory>(front, "Category").Title.ShouldBe("同步连接");
                var syncBody = (FrameworkElement)GetField<ContentControl>(front, "BodyHost").Content;
                Descendants<FrameworkElement>(syncBody).Count(element => Equals(element.Tag, "settings-form-row")).ShouldBe(6);
                Descendants<FrameworkElement>(syncBody).Count(element => Equals(element.Tag, "settings-form-key")).ShouldBe(6);
                Descendants<FrameworkElement>(syncBody).Count(element => Equals(element.Tag, "settings-form-value")).ShouldBe(7);
                Descendants<TextBlock>(syncBody).Any(text => text.Text == "主机：其他设备连接到本机。").ShouldBeTrue();
                Descendants<TextBlock>(syncBody).Any(text => text.Text == "客户端：连接主机。").ShouldBeTrue();
                Descendants<TextBlock>(syncBody).Any(text => text.Text == "修改后需重启应用。").ShouldBeFalse();
                Descendants<TextBlock>(syncBody).Any(text => text.Text == "本机 IP").ShouldBeTrue();
                var roleDescriptions = Descendants<Border>(syncBody)
                    .Where(border => Equals(border.Tag, "settings-role-description")).ToArray();
                roleDescriptions.Length.ShouldBe(2);
                roleDescriptions.ShouldAllBe(border => Grid.GetColumn(border) == 1);
                var roleValue = Descendants<Border>(syncBody).First(border => Equals(border.Tag, "settings-form-value") && Grid.GetColumn(border) == 2);
                Descendants<TextBlock>(syncBody).Any(text => text.Text == "?").ShouldBeFalse();
                foreach (var doc in docs.Where(doc => !ReferenceEquals(doc, front)))
                {
                    GetField<FrameworkElement>(doc, "FrameDecoration").Visibility.ShouldBe(Visibility.Collapsed);
                    GetField<FrameworkElement>(doc, "PunchBand").Visibility.ShouldBe(Visibility.Visible);
                    GetField<FrameworkElement>(doc, "ArchiveTab").Visibility.ShouldBe(Visibility.Collapsed);
                    GetField<FrameworkElement>(doc, "Paperclip").Visibility.ShouldBe(Visibility.Collapsed);
                    GetField<StackPanel>(doc, "PreviewSkeleton").Visibility.ShouldBe(Visibility.Visible);
                }
                GetField<FrameworkElement>(front, "FrameDecoration").Visibility.ShouldBe(Visibility.Visible);
                GetField<FrameworkElement>(front, "PunchBand").Visibility.ShouldBe(Visibility.Visible);

                window.UpdateLayout();
                overlay.UpdateLayout();
                roleDescriptions[0].ActualWidth.ShouldBeGreaterThan(80);
                roleValue.ActualWidth.ShouldBeGreaterThan(80);
                overlay.ShowCategory("widget").ShouldBeTrue();
                window.UpdateLayout();
                overlay.UpdateLayout();
                front = GetField<FrameworkElement>(overlay, "_frontDoc");
                GetField<SettingsCategory>(front, "Category").Key.ShouldBe("widget");
                var widgetBody = (FrameworkElement)GetField<ContentControl>(front, "BodyHost").Content;
                var widgetToggles = Descendants<Button>(widgetBody)
                    .Where(button => Equals(button.Tag, "settings-toggle-button")).ToArray();
                widgetToggles.Length.ShouldBe(2);
                widgetToggles.ShouldAllBe(button => button.ActualWidth > 0 && button.ActualHeight > 0 && button.IsVisible && button.Opacity == 1);
                var widgetAction = (Border)widgetToggles[0].Parent;
                var widgetRow = (Border)((Grid)widgetAction.Parent).Parent;
                widgetAction.ActualWidth.ShouldBeGreaterThan(80);
                widgetAction.ActualHeight.ShouldBeGreaterThan(40);
                widgetAction.Child.ShouldBeSameAs(widgetToggles[0]);
                widgetToggles[0].TranslatePoint(new Point(widgetToggles[0].ActualWidth, widgetToggles[0].ActualHeight), widgetAction).X.ShouldBeLessThanOrEqualTo(widgetAction.ActualWidth + .5);
                var widgetHost = GetField<ContentControl>(front, "BodyHost");
                widgetToggles[0].TranslatePoint(new Point(widgetToggles[0].ActualWidth, 0), widgetHost).X.ShouldBeLessThanOrEqualTo(widgetHost.ActualWidth + .5);
                widgetAction.TranslatePoint(new Point(widgetAction.ActualWidth, 0), front).X.ShouldBeLessThanOrEqualTo(front.ActualWidth + .5);
                widgetRow.ActualWidth.ShouldBeGreaterThan(0);
                Descendants<TextBlock>(widgetBody).Any(text => text.Text == "关闭后桌面组件完全停用").ShouldBeTrue();
                Descendants<TextBlock>(widgetBody).Any(text => text.Text == "开启：所有应用前台都显示；关闭：仅在桌面显示").ShouldBeTrue();
                var longTitle = Descendants<TextBlock>(widgetBody).Single(text => text.Text == "在其他应用中显示");
                longTitle.TextTrimming.ShouldBe(TextTrimming.CharacterEllipsis);
                longTitle.ToolTip.ShouldBe("在其他应用中显示");
                var visibleButtons = Descendants<Button>(overlay).Where(button => button.IsVisible).ToArray();
                visibleButtons.ShouldNotBeEmpty();
                foreach (var button in visibleButtons)
                {
                    button.ApplyTemplate();
                    button.BorderThickness.ShouldBe(new Thickness(1.5));
                    button.FontWeight.ShouldBe(FontWeights.Normal);
                    var chrome = (Border)button.Template!.FindName("Chrome", button);
                    chrome.CornerRadius.ShouldBe(new CornerRadius(2));
                }
                if (Environment.GetEnvironmentVariable("EASYTODO_SETTINGS_PREVIEW") == "1")
                {
                    SavePreview(front, "easyTodo-settings-widget-preview.png");
                    SavePreview(widgetAction, "easyTodo-settings-toggle-action-preview.png");
                    SavePreview(widgetToggles[0], "easyTodo-settings-toggle-button-preview.png");
                    SavePreview(window, "easyTodo-settings-window-preview.png");
                }
                widgetToggles[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                vm.WidgetEnabled.ShouldBeFalse();
                new SettingsStore(settingsPath).Settings.WidgetEnabled.ShouldBeFalse();

                overlay.ShowCategory("about").ShouldBeTrue();
                window.UpdateLayout();
                overlay.UpdateLayout();
                front = GetField<FrameworkElement>(overlay, "_frontDoc");
                var aboutBody = (FrameworkElement)GetField<ContentControl>(front, "BodyHost").Content;
                var aboutToggles = Descendants<Button>(aboutBody)
                    .Where(button => Equals(button.Tag, "settings-toggle-button")).ToArray();
                aboutToggles.Length.ShouldBe(3); // 即时弹出 + 自动检查更新 + 开机自启动
                var toggle = aboutToggles[0];
                toggle.Content.ShouldBe("已启用");
                var enabledColor = ((SolidColorBrush)toggle.Background).Color;
                var enabledBorder = ((SolidColorBrush)toggle.BorderBrush).Color;
                enabledColor.ShouldBe(Color.FromArgb(0x33, 0xB3, 0x35, 0x2C));
                enabledBorder.ShouldBe(Color.FromRgb(0xB3, 0x35, 0x2C));
                Descendants<TextBlock>(aboutBody).Any(text => text.Text == "开启后通知发生时直接显示；关闭后仅在标题栏通知图标上累计未读数量").ShouldBeTrue();
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                vm.NotificationsShowImmediately.ShouldBeFalse();
                toggle.Content.ShouldBe("启用");
                ((SolidColorBrush)toggle.Background).Color.ShouldNotBe(enabledColor);
                ((SolidColorBrush)toggle.BorderBrush).Color.ShouldNotBe(enabledBorder);
                new SettingsStore(settingsPath).Settings.NotificationsShowImmediately.ShouldBeFalse();
                GetField<Border>(front, "Stamp").Visibility.ShouldBe(Visibility.Visible);

                overlay.ShowCategory("hotkey").ShouldBeTrue();
                window.UpdateLayout();
                overlay.UpdateLayout();
                front = GetField<FrameworkElement>(overlay, "_frontDoc");
                var hotkeyBody = (FrameworkElement)GetField<ContentControl>(front, "BodyHost").Content;
                var reset = Descendants<Button>(front).Single(button => Equals(button.Tag, "settings-hotkey-reset"));
                GetField<Grid>(front, "HeaderRow").IsAncestorOf(reset).ShouldBeTrue();
                reset.IsVisible.ShouldBeTrue();
                reset.ActualWidth.ShouldBeGreaterThan(0);
                reset.TranslatePoint(new Point(reset.ActualWidth, 0), front).X.ShouldBeLessThanOrEqualTo(front.ActualWidth + .5);
                Descendants<TextBlock>(GetField<Grid>(front, "HeaderRow"))
                    .Any(text => text.Text?.Contains(" / ") == true).ShouldBeFalse();
                Descendants<Button>(hotkeyBody).Any(button => Equals(button.Tag, "settings-hotkey-reset")).ShouldBeFalse();
                Descendants<TextBlock>(hotkeyBody).Any(text => text.Text == "点键位签后按新组合改绑，Esc 取消。").ShouldBeFalse();
                Descendants<Border>(front).Where(border => Equals(border.Tag, "settings-fixed-key"))
                    .ShouldAllBe(border => border.BorderThickness == new Thickness(1.5) && border.CornerRadius == new CornerRadius(2));
                Descendants<TextBlock>(front).Any(text => text.Text == "?").ShouldBeFalse();
                if (Environment.GetEnvironmentVariable("EASYTODO_SETTINGS_PREVIEW") == "1")
                {
                    SavePreview(front, "easyTodo-settings-hotkey-preview.png");
                    SavePreview(window, "easyTodo-settings-hotkey-window.png");
                }
            }
            finally
            {
                if (overlay?.IsOpen == true) overlay.Close();
                window?.Close();
                MainWindow.AnimationsEnabled = animations;
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
    }

    private static void SavePreview(FrameworkElement element, string fileName)
    {
        element.UpdateLayout();
        var render = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        render.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(render));
        using var stream = File.Create(Path.Combine(Path.GetTempPath(), fileName));
        encoder.Save(stream);
    }

    private static T GetField<T>(object target, string name)
        => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target)!;

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
}
