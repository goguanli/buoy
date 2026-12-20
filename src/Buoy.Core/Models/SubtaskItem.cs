namespace Buoy.Core;

public sealed class SubtaskItem
{
    public const int MaxTitleLength = 80;

    public required string Id { get; init; }
    public required string TaskId { get; init; }
    public required string Title { get; init; }
    public bool IsDone { get; init; }
    public DateTimeOffset? DoneAt { get; init; }
    public int SortOrder { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}
