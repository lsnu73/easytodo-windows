using System.Windows;

namespace easyTodo.App.Views;

/// <summary>删除重复任务的范围选择结果（滚动实例模型：同一条记录贯穿所有实例）。</summary>
public enum RecurrenceDeleteChoice
{
    /// <summary>取消 / Esc / 直接关窗。</summary>
    None,
    /// <summary>仅删除当前这一条（保留未来重复）= 跳过本次实例。</summary>
    SkipCurrent,
    /// <summary>删除未来所有的待办（保留当前这一条）= 终止重复。</summary>
    StopFuture,
    /// <summary>删除已完成、当前、未来的全部待办 = 整条墓碑删除。</summary>
    DeleteAll,
}

/// <summary>删除重复任务的范围选择弹窗：重复任务点删除时先问范围，再走对应写路径。</summary>
public partial class RecurrenceDeleteDialog : Window
{
    public RecurrenceDeleteChoice Choice { get; private set; } = RecurrenceDeleteChoice.None;

    public RecurrenceDeleteDialog()
    {
        InitializeComponent();
    }

    /// <summary>便捷入口：模态展示并返回所选范围；null = 取消 / Esc / 直接关窗。</summary>
    public static RecurrenceDeleteChoice? Show(Window owner, string taskTitle)
    {
        var dialog = new RecurrenceDeleteDialog { Owner = owner };
        dialog.TaskTitleText.Text = taskTitle;
        dialog.ShowDialog();
        return dialog.Choice == RecurrenceDeleteChoice.None ? null : dialog.Choice;
    }

    private void OnSkipCurrentClick(object sender, RoutedEventArgs e) => CloseWith(RecurrenceDeleteChoice.SkipCurrent);

    private void OnStopFutureClick(object sender, RoutedEventArgs e) => CloseWith(RecurrenceDeleteChoice.StopFuture);

    private void OnDeleteAllClick(object sender, RoutedEventArgs e) => CloseWith(RecurrenceDeleteChoice.DeleteAll);

    private void OnCancelClick(object sender, RoutedEventArgs e) => CloseWith(RecurrenceDeleteChoice.None);

    private void CloseWith(RecurrenceDeleteChoice choice)
    {
        Choice = choice;
        Close();
    }
}
