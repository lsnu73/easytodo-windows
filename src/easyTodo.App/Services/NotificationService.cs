using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using easyTodo.Core.Models;
using Serilog;

namespace easyTodo.App.Services;

public enum NotificationKind
{
    TodoDue,
    Overdue,
    SoftwareError,
    AiConfiguration,
    ReminderScan,
    Milestone,
}

public enum NotificationActionKind
{
    OpenTask,
    OpenAiSettings,
    CompleteTask,
    RescanReminders,
    SnoozeTask,
    OpenLogs,
    CopyErrorInfo,
}

public sealed record NotificationAction(string Label, NotificationActionKind Kind, string? Payload = null);

public sealed record AppNotification(
    Guid Id,
    NotificationKind Kind,
    string Title,
    string Message,
    DateTimeOffset OccurredAt,
    bool IsRead,
    Guid? TaskId,
    string? SourceKey,
    NotificationAction? Action)
{
    /// <summary>通知实际发布时刻；OccurredAt 对到期/逾期类是业务时间（提醒/截止时间），信封右上角展示用这个。</summary>
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>系统错误类通知的异常全文（消息+堆栈），信纸展开与复制报错信息用；其他类型为 null。</summary>
    public string? Detail { get; init; }

    public string TypeLabel => Kind switch
    {
        NotificationKind.TodoDue => "待办到期",
        NotificationKind.Overdue => "待办逾期",
        NotificationKind.SoftwareError => "系统错误",
        NotificationKind.AiConfiguration => "AI 配置错误",
        NotificationKind.ReminderScan => "提醒扫描异常",
        NotificationKind.Milestone => "里程碑",
        _ => "通知",
    };
}

public sealed class NotificationService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private ObservableCollection<AppNotification> _items = [];

    public event Action<AppNotification>? Published;
    public event Action? Changed;

    public IReadOnlyList<AppNotification> Notifications
    {
        get { lock (_gate) return _items.ToList(); }
    }

    public int UnreadCount
    {
        get { lock (_gate) return _items.Count(item => !item.IsRead); }
    }

    public NotificationService(string? filePath = null, TimeProvider? clock = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "easyTodo", "data", "notifications.json");
        _clock = clock ?? TimeProvider.System;
        Load();
    }

    public AppNotification? Publish(
        NotificationKind kind,
        string title,
        string message,
        Guid? taskId = null,
        string? sourceKey = null,
        NotificationAction? action = null,
        DateTimeOffset? occurredAt = null,
        string? detail = null)
    {
        var now = _clock.GetLocalNow();
        var timestamp = occurredAt ?? now;
        lock (_gate)
        {
            Prune(now);
            if (timestamp < now - TimeSpan.FromDays(7)) return null;
            if (sourceKey is not null && _items.Any(item =>
                    item.Kind == kind && item.SourceKey == sourceKey))
                return null;
            // 逾期接手到期提醒：同一待办进入逾期后，通知中心只保留逾期记录
            if (kind == NotificationKind.Overdue && taskId is { } overdueTaskId)
                RemoveTaskReminders(overdueTaskId, NotificationKind.TodoDue);

            var item = new AppNotification(
                Guid.NewGuid(), kind, title, message, timestamp, false, taskId, sourceKey, action)
            {
                PublishedAt = now,
                Detail = detail,
            };
            _items.Insert(0, item);
            Save();
            Published?.Invoke(item);
            Changed?.Invoke();
            return item;
        }
    }

    public void MarkRead(Guid id)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(notification => notification.Id == id);
            if (item is null || item.IsRead) return;
            var index = _items.IndexOf(item);
            _items[index] = item with { IsRead = true };
            Save();
            Changed?.Invoke();
        }
    }

    public void MarkAllRead()
    {
        lock (_gate)
        {
            if (_items.All(item => item.IsRead)) return;
            _items = new ObservableCollection<AppNotification>(_items.Select(item => item with { IsRead = true }));
            Save();
            Changed?.Invoke();
        }
    }

    public bool Delete(Guid id)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(notification => notification.Id == id);
            if (item is null) return false;
            _items.Remove(item);
            Save();
            Changed?.Invoke();
            return true;
        }
    }

    /// <summary>完成待办后清掉该待办的到期/逾期提醒通知，返回删除条数。</summary>
    public int DeleteTaskReminders(Guid taskId)
    {
        lock (_gate)
        {
            var removed = RemoveTaskReminders(taskId);
            if (removed == 0) return 0;
            Save();
            Changed?.Invoke();
            return removed;
        }
    }

    private int RemoveTaskReminders(Guid taskId, NotificationKind? kind = null)
    {
        var matches = _items.Where(item => item.TaskId == taskId &&
                                           (item.Kind is NotificationKind.TodoDue or NotificationKind.Overdue) &&
                                           (kind is null || item.Kind == kind)).ToList();
        foreach (var item in matches) _items.Remove(item);
        return matches.Count;
    }

    /// <summary>任务完成或提醒时刻已变化后，清理通知中心里不再对应当前待办的到期/逾期通知。</summary>
    public int DeleteStaleTaskReminders(IEnumerable<TodoTask> tasks)
    {
        var tasksById = tasks
            .GroupBy(task => task.Id)
            .ToDictionary(group => group.Key, group => group.Last());
        if (tasksById.Count == 0) return 0;
        lock (_gate)
        {
            var removed = 0;
            for (var i = _items.Count - 1; i >= 0; i--)
            {
                if (!TaskReminderCleanup.IsStale(_items[i], tasksById)) continue;
                _items.RemoveAt(i);
                removed++;
            }
            if (removed == 0) return 0;
            Save();
            Changed?.Invoke();
            return removed;
        }
    }

    public void DeleteAll()
    {
        lock (_gate)
        {
            if (_items.Count == 0) return;
            _items = [];
            Save();
            Changed?.Invoke();
        }
    }

    public void PruneExpired()
    {
        lock (_gate)
        {
            var before = _items.Count;
            Prune(_clock.GetLocalNow());
            if (_items.Count == before) return;
            Save();
            Changed?.Invoke();
        }
    }

    private void Prune(DateTimeOffset now)
    {
        var cutoff = now - TimeSpan.FromDays(7);
        _items = new ObservableCollection<AppNotification>(_items.Where(item => item.OccurredAt >= cutoff));
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var state = JsonSerializer.Deserialize<NotificationState>(File.ReadAllText(_filePath), JsonOptions);
            if (state?.Notifications is null) return;
            var cutoff = _clock.GetLocalNow() - TimeSpan.FromDays(7);
            var removed = false;
            foreach (var item in state.Notifications)
            {
                if (item is null || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Title) ||
                    string.IsNullOrWhiteSpace(item.Message) || !Enum.IsDefined(item.Kind) || item.OccurredAt < cutoff)
                {
                    Log.Warning("通知记录已丢弃无效或过期条目");
                    removed = true;
                    continue;
                }
                var normalized = NormalizeTerminology(item);
                if (!ReferenceEquals(normalized, item)) removed = true; // 术语迁移后回写一次
                _items.Add(normalized);
            }
            _items = new ObservableCollection<AppNotification>(_items.OrderByDescending(item => item.OccurredAt));
            if (removed) Save();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "notifications.json 收敛加载失败，按空通知列表启动");
            _items = [];
        }
    }

    /// <summary>旧记录里「完成代办」等按钮文案随全局术语更名为「待办」。</summary>
    private static AppNotification NormalizeTerminology(AppNotification item) =>
        item.Action is { } action && action.Label is { } label && label.Contains("代办", StringComparison.Ordinal)
            ? item with { Action = action with { Label = label.Replace("代办", "待办", StringComparison.Ordinal) } }
            : item;

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new NotificationState(_items.ToList()), JsonOptions));
            File.Move(tmp, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "notifications.json 写入失败，通知仅保留在本次运行");
        }
    }

    private sealed record NotificationState(List<AppNotification> Notifications);
}
