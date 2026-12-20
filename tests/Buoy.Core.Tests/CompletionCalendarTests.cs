using Buoy.Core;

namespace Buoy.Core.Tests;

public sealed class CompletionCalendarTests
{
    [Fact]
    public void MonthGrid_StartsOnMonday_AndCoversSixWeeks()
    {
        // 2026-12-01 是周二，网格应从 2026-11-30（周一）开始
        var grid = CompletionCalendar.MonthGrid(new DateTime(2026, 12, 1));

        Assert.Equal(42, grid.Count);
        Assert.Equal(DayOfWeek.Monday, grid[0].DayOfWeek);
        Assert.Equal(new DateTime(2026, 11, 30), grid[0]);
        Assert.Equal(new DateTime(2027, 1, 10), grid[41]);
    }

    [Fact]
    public void MonthGrid_MonthStartingMonday_StartsOnFirstDay()
    {
        // 2026-06-01 是周一
        var grid = CompletionCalendar.MonthGrid(new DateTime(2026, 6, 1));

        Assert.Equal(new DateTime(2026, 6, 1), grid[0]);
        Assert.Equal(DayOfWeek.Monday, grid[0].DayOfWeek);
    }

    [Fact]
    public void GroupByCompletionDate_GroupsByLocalDate_AndOrdersNewestFirst()
    {
        var day = new DateTime(2026, 12, 1, 9, 0, 0);
        var tasks = new[]
        {
            new TaskItem { Id = "a", Title = "A", CompletedAt = new DateTimeOffset(day.AddHours(2)) },
            new TaskItem { Id = "b", Title = "B", CompletedAt = new DateTimeOffset(day.AddHours(6)) },
            new TaskItem { Id = "c", Title = "C", CompletedAt = new DateTimeOffset(day.AddDays(1)) }
        };

        var grouped = CompletionCalendar.GroupByCompletionDate(tasks, new HashSet<long>());

        Assert.Equal(2, grouped.Count);
        var first = grouped[day.Date];
        Assert.Equal(2, first.Count);
        Assert.Equal("b", first[0].Id);
        Assert.Equal("a", first[1].Id);
    }

    [Fact]
    public void GroupByCompletionDate_IncludesDoneStageTasks_UsingUpdatedAtFallback()
    {
        var updated = new DateTimeOffset(new DateTime(2026, 11, 15, 18, 30, 0));
        var tasks = new[]
        {
            new TaskItem { Id = "a", Title = "A", StageId = 9, UpdatedAt = updated },
            new TaskItem { Id = "b", Title = "B", StageId = 1, UpdatedAt = updated }
        };

        var grouped = CompletionCalendar.GroupByCompletionDate(tasks, new HashSet<long> { 9 });

        Assert.Single(grouped);
        Assert.Equal("a", Assert.Single(grouped[updated.LocalDateTime.Date]).Id);
    }
}
