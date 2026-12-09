using System.Windows;
using System.Windows.Documents;

namespace easyTodo.App.Views;

/// <summary>列表纸删除分步待办时的删除范围。</summary>
public enum StepDeleteChoice
{
    /// <summary>取消 / Esc / 直接关窗。</summary>
    None,
    /// <summary>只删除当前待办，保留后置待办。</summary>
    DeleteCurrentOnly,
    /// <summary>删除当前待办及其全部后置待办。</summary>
    DeleteWithDependents,
}

/// <summary>删除分步待办的二选弹窗：当前待办存在后置待办时先问删除范围。</summary>
public partial class StepDeleteDialog : Window
{
    public StepDeleteChoice Choice { get; private set; } = StepDeleteChoice.None;

    public StepDeleteDialog()
    {
        InitializeComponent();
    }

    /// <summary>便捷入口：模态展示并返回所选删除范围；null = 取消 / Esc / 直接关窗。</summary>
    public static StepDeleteChoice? Show(Window owner, string taskTitle, int dependentCount)
    {
        var dialog = new StepDeleteDialog { Owner = owner };
        dialog.MessageText.Inlines.Clear();
        dialog.MessageText.Inlines.Add(new Run("当前待办“"));
        dialog.MessageText.Inlines.Add(new Bold(new Run(taskTitle)));
        dialog.MessageText.Inlines.Add(new Run("”有 "));
        dialog.MessageText.Inlines.Add(new Bold(new Run(dependentCount.ToString())));
        dialog.MessageText.Inlines.Add(new Run(" 个后置待办，请选择只删除当前待办，还是连同后置待办一起删除。"));
        dialog.ShowDialog();
        return dialog.Choice == StepDeleteChoice.None ? null : dialog.Choice;
    }

    private void OnDeleteWithDependentsClick(object sender, RoutedEventArgs e) => CloseWith(StepDeleteChoice.DeleteWithDependents);

    private void OnDeleteCurrentClick(object sender, RoutedEventArgs e) => CloseWith(StepDeleteChoice.DeleteCurrentOnly);

    private void OnCancelClick(object sender, RoutedEventArgs e) => CloseWith(StepDeleteChoice.None);

    private void CloseWith(StepDeleteChoice choice)
    {
        Choice = choice;
        Close();
    }
}
