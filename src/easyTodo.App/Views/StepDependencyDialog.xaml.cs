using System.Windows;

namespace easyTodo.App.Views;

/// <summary>虚线圆圈（未解锁步骤）点击后的处理结果。</summary>
public enum StepDependencyChoice
{
    /// <summary>取消 / Esc / 直接关窗。</summary>
    None,
    /// <summary>仍然完成该代办（前置保持未完成）。</summary>
    CompleteAnyway,
    /// <summary>完成该代办及其全部前置任务（前置边传递闭包 ∪ 父祖先链）。</summary>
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
    public static StepDependencyChoice? Show(Window owner, string stepTitle, int waitingCount, int prereqCount)
    {
        var dialog = new StepDependencyDialog { Owner = owner };
        dialog.StepTitleText.Text = stepTitle;
        dialog.WaitTextText.Text = waitingCount > 0
            ? $"这一步还没解锁（还等 {waitingCount} 项完成），要怎么处理？"
            : "这一步还没解锁（有未完成的前置要求），要怎么处理？";
        dialog.WithPrereqsButton.Content = prereqCount > 0
            ? $"完成该代办及其前置任务（连同 {prereqCount} 项一起完成）"
            : "完成该代办及其前置任务";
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
