using System.IO;
using System.Reflection;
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
public sealed class SettingsDocumentStyleTests
{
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
                    .ShouldBe(new[] { "sync", "ai", "widget", "hotkey", "about" });
                Descendants<FrameworkElement>(overlay).Count(element => Equals(element.Tag, "settings-punch-band")).ShouldBe(6);
                Descendants<FrameworkElement>(overlay).Count(element => Equals(element.Tag, "settings-archive-tab")).ShouldBe(6);
                Descendants<FrameworkElement>(overlay).Count(element => Equals(element.Tag, "settings-paperclip")).ShouldBe(6);
                Descendants<FrameworkElement>(overlay).Count(element => Equals(element.Tag, "settings-archive-meta")).ShouldBe(6);

                var front = GetField<FrameworkElement>(overlay, "_frontDoc");
                GetField<SettingsCategory>(front, "Category").Key.ShouldBe("sync");
                var syncBody = (FrameworkElement)GetField<ContentControl>(front, "BodyHost").Content;
                Descendants<FrameworkElement>(syncBody).Count(element => Equals(element.Tag, "settings-form-row")).ShouldBe(3);
                Descendants<FrameworkElement>(syncBody).Count(element => Equals(element.Tag, "settings-form-key")).ShouldBe(3);
                Descendants<FrameworkElement>(syncBody).Count(element => Equals(element.Tag, "settings-form-value")).ShouldBe(3);
                docs.Where(doc => !ReferenceEquals(doc, front))
                    .ShouldAllBe(doc => GetField<StackPanel>(doc, "PreviewRules").Visibility == Visibility.Visible);

                overlay.ShowCategory("about").ShouldBeTrue();
                window.UpdateLayout();
                overlay.UpdateLayout();
                front = GetField<FrameworkElement>(overlay, "_frontDoc");
                var aboutBody = (FrameworkElement)GetField<ContentControl>(front, "BodyHost").Content;
                var toggle = Descendants<CheckBox>(aboutBody).Single(check => Equals(check.Tag, "settings-check-box"));
                toggle.IsChecked.ShouldBe(true);
                toggle.IsChecked = false;
                toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                vm.NotificationsShowImmediately.ShouldBeFalse();
                new SettingsStore(settingsPath).Settings.NotificationsShowImmediately.ShouldBeFalse();
                GetField<Border>(front, "Stamp").Visibility.ShouldBe(Visibility.Visible);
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
