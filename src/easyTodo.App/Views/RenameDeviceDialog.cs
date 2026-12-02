using System.Windows;
using System.Windows.Controls;

namespace easyTodo.App.Views;

/// <summary>单行文本输入对话框（同步设备名等）。返回 null 表示取消。</summary>
public sealed class RenameDeviceDialog : Window
{
    private readonly TextBox _input;

    private RenameDeviceDialog(string title, string initial)
    {
        Title = title;
        Width = 380;
        Height = 168;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var label = new TextBlock { Text = "设备名会在本机同步设置与主机设备列表中显示。", TextWrapping = TextWrapping.Wrap };
        root.Children.Add(label);

        _input = new TextBox { Text = initial, MaxLength = 40, FontSize = 13, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 10, 0, 0) };
        Grid.SetRow(_input, 1);
        root.Children.Add(_input);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "确定", IsDefault = true, Width = 76, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "取消", IsCancel = true, Width = 76, Height = 28 };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 3);
        root.Children.Add(buttons);

        Content = root;
        Loaded += (_, _) =>
        {
            _input.Focus();
            _input.SelectAll();
        };
    }

    public static string? Show(Window? owner, string title, string initial)
    {
        var dialog = new RenameDeviceDialog(title, initial) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._input.Text.Trim() : null;
    }
}