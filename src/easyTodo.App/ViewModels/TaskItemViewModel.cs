using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.App.ViewModels;

/// <summary>纸堆视图 ID（对应交互模型七张纸）。</summary>
public enum SheetViewId
{
    Today,
    Tomorrow,
    Week,
    Calendar,
    Canvas,
    Done,
    Trash,
}

/// <summary>任务条目上的小芯片。</summary>
public sealed record ChipViewModel(string Text, string Kind); // Kind: time/rem/rep/step/nd

/// <summary>
/// 列表中的单个任务条目（对应交互模型 .titem）。
/// </summary>
public partial class TaskItemViewModel(TodoTask task) : ObservableObject
{
    public TodoTask Task { get; } = task;

    public Guid Id => Task.Id;

    [ObservableProperty] private string _title = task.Title;

    [ObservableProperty] private bool _isDone = task.Status == TaskStatus.Completed;

    [ObservableProperty] private ObservableCollection<ChipViewModel> _chips = [];

    public bool ShowRestore { get; set; }

    public void RefreshChips(DateTimeOffset now, string deviceId)
    {
        var chips = new ObservableCollection<ChipViewModel>();
        if (Task.DueAt is { } due)
        {
            var sameDay = due.Date == now.Date;
            chips.Add(new ChipViewModel((sameDay ? "" : $"{due.Month}/{due.Day} ") + due.ToString("HH:mm"), "time"));
        }
        else
        {
            chips.Add(new ChipViewModel("未定时", "nd"));
        }

        if (Task.DueAt is not null && Task.Reminder is { } rem)
        {
            var text = rem.Mode switch
            {
                ReminderMode.OnTime => "准时",
                ReminderMode.Before5Minutes => "提前 5 分钟",
                ReminderMode.Before1Hour => "提前 1 小时",
                ReminderMode.Custom => $"提前 {rem.CustomOffset?.TotalMinutes:0}分钟",
                _ => "",
            };
            chips.Add(new ChipViewModel("⏰ " + text, "rem"));
        }

        if (Task.Recurrence != RecurrenceRule.None)
        {
            var text = Task.Recurrence switch
            {
                RecurrenceRule.Daily => "每天",
                RecurrenceRule.Weekly => "每周",
                RecurrenceRule.Monthly => "每月",
                RecurrenceRule.Yearly => "每年",
                RecurrenceRule.WorkdaysOnly => "只工作日",
                RecurrenceRule.HolidaysOnly => "只节假日",
                _ => "",
            };
            chips.Add(new ChipViewModel("↻ " + text, "rep"));
        }

        var children = 0; // ? 分步芯片（▤ N/M 步）待子任务统计接入（分步任务功能）
        if (children > 0) chips.Add(new ChipViewModel("▤ 0/0 步", "step"));

        Chips = chips;
        OnPropertyChanged(nameof(Chips));
    }
}
