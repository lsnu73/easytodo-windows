using System.IO;
using System.Windows;
using easyTodo.App.Services;
using easyTodo.Core.Abstractions;
using Microsoft.Win32;

namespace easyTodo.App.Views;

public partial class SaveFailureDialog : Window
{
    private readonly TaskSaveFailure _failure;
    private readonly TaskExportService _exportService;
    private readonly TimeProvider _clock;

    public SaveFailureDialog(TaskSaveFailure failure, TaskExportService? exportService = null, TimeProvider? clock = null)
    {
        InitializeComponent();
        _failure = failure;
        _exportService = exportService ?? new TaskExportService();
        _clock = clock ?? TimeProvider.System;
        ReasonText.Text = Describe(failure.Error);
        DetailText.Text = $"文件：{failure.FilePath}{Environment.NewLine}" +
                          $"阶段：{DescribeStage(failure.Stage)}{Environment.NewLine}" +
                          $"任务数：{failure.TaskCount}{Environment.NewLine}" +
                          $"异常：{failure.Error.GetType().Name} (0x{failure.Error.HResult:X8}){Environment.NewLine}" +
                          failure.Error.Message;
        StatusText.Text = "导出内容包含故障时的全部内存任务，包括已删除任务；不会导出 AI 配置或凭据。";
        CloseButton.IsEnabled = false;
        CloseButton.ToolTip = "请先成功导出数据备份。";
    }

    public static void Show(Window? owner, TaskSaveFailure failure, TimeProvider? clock = null)
    {
        var dialog = new SaveFailureDialog(failure, clock: clock);
        if (owner is { IsLoaded: true }) dialog.Owner = owner;
        dialog.ShowDialog();
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        ExportButton.IsEnabled = false;
        try
        {
            var dialog = new SaveFileDialog
            {
                Title = "导出任务数据备份",
                FileName = $"easyTodo-tasks-{_clock.GetLocalNow():yyyyMMdd-HHmmss}.json",
                DefaultExt = ".json",
                Filter = "JSON 文件 (*.json)|*.json",
                AddExtension = true,
                OverwritePrompt = true,
            };
            if (dialog.ShowDialog(this) != true) return;
            await _exportService.ExportAsync(_failure, dialog.FileName);
            StatusText.Text = $"导出成功：{dialog.FileName}{Environment.NewLine}现在可以关闭软件排查问题。";
            CloseButton.IsEnabled = true;
            CloseButton.ToolTip = null;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"导出失败：{ex.Message}{Environment.NewLine}请选择其他位置重试；软件尚未关闭。";
        }
        finally
        {
            ExportButton.IsEnabled = true;
        }
    }

    private void OnContinueClick(object sender, RoutedEventArgs e) => Close();
    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        (Application.Current as App)?.RequestExit(ExitReason.SaveFailure);
        Close();
    }

    private static string Describe(Exception error) => error switch
    {
        UnauthorizedAccessException => "没有写入权限，无法更新任务数据文件。",
        IOException when error.HResult == unchecked((int)0x80070070) => "磁盘空间不足，无法写入任务数据备份。",
        IOException when error.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021) => "任务数据文件被其他程序占用，无法替换。",
        DirectoryNotFoundException => "任务数据目录不存在或无法访问。",
        NotSupportedException => "当前文件路径不受支持。",
        _ => "任务数据文件写入失败。",
    };

    private static string DescribeStage(TaskSaveStage stage) => stage switch
    {
        TaskSaveStage.CreateDirectory => "创建数据目录",
        TaskSaveStage.WriteTemporaryFile => "写入临时文件",
        TaskSaveStage.ReplaceFile => "替换原文件",
        _ => stage.ToString(),
    };
}
