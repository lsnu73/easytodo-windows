using easyTodo.Core.Models;

namespace easyTodo.App.ViewModels;

public sealed record NewTaskDraft(
    string Title,
    string Details,
    DateTimeOffset? DueAt,
    ReminderRule? Reminder,
    RecurrenceRule Recurrence);
