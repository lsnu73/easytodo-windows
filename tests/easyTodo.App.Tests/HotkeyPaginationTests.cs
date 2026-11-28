using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using easyTodo.App;
using easyTodo.App.Ai;
using easyTodo.App.Services;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class HotkeyPaginationTests
{
    [Fact]
    public void Resizing_window_repaginates_hotkey_content_for_available_space()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                VerifyOnStaThread();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            throw new InvalidOperationException("WPF 快捷键分页回归失败", failure);
    }

    private static void VerifyOnStaThread()
    {
        var animationsEnabled = MainWindow.AnimationsEnabled;
        MainWindow.AnimationsEnabled = false;
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-app-tests", Guid.NewGuid().ToString("N"));
        Window? window = null;
        SettingsDocumentsOverlay? overlay = null;

        try
        {
            var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
            settings.Settings.WidgetX = 0;
            settings.Settings.WidgetY = 0;
            var aiConfig = new AiConfigFileService(Path.Combine(dir, "providers.json"));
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
            overlay.ShowCategory("hotkey").ShouldBeTrue();
            window.UpdateLayout();
            overlay.UpdateLayout();

            var pages = GetField<List<FrameworkElement>>(overlay, "_hotkeyPages");
            var fullPageCount = pages.Count;
            var fullFirstPage = pages[0];
            fullPageCount.ShouldBeGreaterThan(0);
            var doc = GetField<object>(overlay, "_frontDoc");
            var fullBodyHeight = GetField<double>(doc, "BodyH");
            var bodyHost = GetField<ContentControl>(doc, "BodyHost");
            var fullDock = (DockPanel)bodyHost.Content;
            var header = GetField<Grid>(doc, "HeaderRow");
            Descendants<Button>(header).Single(b => Equals(b.Content, "全部恢复默认键位")).ShouldNotBeNull();
            Descendants<TextBlock>(fullDock).Any(t => t.Text == "数字直达支持顶部数字行与小键盘；文本框输入优先。").ShouldBeFalse();

            window.Width = 1926;
            window.Height = 1110;
            window.UpdateLayout();
            overlay.UpdateLayout();
            pages.Count.ShouldBeLessThanOrEqualTo(fullPageCount);
            var widePageCount = pages.Count;
            Descendants<Button>(GetField<Grid>(doc, "HeaderRow")).Single(b => Equals(b.Content, "全部恢复默认键位")).ShouldNotBeNull();

            window.Width = 820;
            window.Height = 760;
            window.UpdateLayout();
            overlay.UpdateLayout();

            GetField<double>(doc, "BodyH").ShouldBeLessThan(fullBodyHeight);
            pages[0].ShouldNotBeSameAs(fullFirstPage);
            var compactPageCount = pages.Count;
            compactPageCount.ShouldBeGreaterThanOrEqualTo(widePageCount);

            var body = (DockPanel)GetField<ContentControl>(doc, "BodyHost").Content;
            var pageRoot = body.Children.OfType<Grid>().Single();
            var tab = pageRoot.Children.OfType<Border>().Single();
            (tab.RenderTransform as RotateTransform).ShouldBeNull();
            tab.CornerRadius.ShouldBe(new CornerRadius(2, 0, 0, 2));
            tab.Margin.Right.ShouldBe(-62);
            ((SolidColorBrush)tab.Background).Color.ShouldBe(Color.FromRgb(0x7D, 0x8C, 0x6A));
            ((TextBlock)tab.Child).Text.ShouldBe($"◆ 01 / {compactPageCount:00}");

            window.Width = 480;
            window.Height = 360;
            window.UpdateLayout();
            overlay.UpdateLayout();

            pages.Count.ShouldBeGreaterThan(compactPageCount);

            window.Width = 1089;
            window.Height = 1129;
            window.UpdateLayout();
            overlay.UpdateLayout();

            pages.Count.ShouldBe(fullPageCount);
        }
        finally
        {
            if (overlay?.IsOpen == true) overlay.Close();
            window?.Close();
            MainWindow.AnimationsEnabled = animationsEnabled;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static T GetField<T>(object target, string name)
    {
        var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        field.ShouldNotBeNull();
        return (T)field.GetValue(target)!;
    }
}
