using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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

[CollectionDefinition("WPF", DisableParallelization = true)]
public sealed class WpfTestCollection
{
}

[Collection("WPF")]
public sealed class AiSettingsCascadeTests
{
    [Fact]
    public void Ai_settings_cascade_edits_model_and_level_and_survives_narrow_layout()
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
            throw new InvalidOperationException("WPF AI 设置级联回归失败", failure);
    }

    [Fact]
    public void Empty_ai_settings_only_shows_add_provider_button()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                VerifyEmptyStateOnStaThread();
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
            throw new InvalidOperationException("WPF AI 空状态回归失败", failure);
    }

    private static void VerifyEmptyStateOnStaThread()
    {
        var animationsEnabled = MainWindow.AnimationsEnabled;
        MainWindow.AnimationsEnabled = false;
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-empty-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Window? window = null;
        SettingsDocumentsOverlay? overlay = null;
        try
        {
            var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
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
            overlay.ShowCategory("ai").ShouldBeTrue();
            window.UpdateLayout();
            overlay.UpdateLayout();
            var front = GetField<FrameworkElement>(overlay, "_frontDoc");
            var body = GetField<ContentControl>(front, "BodyHost");
            var buttons = Descendants<Button>((DependencyObject)body.Content).ToArray();
            buttons.Length.ShouldBe(1);
            buttons[0].Tag.ShouldBe("ai-add-provider");
            buttons[0].Content.ShouldBe("＋ 添加模型厂商   ▾");
            buttons[0].ContextMenu.ShouldNotBeNull();
            buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            buttons[0].ContextMenu!.IsOpen.ShouldBeTrue();
            buttons[0].ContextMenu.IsOpen = false;
            Descendants<TextBox>((DependencyObject)body.Content).ShouldBeEmpty();
            Descendants<ComboBox>((DependencyObject)body.Content).ShouldBeEmpty();
        }
        finally
        {
            if (overlay?.IsOpen == true) overlay.Close();
            window?.Close();
            MainWindow.AnimationsEnabled = animationsEnabled;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static void VerifyOnStaThread()
    {
        ToolTipHint.Initialize();
        var animationsEnabled = MainWindow.AnimationsEnabled;
        MainWindow.AnimationsEnabled = false;
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-cascade-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var configPath = Path.Combine(dir, "providers.json");
        File.WriteAllText(configPath, """
            { "activeVendorId": "a", "vendors": [
              { "id": "a", "label": "厂商 A", "baseUrl": "https://a.test/v1", "defaultModelId": "m1",
                "models": [
                  { "id": "m1", "ladder": { "path": "effort", "default": "off",
                    "levels": [{ "id": "off", "label": "关闭", "value": null }, { "id": "high", "label": "深度", "value": "high" }] } },
                  { "id": "m2", "ladder": { "path": "effort", "default": "off",
                    "levels": [{ "id": "off", "label": "关闭", "value": null }, { "id": "high", "label": "深度", "value": "high" }] } }
                ] },
              { "id": "b", "label": "厂商 B", "baseUrl": "https://b.test/v1", "models": [{ "id": "b1" }] }
            ] }
            """);
        Window? window = null;
        SettingsDocumentsOverlay? overlay = null;

        try
        {
            var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
            var aiConfig = new AiConfigFileService(configPath, _ => new byte[32]);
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
            overlay.ShowCategory("ai").ShouldBeTrue();
            PumpDispatcher();
            GetField<bool>(overlay, "_busy").ShouldBeFalse();
            var front = GetField<FrameworkElement>(overlay, "_frontDoc");
            GetField<SettingsCategory>(front, "Category").Key.ShouldBe("ai");
            window.UpdateLayout();
            overlay.UpdateLayout();
            var frontBody = GetField<ContentControl>(front, "BodyHost");
            Descendants<TextBlock>((DependencyObject)frontBody.Content).Any(text => text.Text == "Base URL").ShouldBeFalse();
            Descendants<TextBlock>((DependencyObject)frontBody.Content).Any(text => text.Text == "默认模型").ShouldBeFalse();
            var addProvider = Descendants<Button>((DependencyObject)frontBody.Content).Single(button => Equals(button.Tag, "ai-add-provider"));
            addProvider.ShouldNotBeNull();
            var tooltipLayer = AdornerLayer.GetAdornerLayer(addProvider);
            tooltipLayer.ShouldNotBeNull();
            tooltipLayer.GetAdorners(addProvider).ShouldNotBeEmpty();
            Descendants<Button>((DependencyObject)frontBody.Content).Single(button => Equals(button.Tag, "ai-provider-use:a")).Content.ShouldBe("已生效");

            FindButton((DependencyObject)frontBody.Content, "ai-provider-toggle:a").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            Descendants<TextBlock>((DependencyObject)frontBody.Content).Any(text => text.Text == "Base URL").ShouldBeTrue();
            Descendants<TextBlock>((DependencyObject)frontBody.Content).Any(text => text.Text == "API Key").ShouldBeTrue();
            Descendants<Button>((DependencyObject)frontBody.Content).Any(button => Equals(button.Tag, "ai-fetch-models")).ShouldBeTrue();
            Descendants<Button>((DependencyObject)frontBody.Content).Any(button => Equals(button.Tag, "ai-add-model")).ShouldBeTrue();
            Descendants<Button>((DependencyObject)frontBody.Content).Any(button => Equals(button.Tag, "ai-model-edit:m2")).ShouldBeTrue();
            Descendants<TextBlock>((DependencyObject)frontBody.Content).Any(text => text.Text == "厂商默认自定义参数").ShouldBeFalse();

            FindButton((DependencyObject)frontBody.Content, "ai-fetch-models").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            Descendants<TextBlock>((DependencyObject)frontBody.Content)
                .Single(text => Equals(text.Tag, "ai-model-list-status")).Text.ShouldContain("密钥");

            FindButton((DependencyObject)frontBody.Content, "ai-provider-advanced:a").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            GetField<string?>(overlay, "_expandedAdvancedAiProviderId").ShouldBe("a");
            GetField<string?>(overlay, "_expandedAiProviderId").ShouldBe("a");
            vm.AiProviderId.ShouldBe("a");
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            FindButton((DependencyObject)frontBody.Content, "ai-provider-advanced:a").Content.ShouldBe("▾ 高级配置");
            Descendants<TextBlock>((DependencyObject)frontBody.Content).Any(text => text.Text == "厂商默认自定义参数").ShouldBeTrue();
            Descendants<TextBlock>((DependencyObject)frontBody.Content).Any(text => text.Text == "全部模型高级配置").ShouldBeTrue();
            Descendants<Button>((DependencyObject)frontBody.Content).Any(button => Equals(button.Tag, "ai-save-provider-advanced")).ShouldBeFalse();
            Descendants<Button>((DependencyObject)frontBody.Content).Any(button => Equals(button.Tag, "ai-test-connection")).ShouldBeTrue();
            FindButton((DependencyObject)frontBody.Content, "ai-test-connection").IsEnabled.ShouldBeFalse();

            FindButton((DependencyObject)frontBody.Content, "ai-provider-level:add").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            FindButton((DependencyObject)frontBody.Content, "ai-provider-level:add").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            foreach (var header in new[] { "档位 ID", "显示名称", "参数值", "删除", "生效" })
                Descendants<TextBlock>((DependencyObject)frontBody.Content).Any(text => text.Text == header).ShouldBeTrue();
            FindButton((DependencyObject)frontBody.Content, "ai-provider-level:delete:level-2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            FindButton((DependencyObject)frontBody.Content, "ai-provider-level:delete:level-2").Content.ShouldBe("再点删除");
            FindButton((DependencyObject)frontBody.Content, "ai-provider-level:delete:level-2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            Descendants<Button>((DependencyObject)frontBody.Content).Any(button => Equals(button.Tag, "ai-provider-level:delete:level-2")).ShouldBeFalse();
            Descendants<Button>((DependencyObject)frontBody.Content).Any(button => Equals(button.Tag, "ai-provider-level:activate:level-1")).ShouldBeTrue();

            MainWindow.AnimationsEnabled = true;
            FindButton((DependencyObject)frontBody.Content, "ai-add-model").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            overlay.IsAiCascadeOpen.ShouldBeTrue();
            var animatedDetail = GetField<FrameworkElement>(overlay, "_aiDetailDoc");
            double.IsNaN(Canvas.GetLeft(animatedDetail)).ShouldBeFalse();
            double.IsNaN(Canvas.GetTop(animatedDetail)).ShouldBeFalse();
            Canvas.GetLeft(animatedDetail).ShouldBeGreaterThan(0);
            animatedDetail.Opacity.ShouldBeLessThan(1);
            animatedDetail.HasAnimatedProperties.ShouldBeTrue();
            MainWindow.AnimationsEnabled = false;
            overlay.CloseAiCascade();
            overlay.IsAiCascadeOpen.ShouldBeFalse();
            window.UpdateLayout();
            overlay.UpdateLayout();

            frontBody = GetField<ContentControl>(front, "BodyHost");
            var frontLeftBefore = Canvas.GetLeft(front);
            var stationarySheets = ((System.Collections.IEnumerable)GetField<object>(overlay, "_docs"))
                .Cast<FrameworkElement>()
                .Where(sheet => !ReferenceEquals(sheet, front))
                .Select(sheet => (Sheet: sheet, Left: Canvas.GetLeft(sheet), Top: Canvas.GetTop(sheet)))
                .ToArray();
            FindButton((DependencyObject)frontBody.Content, "ai-model-edit:m2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            Canvas.GetLeft(front).ShouldBeLessThan(frontLeftBefore);
            foreach (var stationary in stationarySheets)
            {
                Canvas.GetLeft(stationary.Sheet).ShouldBe(stationary.Left);
                Canvas.GetTop(stationary.Sheet).ShouldBe(stationary.Top);
            }
            var detail = GetField<FrameworkElement>(overlay, "_aiDetailDoc");
            detail.Visibility.ShouldBe(Visibility.Visible);
            ((TextBlock)GetField<TextBlock>(detail, "TitleText")).Text.ShouldBe("修改模型");
            Descendants<TextBlock>(detail).Any(text => text.Text == "思考强度").ShouldBeTrue();
            foreach (var header in new[] { "档位 ID", "显示名称", "参数值", "删除", "生效" })
                Descendants<TextBlock>(detail).Any(text => text.Text == header).ShouldBeTrue();
            Descendants<TextBox>(detail).Any(box => Equals(box.Tag, "ai-model-level:id:high")).ShouldBeTrue();
            Descendants<TextBox>(detail).Any(box => Equals(box.Tag, "ai-model-level:label:high")).ShouldBeTrue();
            Descendants<TextBox>(detail).Any(box => Equals(box.Tag, "ai-model-level:value:high")).ShouldBeTrue();
            FindButton(detail, "ai-model-level:activate:off").Content.ShouldBe("已生效");
            FindButton(detail, "ai-model-level:activate:high").Content.ShouldBe("生效");
            FindButton(detail, "ai-model-level:activate:high").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            FindButton(detail, "ai-model-level:activate:high").Content.ShouldBe("已生效");
            FindButton(detail, "ai-model-level:activate:off").Content.ShouldBe("生效");
            FindButton(detail, "ai-model-level:activate:off").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            FindButton(detail, "ai-model-level:activate:off").Content.ShouldBe("已生效");
            FindButton(detail, "ai-model-level:activate:high").Content.ShouldBe("生效");
            vm.ModelActiveLevelId.ShouldBe("off");

            FindButton(detail, "ai-model-level:delete:high").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            FindButton(detail, "ai-model-level:delete:high").Content.ShouldBe("再点删除");
            FindButton(detail, "ai-model-level:delete:high").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            Descendants<Button>(detail).Any(button => Equals(button.Tag, "ai-model-level:delete:high")).ShouldBeFalse();
            Descendants<Button>(detail).Any(button => Equals(button.Tag, "ai-model-save")).ShouldBeFalse();
            Descendants<Button>(detail).Any(button => button.Content is string text && text.Contains("保存")).ShouldBeFalse();
            Descendants<Button>(detail).Any(button => button.Tag is string tag && tag.StartsWith("ai-model-level:activate:", StringComparison.Ordinal)).ShouldBeTrue();
            PumpDispatcher();
            var frontWidth = front.Width;
            Canvas.GetLeft(detail).ShouldBeGreaterThan(Canvas.GetLeft(front));
            Canvas.GetLeft(detail).ShouldBeLessThan(Canvas.GetLeft(front) + frontWidth);
            (Canvas.GetLeft(front) + frontWidth - Canvas.GetLeft(detail)).ShouldBeLessThanOrEqualTo(42.5);
            front.Width.ShouldBe(frontWidth);
            (Canvas.GetLeft(detail) + detail.Width).ShouldBeGreaterThan(Canvas.GetLeft(front) + frontWidth);
            (Canvas.GetLeft(detail) + detail.Width).ShouldBeLessThanOrEqualTo(window.ActualWidth + 0.5);
            foreach (var sheet in ((System.Collections.IEnumerable)GetField<object>(overlay, "_docs")).Cast<DependencyObject>())
                ((FrameworkElement)sheet).Visibility.ShouldBe(Visibility.Visible);

            var labelBox = Descendants<TextBox>(detail).Single(box => Equals(box.Tag, "ai-model-label"));
            labelBox.Text = "模型二（失焦保存）";
            var lostFocusRaised = false;
            labelBox.LostKeyboardFocus += (_, _) => lostFocusRaised = true;
            labelBox.IsLoaded.ShouldBeTrue();
            labelBox.Focus().ShouldBeTrue();
            PumpDispatcher();
            FindButton(detail, "ai-model-back").Focus().ShouldBeTrue();
            PumpDispatcher();
            lostFocusRaised.ShouldBeTrue();
            var autoSaveRoot = (FrameworkElement)GetField<ContentControl>(detail, "BodyHost").Content;
            autoSaveRoot.IsLoaded.ShouldBeTrue();
            GetField<bool>(overlay, "_aiAutoSaving").ShouldBeFalse();
            vm.AiModelDraftLabel.ShouldBe("模型二（失焦保存）");
            var autoSaved = JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
            autoSaved["vendors"]![0]!["models"]![1]!["label"]!.GetValue<string>().ShouldBe("模型二（失焦保存）");

            overlay.ShowCategory("ai").ShouldBeTrue();
            overlay.IsAiCascadeOpen.ShouldBeFalse();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            PumpDispatcher();
            FindButton((DependencyObject)frontBody.Content, "ai-model-edit:m2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            detail = GetField<FrameworkElement>(overlay, "_aiDetailDoc");
            FindButton(detail, "ai-model-param:add").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            foreach (var header in new[] { "参数名", "参数值", "状态", "删除" })
                Descendants<TextBlock>(detail).Any(text => text.Text == header).ShouldBeTrue();
            var paramKey = Descendants<TextBox>(detail).Single(box => Equals(box.Tag, "ai-model-param:key:0"));
            var paramValue = Descendants<TextBox>(detail).Single(box => Equals(box.Tag, "ai-model-param:value:0"));
            paramKey.Text = "temperature";
            paramValue.Text = "0.3";
            FindButton(detail, "ai-model-param:toggle:0").Content.ShouldBe("启用");
            FindButton(detail, "ai-model-param:toggle:0").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpDispatcher();
            FindButton(detail, "ai-model-param:toggle:0").Content.ShouldBe("取消");
            var paramSaved = JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
            var savedParam = paramSaved["vendors"]![0]!["models"]![1]!["staticParams"]!.AsArray().Single();
            savedParam!["key"]!.GetValue<string>().ShouldBe("temperature");
            savedParam["value"]!.GetValue<double>().ShouldBe(0.3);
            savedParam["enabled"]!.GetValue<bool>().ShouldBeFalse();

            window.Width = 480;
            window.Height = 360;
            window.UpdateLayout();
            overlay.UpdateLayout();
            detail = GetField<FrameworkElement>(overlay, "_aiDetailDoc");
            detail.Width.ShouldBeGreaterThan(400);
            Canvas.GetLeft(detail).ShouldBeGreaterThanOrEqualTo(0);
            (Canvas.GetLeft(detail) + detail.Width).ShouldBeLessThanOrEqualTo(window.ActualWidth + 0.5);
            Descendants<Button>(detail).Single(button => Equals(button.Tag, "ai-model-back")).ShouldNotBeNull();
            overlay.CloseTopLayer().ShouldBeTrue();
            overlay.CloseTopLayer().ShouldBeFalse();

            window.Width = 1089;
            window.Height = 1129;
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            FindButton((DependencyObject)frontBody.Content, "ai-model-use:m2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            vm.AiDefaultModelId.ShouldBe("m2");
            var saved = JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
            saved["vendors"]![0]!["defaultModelId"]!.GetValue<string>().ShouldBe("m2");

            FindButton((DependencyObject)frontBody.Content, "ai-model-edit:m2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpDispatcher();
            overlay.IsAiCascadeOpen.ShouldBeTrue();
            MainWindow.AnimationsEnabled = true;
            front.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent,
            });
            overlay.IsAiCascadeOpen.ShouldBeFalse();
            detail.Visibility.ShouldBe(Visibility.Visible);
            detail.HasAnimatedProperties.ShouldBeTrue();
            WaitUntil(() => detail.Visibility == Visibility.Collapsed);
            PumpDispatcher();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            FindButton((DependencyObject)frontBody.Content, "ai-model-edit:m2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpDispatcher();
            detail = GetField<FrameworkElement>(overlay, "_aiDetailDoc");
            detail.Opacity.ShouldBeLessThan(1);
            detail.HasAnimatedProperties.ShouldBeTrue();
            overlay.CloseAiCascade();
            WaitUntil(() => detail.Visibility == Visibility.Collapsed);
            MainWindow.AnimationsEnabled = false;
            PumpDispatcher();
            frontBody = GetField<ContentControl>(front, "BodyHost");

            FindButton((DependencyObject)frontBody.Content, "ai-provider-use:b").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            Descendants<Button>((DependencyObject)frontBody.Content).Single(button => Equals(button.Tag, "ai-provider-use:b")).Content.ShouldBe("已生效");
            FindButton((DependencyObject)frontBody.Content, "ai-provider-delete:b").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            Descendants<Button>((DependencyObject)frontBody.Content).Single(button => Equals(button.Tag, "ai-provider-delete:b")).Content.ShouldBe("再点删除");
            FindButton((DependencyObject)frontBody.Content, "ai-provider-delete:b").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            Descendants<Button>((DependencyObject)frontBody.Content).Any(button => Equals(button.Tag, "ai-provider-delete:b")).ShouldBeFalse();
            saved = JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
            saved["vendors"]!.AsArray().Count.ShouldBe(1);

            FindButton((DependencyObject)frontBody.Content, "ai-provider-delete:a").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            FindButton((DependencyObject)frontBody.Content, "ai-provider-delete:a").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            overlay.UpdateLayout();
            frontBody = GetField<ContentControl>(front, "BodyHost");
            vm.AiProviders.ShouldBeEmpty();
            vm.AiProviderId.ShouldBeNull();
            Descendants<Button>((DependencyObject)frontBody.Content).Single().Tag.ShouldBe("ai-add-provider");
            Descendants<TextBox>((DependencyObject)frontBody.Content).ShouldBeEmpty();

            overlay.ShowCategory("hotkey").ShouldBeTrue();
            overlay.IsAiCascadeOpen.ShouldBeFalse();
            detail.Visibility.ShouldBe(Visibility.Collapsed);
        }
        finally
        {
            if (overlay?.IsOpen == true) overlay.Close();
            window?.Close();
            MainWindow.AnimationsEnabled = animationsEnabled;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void WaitUntil(Func<bool> condition, int timeoutMs = 2000)
    {
        var frame = new DispatcherFrame();
        var deadline = Environment.TickCount + timeoutMs;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) =>
        {
            if (condition() || Environment.TickCount >= deadline)
            {
                timer.Stop();
                frame.Continue = false;
            }
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static Button FindButton(DependencyObject root, string tag) =>
        Descendants<Button>(root).Single(button => Equals(button.Tag, tag));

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

    private static T GetProperty<T>(object target, string name)
    {
        var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        property.ShouldNotBeNull();
        return (T)property.GetValue(target)!;
    }
}
