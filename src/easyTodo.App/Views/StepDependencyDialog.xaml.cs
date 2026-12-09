using System.Windows;
using System.Windows.Documents;

namespace easyTodo.App.Views;

/// <summary>虚线圆圈（未解锁步骤）点击后的处理结果。</summary>
public enum StepDependencyChoice
{
    /// <summary>取消 / Esc / 直接关窗。</summary>
    None,
    /// <summary>仍然完成该待办（前置保持未完成）。</summary>
    CompleteAnyway,
    /// <summary>完成该待办及其全部前置任务（前置边传递闭包 ∪ 父祖先链）。</summary>
    CompleteWithPrerequisites,
}

/// <summary>分步 DAG 虚线圆圈三选弹窗（easytodo.md 任务4）：点未解锁步骤时先问完成方式，再走对应写路径。</summary>
public partial class StepDependencyDialog : Window
{
    public StepDependencyChoice Choice { get; private set; } = StepDependencyChoice.None;

    public StepDependencyDialog()
    {
        InitializeComponent();
    }

    /// <summary>便捷入口：模态展示并返回所选处理方式；null = 取消 / Esc / 直接关窗。</summary>
    public static StepDependencyChoice? Show(Window owner, string stepTitle, int waitingCount)
    {
        var dialog = new StepDependencyDialog { Owner = owner };
        dialog.MessageText.Inlines.Clear();
        dialog.MessageText.Inlines.Add(new Run("当前待办“"));
        dialog.MessageText.Inlines.Add(new Bold(new Run(stepTitle)));
        dialog.MessageText.Inlines.Add(new Run("”仍有 "));
        dialog.MessageText.Inlines.Add(new Bold(new Run(waitingCount.ToString())));
        dialog.MessageText.Inlines.Add(new Run(" 个前置待办尚未完成，是否直接完成当前待办？"));
        dialog.ShowDialog();
        return dialog.Choice == StepDependencyChoice.None ? null : dialog.Choice;
    }

    private void OnCompleteAnywayClick(object sender, RoutedEventArgs e) => CloseWith(StepDependencyChoice.CompleteAnyway);

    private void OnCompleteWithPrereqsClick(object sender, RoutedEventArgs e) => CloseWith(StepDependencyChoice.CompleteWithPrerequisites);

    private void OnCancelClick(object sender, RoutedEventArgs e) => CloseWith(StepDependencyChoice.None);

    private void CloseWith(StepDependencyChoice choice)
    {
        Choice = choice;
        Close();
    }
}
