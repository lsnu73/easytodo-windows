using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using easyTodo.Core;
using easyTodo.App.Services;
using easyTodo.Core.Models;

namespace easyTodo.App.Views;

/// <summary>应用内提醒弹窗：完成 / 延期 10 分钟 / 延期 1 小时（开发文档 10.2 按钮组）。</summary>
public partial class ReminderPopupWindow : Window
{
    private readonly TodoService _service;
    private readonly ReminderScheduler _scheduler;
    private readonly ObservableCollection<ReminderRow> _rows = [];
    private bool _closing;

    private sealed record ReminderRow(Guid Id, string Title);

    public ReminderPopupWindow(TodoService service, ReminderScheduler scheduler)
    {
        InitializeComponent();
        _service = service;
        _scheduler = scheduler;
        Rows.ItemsSource = _rows;
        var desktop = SystemParameters.WorkArea;
        Left = desktop.Right - 360;
        Top = desktop.Bottom - 220;
        Closing += (_, _) => _closing = true;
    }

    /// <summary>追加到期任务；无内容则不开窗。</summary>
    public void AddRange(IEnumerable<TodoTask> tasks)
    {
        foreach (var t in tasks)
        {
            if (_rows.Any(r => r.Id == t.Id)) continue;
            _rows.Add(new ReminderRow(t.Id, t.Title));
        }

        if (_rows.Count == 0) return;
        Show();
        Activate();
    }

    private Guid? GetId(object sender) =>
        ((sender as FrameworkElement)?.DataContext as ReminderRow)?.Id;

    private async void OnComplete(object sender, RoutedEventArgs e)
    {
        if (GetId(sender) is not { } id) return;
        await _service.CompleteAsync(id);
        CloseAfterAction(id);
    }

    private async void OnSnooze10(object sender, RoutedEventArgs e)
    {
        if (GetId(sender) is not { } id) return;
        await _scheduler.SnoozeAsync(id, 10);
        CloseAfterAction(id);
    }

    private async void OnSnooze60(object sender, RoutedEventArgs e)
    {
        if (GetId(sender) is not { } id) return;
        await _scheduler.SnoozeAsync(id, 60);
        CloseAfterAction(id);
    }

    private void CloseAfterAction(Guid id)
    {
        var row = _rows.FirstOrDefault(r => r.Id == id);
        if (row is not null) _rows.Remove(row);
        if (_rows.Count == 0) Close();
    }

    // 退出期间窗口已在关闭时仍会收到失活消息，重入 Close 会抛 VerifyNotClosing
    private void OnDeactivated(object sender, EventArgs e)
    {
        if (!_closing) Close();
    }
}
