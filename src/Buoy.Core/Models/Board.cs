namespace Buoy.Core;

public sealed class Board
{
    public IReadOnlyList<Lane> Lanes { get; init; } = [];
    public IReadOnlyList<Stage> Stages { get; init; } = [];
    public IReadOnlyList<TaskItem> Tasks { get; init; } = [];
}

public sealed record BoardSummary(int Total, int Completed, int InProgress, double OverallProgress);
