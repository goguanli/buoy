namespace Buoy.Core;

public sealed class WorkLog
{
    public required string Id { get; init; }
    public string? TaskId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public int Minutes { get; init; }
    public double DeltaQty { get; init; }
    public string? Note { get; init; }
}
