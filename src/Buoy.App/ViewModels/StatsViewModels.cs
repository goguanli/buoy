using System.Collections.Generic;
using System.Windows.Media;

namespace Buoy.App.ViewModels;

public sealed class LaneStatViewModel
{
    public required string Name { get; init; }
    public required Brush ColorBrush { get; init; }
    public required string DetailText { get; init; }
    public required double Progress { get; init; }
    public required string ProgressText { get; init; }
}

public sealed class PriorityStatViewModel
{
    public required string Label { get; init; }
    public required string CountText { get; init; }
    public required double Ratio { get; init; }
    public required Brush Brush { get; init; }
}

public sealed class DueItemViewModel
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Meta { get; init; }
    public required string DueText { get; init; }
    public required Brush DueBrush { get; init; }
    public required Brush PriorityBrush { get; init; }
}

public sealed class WeekBarViewModel
{
    public required string Label { get; init; }
    public required string CountText { get; init; }
    public required double Ratio { get; init; }
    public double BarHeight => System.Math.Max(3, Ratio * 84);
}

/// <summary>完成日历的一格：日期、当天完成数量与选中/今天/本月状态。</summary>
public sealed class CalendarDayViewModel : ObservableObject
{
    private bool _isSelected;

    public required System.DateTime Date { get; init; }
    public required string DayText { get; init; }
    public required bool IsCurrentMonth { get; init; }
    public required bool IsToday { get; init; }
    public required int Count { get; init; }

    public bool HasCompletions => Count > 0;
    public string CountText => Count > 0 ? Count.ToString() : "";

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>完成日历右侧：某天完成的任务条目。</summary>
public sealed class CompletedTaskViewModel
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Meta { get; init; }
    public required string TimeText { get; init; }
    public required Brush DotBrush { get; init; }
}

public sealed class RecordDayViewModel
{
    public required string Label { get; init; }
    public IReadOnlyList<RecordItemViewModel> Items { get; init; } = [];
}

public sealed class RecordItemViewModel
{
    public required string TaskId { get; init; }
    public required string TimeText { get; init; }
    public required string Text { get; init; }
    public required string SourceText { get; init; }
    public string? Detail { get; init; }
    public bool HasDetail { get; init; }
    public required Brush DotBrush { get; init; }
}
