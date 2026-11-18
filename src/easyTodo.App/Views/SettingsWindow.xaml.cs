using System.Windows;
using easyTodo.App.ViewModels;

namespace easyTodo.App.Views;

/// <summary>设置窗口（设置页宿主）：铜牌「设置」按钮打开；Notify 提示经主窗撤销纸条回显。</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel vm, Action<string> notify)
    {
        InitializeComponent();
        SettingsPage.DataContext = vm;
        vm.Notify += message => Dispatcher.Invoke(() => notify(message));
    }
}
