using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace easyTodo.App.Views;

/// <summary>
/// 资料卷风格的单行输入弹窗（替换系统默认输入框）：纸质边框 + 牛皮纸配色 + 实时校验提示。
/// 校验回调返回（提示文案, 是否错误）；错误时阻止提交。
/// </summary>
public sealed class PaperInputDialog : Window
{
    public delegate (string? Message, bool IsError) InputCheck(string text);

    private readonly TextBox _input;
    private readonly TextBlock _note;
    private readonly InputCheck? _check;
    private readonly Button _ok;

    private PaperInputDialog(string title, string description, string label, string initial, InputCheck? check)
    {
        _check = check;
        Title = title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var stack = new StackPanel();
        var header = new Grid { Background = Brushes.Transparent };
        header.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = SettingsDocumentsOverlay.Serif(),
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(SettingsDocumentsOverlay.Ink),
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch (InvalidOperationException) { }
        };
        stack.Children.Add(header);

        stack.Children.Add(new Border
        {
            Height = 2,
            Margin = new Thickness(0, 8, 0, 0),
            Background = new SolidColorBrush(SettingsDocumentsOverlay.Brass),
            Opacity = .65,
        });

        if (!string.IsNullOrWhiteSpace(description))
        {
            stack.Children.Add(new TextBlock
            {
                Text = description,
                FontFamily = SettingsDocumentsOverlay.Serif(),
                FontSize = 11.5,
                Foreground = new SolidColorBrush(SettingsDocumentsOverlay.Muted),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
            });
        }

        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = SettingsDocumentsOverlay.Serif(),
            FontSize = 12.5,
            Foreground = new SolidColorBrush(SettingsDocumentsOverlay.Body),
            Margin = new Thickness(0, 12, 0, 0),
        });

        _input = new TextBox
        {
            Text = initial,
            Height = 34,
            Margin = new Thickness(0, 4, 0, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = SettingsDocumentsOverlay.Serif(),
            FontSize = 13,
            Foreground = new SolidColorBrush(SettingsDocumentsOverlay.Ink),
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFD, 0xF6)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xB9, 0xA3, 0x77)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 4, 8, 4),
            CaretBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x54, 0x33)),
        };
        _input.TextChanged += (_, _) => UpdateNote();
        _input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Accept();
        };
        stack.Children.Add(_input);

        _note = new TextBlock
        {
            FontFamily = SettingsDocumentsOverlay.Serif(),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 16,
            Margin = new Thickness(0, 6, 0, 0),
        };
        stack.Children.Add(_note);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        var cancel = SettingsDocumentsOverlay.CreatePaperButton("取消");
        cancel.Width = 76;
        cancel.Height = 30;
        cancel.IsCancel = true;
        cancel.Click += (_, _) => DialogResult = false;
        _ok = SettingsDocumentsOverlay.CreatePaperButton("确定");
        _ok.Width = 76;
        _ok.Height = 30;
        _ok.IsDefault = true;
        _ok.BorderBrush = new SolidColorBrush(SettingsDocumentsOverlay.Brass);
        _ok.Foreground = new SolidColorBrush(SettingsDocumentsOverlay.Ink);
        _ok.Click += (_, _) => Accept();
        buttons.Children.Add(cancel);
        buttons.Children.Add(_ok);
        stack.Children.Add(buttons);

        Content = new Grid
        {
            Margin = new Thickness(22),
            Children =
            {
                new Border
                {
                    Width = 400,
                    CornerRadius = new CornerRadius(3),
                    BorderBrush = new SolidColorBrush(SettingsDocumentsOverlay.Brown),
                    BorderThickness = new Thickness(1.5),
                    Background = new LinearGradientBrush(
                        Color.FromRgb(0xFF, 0xFD, 0xF6), Color.FromRgb(0xFA, 0xF3, 0xE0), 90),
                    Padding = new Thickness(20, 16, 20, 16),
                    Effect = new DropShadowEffect
                    {
                        BlurRadius = 20,
                        ShadowDepth = 3,
                        Direction = 270,
                        Color = Colors.Black,
                        Opacity = .28,
                    },
                    Child = stack,
                },
            },
        };

        Loaded += (_, _) =>
        {
            _input.Focus();
            _input.SelectAll();
            UpdateNote();
        };
    }

    public static string? Show(
        Window? owner,
        string title,
        string description,
        string label,
        string initial,
        InputCheck? check = null)
    {
        var dialog = new PaperInputDialog(title, description, label, initial, check) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._input.Text.Trim() : null;
    }

    private void Accept()
    {
        var (message, isError) = Check();
        if (isError && message is not null)
        {
            SetNote(message, isError: true);
            _input.Focus();
            return;
        }
        DialogResult = true;
    }

    private void UpdateNote()
    {
        var (message, isError) = Check();
        SetNote(message, isError);
    }

    private (string? Message, bool IsError) Check() => _check?.Invoke(_input.Text.Trim()) ?? (null, false);

    private void SetNote(string? message, bool isError)
    {
        _note.Text = message ?? string.Empty;
        _note.Foreground = new SolidColorBrush(isError ? SettingsDocumentsOverlay.Red : SettingsDocumentsOverlay.Muted);
    }
}
