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
    Undated,
    Trash,
}

/// <summary>任务条目上的小芯片（time/nd/rem/rep/step/chain）。</summary>
public sealed record ChipViewModel(string Text, string Kind);

/// <summary>
/// 列表中的单个任务条目（对应交互模型 .titem）。
/// <paramref name="stepIndex"/>/​<paramref name="stepCount"/> = 该条目在分步任务族内的序号与族内总步数
///（序号 1 起步，0 = 不显示；2026-11-22 用户口径「重复」属性后显示 当前待办序号/分步任务总待办数，
/// 序与时间线一致：前置就绪分层、层内 UpdatedAt）。
/// <paramref name="dueOverride"/> = 重复任务虚拟展开实例的显示时间（2026-11-22：明天/近7天纸按发生日展开，
/// 同一任务可出现多行，时间芯片/逾期判定用实例时间而非任务记录的 DueAt；null = 用 Task.DueAt）。
/// </summary>
public partial class TaskItemViewModel(TodoTask task, int stepTotal = 0, int stepDone = 0, bool hasParent = false,
    int stepIndex = 0, int stepCount = 0, DateTimeOffset? dueOverride = null) : ObservableObject
{
    public TodoTask Task { get; } = task;

    public Guid Id => Task.Id;

    /// <summary>条目实际展示的截止时间（虚拟展开实例 = 发生日 + 原时刻；普通行 = Task.DueAt）。</summary>
    public DateTimeOffset? EffectiveDue { get; } = dueOverride ?? task.DueAt;

    /// <summary>近 7 天视图的日期分组标签（按行设置；2026-11-22 起虚拟展开实例同任务多行各有组标签）。</summary>
    public string? WeekGroup { get; set; }

    [ObservableProperty] private string _title = task.Title;

    [ObservableProperty] private bool _isDone = task.Status == TaskStatus.Completed;

    [ObservableProperty] private ObservableCollection<ChipViewModel> _chips = [];

    public bool ShowRestore { get; set; }

    public void RefreshChips(DateTimeOffset now, string deviceId)
    {
        var chips = new ObservableCollection<ChipViewModel>();
        if (EffectiveDue is { } due)
        {
            var local = due.LocalDateTime;
            var sameDay = local.Date == now.LocalDateTime.Date;
            // 逾期红色（2026-11-22 用户口径）：设置的时间已过且未完成 → 时间芯片转红；已完成不染红
            var overdue = Task.Status == TaskStatus.Active && due < now;
            chips.Add(new ChipViewModel((sameDay ? "" : $"{local.Month}/{local.Day} ") + local.ToString("HH:mm"),
                overdue ? "timeod" : "time"));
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

        // 分步序号芯片（紧随「重复」属性之后；无重复时占同一位置）
        if (stepIndex > 0)
            chips.Add(new ChipViewModel($"{stepIndex}/{stepCount}", "stepidx"));

        if (stepTotal > 0)
            chips.Add(new ChipViewModel($"▤ {stepDone}/{stepTotal} 步", "step"));

        if (hasParent)
            chips.Add(new ChipViewModel("⛓ 有先后", "chain"));

        Chips = chips;
        OnPropertyChanged(nameof(Chips));
    }
}
