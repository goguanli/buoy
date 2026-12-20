using System;

namespace Buoy.Core;

[Flags]
public enum TaskPriority
{
    Normal = 0,
    High = 1,
    Urgent = 2
}

public static class TaskPriorityInfo
{
    public const TaskPriority UrgentAndHigh = TaskPriority.Urgent | TaskPriority.High;

    public static bool HasUrgent(TaskPriority priority) => (priority & TaskPriority.Urgent) == TaskPriority.Urgent;

    public static bool HasHigh(TaskPriority priority) => (priority & TaskPriority.High) == TaskPriority.High;

    public static bool Matches(TaskPriority priority, TaskPriority filter) => filter == TaskPriority.Normal
        ? priority == TaskPriority.Normal
        : (priority & filter) == filter;

    public static string Label(TaskPriority priority) => (HasUrgent(priority), HasHigh(priority)) switch
    {
        (true, true) => "紧急 · 重要",
        (true, false) => "紧急",
        (false, true) => "重要",
        _ => "普通"
    };

    public static string Color(TaskPriority priority) => HasUrgent(priority)
        ? "#D94550"
        : HasHigh(priority)
            ? "#B87400"
            : "#3B7BEA";

    public static TaskPriority Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "urgent" => TaskPriority.Urgent,
        "high" => TaskPriority.High,
        "urgent+high" or "high+urgent" => UrgentAndHigh,
        _ => TaskPriority.Normal
    };

    public static string Key(TaskPriority priority) => (HasUrgent(priority), HasHigh(priority)) switch
    {
        (true, true) => "urgent+high",
        (true, false) => "urgent",
        (false, true) => "high",
        _ => "normal"
    };
}
