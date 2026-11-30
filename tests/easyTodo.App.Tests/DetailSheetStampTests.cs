using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using easyTodo.App.Infrastructure;
using easyTodo.App.ViewModels;
using easyTodo.App.Views;
using easyTodo.Core;
using easyTodo.Core.Abstractions;
using easyTodo.Core.Models;
using Shouldly;
using Xunit;

namespace easyTodo.App.Tests;

[Collection("WPF")]
public sealed class DetailSheetStampTests
{
    [Fact]
    public void Detail_sheet_replaces_grade_and_strike_layers_with_stamps()
    {
        WpfTestRunner.Run(() =>
        {
            var sheet = new DetailSheet();

            sheet.FindName("DoneStamp").ShouldBeOfType<Grid>();
            sheet.FindName("DeletedStamp").ShouldBeOfType<Grid>();
            sheet.FindName("GradeLayer").ShouldBeNull();
            sheet.FindName("GradeText").ShouldBeNull();
            sheet.FindName("StrikeCanvas").ShouldBeNull();
        });
    }

    [Fact]
    public void Completion_and_deletion_show_stamps_and_restore_the_paper()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Off;
            var store = new MemoryStore([]);
            var service = new TodoService(store, deviceId: "detail-stamp-test");
            var task = service.AddAsync("盖章验证", null).GetAwaiter().GetResult();
            service.UpdateAsync(task.Id, t => t.Note = "保留正文与撤销").GetAwaiter().GetResult();
            var vm = new DetailViewModel(service, task.Id, DetailViewModel.DetailMode.TaskFields);
            var sheet = new DetailSheet { DataContext = vm, Width = 560, Height = 660 };
            var window = new Window { Content = sheet, Width = 700, Height = 760, ShowActivated = false };
            window.Show();
            try
            {
                window.UpdateLayout();
                var doneStamp = (Grid)sheet.FindName("DoneStamp");
                var deletedStamp = (Grid)sheet.FindName("DeletedStamp");
                var doneButton = (Button)sheet.FindName("DoneAct");
                var deleteButton = (Button)sheet.FindName("DeleteAct");
                var content = (FrameworkElement)sheet.FindName("ComposeContent");

                doneStamp.Opacity.ShouldBe(0);
                deletedStamp.Opacity.ShouldBe(0);

                sheet.DetailRequested += (_, action) =>
                {
                    if (action.Kind == DetailActionKind.ToggleDone)
                        vm.ToggleDoneAsync().GetAwaiter().GetResult();
                };
                doneButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();

                doneStamp.Opacity.ShouldBeGreaterThan(.8);
                deletedStamp.Opacity.ShouldBe(0);
                doneButton.IsEnabled.ShouldBeTrue();

                deleteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();

                deletedStamp.Opacity.ShouldBeGreaterThan(.8);
                doneStamp.Opacity.ShouldBeGreaterThan(.8);
                doneButton.IsEnabled.ShouldBeFalse();
                content.IsHitTestVisible.ShouldBeFalse();

                sheet.ClearDeleted();
                window.UpdateLayout();

                deletedStamp.Opacity.ShouldBe(0);
                doneStamp.Opacity.ShouldBeGreaterThan(.8);
                doneButton.IsEnabled.ShouldBeTrue();
                content.IsHitTestVisible.ShouldBeTrue();

                doneButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();

                doneStamp.Opacity.ShouldBe(0);
                deletedStamp.Opacity.ShouldBe(0);
            }
            finally
            {
                window.Close();
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Deleted_task_reopens_with_deleted_stamp_without_animation()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Off;
            var store = new MemoryStore([]);
            var service = new TodoService(store, deviceId: "detail-stamp-reopen-test");
            var task = service.AddAsync("已删除任务", null).GetAwaiter().GetResult();
            service.DeleteAsync(task.Id).GetAwaiter().GetResult();
            var vm = new DetailViewModel(service, task.Id, DetailViewModel.DetailMode.TaskFields);
            var sheet = new DetailSheet { DataContext = vm };

            ((Grid)sheet.FindName("DeletedStamp")).Opacity.ShouldBeGreaterThan(.8);
            ((Button)sheet.FindName("DoneAct")).IsEnabled.ShouldBeFalse();
            ((FrameworkElement)sheet.FindName("ComposeContent")).IsHitTestVisible.ShouldBeFalse();
            MainWindow.AnimationMode = previousMode;
        });
    }

    [Fact]
    public void Compact_layout_shrinks_stamps_and_keeps_them_on_the_sheet()
    {
        WpfTestRunner.Run(() =>
        {
            var sheet = new DetailSheet { Width = 340, Height = 440 };
            sheet.ApplyMob(true);
            var window = new Window { Content = sheet, Width = 400, Height = 520, ShowActivated = false };
            window.Show();
            try
            {
                window.UpdateLayout();
                var doneStamp = (Grid)sheet.FindName("DoneStamp");
                var deletedStamp = (Grid)sheet.FindName("DeletedStamp");

                doneStamp.Width.ShouldBeLessThan(210);
                deletedStamp.Width.ShouldBeLessThan(236);
                var doneBounds = doneStamp.TransformToAncestor(sheet)
                    .TransformBounds(new Rect(0, 0, doneStamp.ActualWidth, doneStamp.ActualHeight));
                var deletedBounds = deletedStamp.TransformToAncestor(sheet)
                    .TransformBounds(new Rect(0, 0, deletedStamp.ActualWidth, deletedStamp.ActualHeight));
                doneBounds.Left.ShouldBeGreaterThanOrEqualTo(0);
                doneBounds.Top.ShouldBeGreaterThanOrEqualTo(0);
                doneBounds.Right.ShouldBeLessThanOrEqualTo(sheet.ActualWidth);
                doneBounds.Bottom.ShouldBeLessThanOrEqualTo(sheet.ActualHeight);
                deletedBounds.Left.ShouldBeGreaterThanOrEqualTo(0);
                deletedBounds.Top.ShouldBeGreaterThanOrEqualTo(0);
                deletedBounds.Right.ShouldBeLessThanOrEqualTo(sheet.ActualWidth);
                deletedBounds.Bottom.ShouldBeLessThanOrEqualTo(sheet.ActualHeight);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(AnimationSpeed.Full, 450)]
    [InlineData(AnimationSpeed.Fast, 250)]
    public void Stamp_animation_settles_on_final_values(AnimationSpeed mode, int waitMilliseconds)
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = mode;
            var store = new MemoryStore([]);
            var service = new TodoService(store, deviceId: $"detail-stamp-animation-{mode}");
            var task = service.AddAsync("动画验证", null).GetAwaiter().GetResult();
            var vm = new DetailViewModel(service, task.Id, DetailViewModel.DetailMode.TaskFields);
            var sheet = new DetailSheet { DataContext = vm, Width = 560, Height = 660 };
            var window = new Window { Content = sheet, Width = 700, Height = 760, ShowActivated = false };
            window.Show();
            try
            {
                window.UpdateLayout();
                service.CompleteAsync(task.Id).GetAwaiter().GetResult();
                vm.RefreshCollections();
                WaitFor(TimeSpan.FromMilliseconds(waitMilliseconds));

                var doneStamp = (Grid)sheet.FindName("DoneStamp");
                var doneScale = (ScaleTransform)sheet.FindName("DoneStampScale");
                var doneRotation = (RotateTransform)sheet.FindName("DoneStampRot");
                doneStamp.Opacity.ShouldBe(.84, .001);
                Math.Abs(doneScale.ScaleX - 1).ShouldBeLessThan(.001);
                Math.Abs(doneScale.ScaleY - 1).ShouldBeLessThan(.001);
                doneRotation.Angle.ShouldBe(-8, .001);

                ((Button)sheet.FindName("DeleteAct")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(TimeSpan.FromMilliseconds(waitMilliseconds));

                var deletedStamp = (Grid)sheet.FindName("DeletedStamp");
                var deletedScale = (ScaleTransform)sheet.FindName("DeletedStampScale");
                var deletedRotation = (RotateTransform)sheet.FindName("DeletedStampRot");
                deletedStamp.Opacity.ShouldBe(.88, .001);
                Math.Abs(deletedScale.ScaleX - 1).ShouldBeLessThan(.001);
                Math.Abs(deletedScale.ScaleY - 1).ShouldBeLessThan(.001);
                deletedRotation.Angle.ShouldBe(-7, .001);

                sheet.ClearDeleted();
                WaitFor(TimeSpan.FromMilliseconds(waitMilliseconds));
                deletedStamp.Opacity.ShouldBe(0, .001);
                doneStamp.Opacity.ShouldBe(.84, .001);
            }
            finally
            {
                window.Close();
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    [Fact]
    public void Stamp_states_can_render_visual_previews()
    {
        WpfTestRunner.Run(() =>
        {
            var previousMode = MainWindow.AnimationMode;
            MainWindow.AnimationMode = AnimationSpeed.Off;
            var store = new MemoryStore([]);
            var service = new TodoService(store, deviceId: "detail-stamp-preview-test");
            var task = service.AddAsync("整理下周项目计划", null).GetAwaiter().GetResult();
            service.UpdateAsync(task.Id, t => t.Note = "确认里程碑、负责人和交付物。\n完成后更新项目看板。").GetAwaiter().GetResult();
            var vm = new DetailViewModel(service, task.Id, DetailViewModel.DetailMode.TaskFields);
            var sheet = new DetailSheet { DataContext = vm, Width = 560, Height = 660 };
            var surface = new Grid
            {
                Background = new SolidColorBrush(Color.FromRgb(0x6B, 0x4A, 0x2F)),
                Children = { sheet },
            };
            var window = new Window { Content = surface, Width = 760, Height = 760, ShowActivated = false };
            window.Show();
            try
            {
                window.UpdateLayout();
                if (Environment.GetEnvironmentVariable("EASYTODO_DETAIL_STAMP_PREVIEW") == "1")
                    SavePreview(surface, "default");

                service.CompleteAsync(task.Id).GetAwaiter().GetResult();
                vm.RefreshCollections();
                window.UpdateLayout();
                if (Environment.GetEnvironmentVariable("EASYTODO_DETAIL_STAMP_PREVIEW") == "1")
                    SavePreview(surface, "done");

                ((Button)sheet.FindName("DeleteAct")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                if (Environment.GetEnvironmentVariable("EASYTODO_DETAIL_STAMP_PREVIEW") == "1")
                    SavePreview(surface, "deleted");
            }
            finally
            {
                window.Close();
                MainWindow.AnimationMode = previousMode;
            }
        });
    }

    private static void WaitFor(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void SavePreview(FrameworkElement surface, string state)
    {
        var render = new RenderTargetBitmap(760, 760, 96, 96, PixelFormats.Pbgra32);
        render.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(render));
        using var stream = File.Create(Path.Combine(Path.GetTempPath(), $"easyTodo-detail-{state}.png"));
        encoder.Save(stream);
    }

    private sealed class MemoryStore(IReadOnlyList<TodoTask> tasks) : ITodoStore
    {
        public event EventHandler<TaskSaveFailure>? SaveFailed { add { } remove { } }
        public IReadOnlyList<TodoTask> LoadAll() => tasks;
        public Task<IReadOnlyList<TodoTask>> LoadAllAsync(CancellationToken ct = default) => Task.FromResult(tasks);
        public Task SaveAsync(IReadOnlyList<TodoTask> value, CancellationToken ct = default) => Task.CompletedTask;
    }
}
