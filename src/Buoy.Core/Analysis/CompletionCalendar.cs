using System;
using System.Collections.Generic;
using System.Linq;

namespace Buoy.Core;

/// <summary>统计页「完成日历」：按本地日期归组已完成任务，并生成周一开头的 6 行月视图。</summary>
public static class CompletionCalendar
{
    /// <summary>完成时间（本地时刻）：优先 completed_at，历史数据回退到 updated_at。</summary>
    public static DateTimeOffset CompletionMoment(TaskItem task) =>
        task.CompletedAt?.ToLocalTime() ?? task.UpdatedAt.ToLocalTime();

    public static DateTime CompletionDate(TaskItem task) => CompletionMoment(task).Date;

    /// <summary>以周一为首列、固定 6 行（42 格）的月视图日期序列。</summary>
    public static IReadOnlyList<DateTime> MonthGrid(DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var offset = ((int)first.DayOfWeek + 6) % 7;
        var start = first.AddDays(-offset);
        return Enumerable.Range(0, 42).Select(index => start.AddDays(index)).ToList();
    }

    /// <summary>把已完成任务按完成日期分组，同一天内按完成时刻倒序。</summary>
    public static Dictionary<DateTime, List<TaskItem>> GroupByCompletionDate(
        IEnumerable<TaskItem> tasks, IReadOnlySet<long> doneStageIds) =>
        tasks.Where(task => task.CompletedAt is not null || doneStageIds.Contains(task.StageId))
            .GroupBy(CompletionDate)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(CompletionMoment).ToList());
}
