using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using easyTodo.App.Services;

namespace easyTodo.App.Views;

public sealed class NotificationCenter : UserControl
{
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll = new();
    private readonly Button _allButton;
    private readonly Button _unreadButton;
    private readonly Button _markAllButton;
    private readonly TextBlock _summary;
    private IReadOnlyList<AppNotification> _notifications = [];
    private bool _unreadOnly;

    public event Action<AppNotification>? NotificationActivated;
    public event Action<AppNotification>? NotificationActionRequested;
    public event Action? MarkAllReadRequested;
    public event Action? CloseRequested;

    public NotificationCenter()
    {
        Width = 410;
        Height = 560;
        Focusable = false;
        var root = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xEB, 0xD8)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x3F)),
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(8),
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 8, Direction = 270, Opacity = .38 },
        };
        Content = root;
        var layout = new Grid();
        root.Child = layout;
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(16, 13, 12, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var title = new TextBlock
        {
            Text = "通知中心",
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, SimSun"),
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x29, 0x1F)),
        };
        titles.Children.Add(title);
        _summary = new TextBlock
        {
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, SimSun"),
            FontSize = 9.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x75, 0x58)),
            Margin = new Thickness(0, 3, 0, 0),
        };
        titles.Children.Add(_summary);
        header.Children.Add(titles);
        var close = new Button
        {
            Content = "×",
            Width = 28,
            Height = 28,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 18,
            Focusable = false,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x3F)),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Top,
        };
        close.Click += (_, e) =>
        {
            e.Handled = true;
            CloseRequested?.Invoke();
        };
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        Grid.SetRow(header, 0);
        layout.Children.Add(header);

        var filters = new Grid { Margin = new Thickness(12, 0, 12, 9) };
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _allButton = FilterButton("全部", true);
        _unreadButton = FilterButton("未读", false);
        _allButton.Click += (_, _) => SetFilter(false);
        _unreadButton.Click += (_, _) => SetFilter(true);
        filters.Children.Add(_allButton);
        Grid.SetColumn(_unreadButton, 1);
        filters.Children.Add(_unreadButton);
        _markAllButton = new Button
        {
            Content = "全部已读",
            Padding = new Thickness(9, 4, 9, 4),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, SimSun"),
            FontSize = 10.5,
            Focusable = false,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3E, 0x7A, 0x5E)),
            Cursor = Cursors.Hand,
        };
        _markAllButton.Click += (_, e) =>
        {
            e.Handled = true;
            MarkAllReadRequested?.Invoke();
        };
        Grid.SetColumn(_markAllButton, 3);
        filters.Children.Add(_markAllButton);
        Grid.SetRow(filters, 1);
        layout.Children.Add(filters);

        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _scroll.Content = _list;
        Grid.SetRow(_scroll, 2);
        layout.Children.Add(_scroll);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CloseRequested?.Invoke();
        };
    }

    public void Refresh(IReadOnlyList<AppNotification> notifications)
    {
        _notifications = notifications;
        _list.Children.Clear();
        var unread = notifications.Count(item => !item.IsRead);
        _summary.Text = $"仅保留近 7 天 · 仅存于本机 · {unread} 条未读";
        _allButton.Content = $"全部 {notifications.Count}";
        _unreadButton.Content = $"未读 {unread}";
        _markAllButton.IsEnabled = unread > 0;
        PaintFilter();

        var visible = notifications
            .Where(item => !_unreadOnly || !item.IsRead)
            .OrderByDescending(item => item.OccurredAt)
            .ToList();
        if (visible.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = _unreadOnly ? "没有未读通知" : "近 7 天暂无通知",
                FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, SimSun"),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0x85, 0x60)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 80, 0, 0),
            });
            return;
        }

        for (var index = 0; index < visible.Count; index++)
        {
            var notification = visible[index];
            var card = new NotificationEnvelope { IsLastInStack = index == visible.Count - 1 };
            card.Margin = new Thickness(12, 0, 12, 0);
            card.SetNotification(notification, showCloseButton: false);
            card.SetExpanded(false);
            card.MouseEnter += (_, _) => card.SetExpanded(true);
            card.MouseLeave += (_, _) => card.SetExpanded(false);
            card.Activated += item => NotificationActivated?.Invoke(item);
            card.ActionRequested += item => NotificationActionRequested?.Invoke(item);
            _list.Children.Add(card);
        }
    }

    private void SetFilter(bool unreadOnly)
    {
        _unreadOnly = unreadOnly;
        Refresh(_notifications);
        _scroll.ScrollToTop();
    }

    private void PaintFilter()
    {
        Paint(_allButton, !_unreadOnly);
        Paint(_unreadButton, _unreadOnly);
    }

    private static Button FilterButton(string text, bool selected)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 5, 0),
            BorderThickness = new Thickness(1),
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, SimSun"),
            FontSize = 10.5,
            Focusable = false,
            Cursor = Cursors.Hand,
        };
        Paint(button, selected);
        return button;
    }

    private static void Paint(Button button, bool selected)
    {
        button.Background = new SolidColorBrush(selected
            ? Color.FromRgb(0x6F, 0x94, 0x84)
            : Color.FromArgb(0x55, 0xFF, 0xFD, 0xF6));
        button.Foreground = new SolidColorBrush(selected
            ? Colors.White
            : Color.FromRgb(0x5C, 0x4F, 0x3C));
        button.BorderBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x3F));
    }
}
