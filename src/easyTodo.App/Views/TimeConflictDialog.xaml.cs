using System.Windows;
using System.Windows.Controls;

namespace easyTodo.App.Views;

/// <summary>时间顺序冲突弹窗（2026-11-22 用户口径）：改时间或画布连线建前置撞上「后置必须晚于前置」时让用户裁决。
/// true = 强制执行；false = 取消（时间修改场景放弃保存并回读复位；连线场景不建边）。Esc/关窗 = 取消。</summary>
public partial class TimeConflictDialog : Window
{
    public bool Force { get; private set; }

    public TimeConflictDialog()
    {
        InitializeComponent();
    }

    /// <summary>便捷入口（时间修改场景）：模态展示并返回是否强制执行。</summary>
    public static bool Show(Window? owner, string taskTitle, IReadOnlyList<string> conflicts)
    {
        var dialog = new TimeConflictDialog();
        if (owner is { } w) dialog.Owner = w;
        dialog.TitleText.Text = taskTitle;
        dialog.PromptText.Text = "分步任务里，后置待办的时间原则上要晚于前置待办。本次保存存在以下冲突：";
        dialog.ForceButton.Content = conflicts.Count == 1
            ? "强制执行（保存这次时间修改）"
            : $"强制执行（保存这次时间修改，共 {conflicts.Count} 处冲突）";
        dialog.CancelButton.Content = "取消时间修改";
        dialog.AddConflicts(conflicts);
        dialog.ShowDialog();
        return dialog.Force;
    }

    /// <summary>便捷入口（画布连线建前置场景）：后置时间早于/同时于前置时弹窗裁决，返回是否仍建这条连线。</summary>
    public static bool ShowConnect(Window? owner, string fromTitle, string toTitle, DateTimeOffset fromDue, DateTimeOffset toDue)
    {
        var dialog = new TimeConflictDialog();
        if (owner is { } w) dialog.Owner = w;
        dialog.TitleText.Text = $"{fromTitle} → {toTitle}";
        dialog.PromptText.Text = "分步任务里，后置待办的时间原则上要晚于前置待办。这条前置连线存在时间冲突：";
        dialog.ForceButton.Content = "强制执行（仍建立这条前置连线）";
        dialog.CancelButton.Content = "取消连线";
        dialog.AddConflicts([$"后置「{toTitle}」({toDue:MM/dd HH:mm}) 早于/同时于前置「{fromTitle}」({fromDue:MM/dd HH:mm})"]);
        dialog.ShowDialog();
        return dialog.Force;
    }

    private void AddConflicts(IReadOnlyList<string> conflicts)
    {
        foreach (var c in conflicts)
            ConflictList.Children.Add(new TextBlock
            {
                Text = "• " + c,
                Style = (Style)FindResource("SerifText"),
                FontSize = 12,
                Foreground = (System.Windows.Media.Brush)FindResource("InkBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
            });
    }

    private void OnForceClick(object sender, RoutedEventArgs e)
    {
        Force = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
