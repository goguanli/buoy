namespace Buoy.Core;

public sealed class Stage
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public int SortOrder { get; init; }
    public bool IsDone { get; init; }
    public string Color { get; init; } = "#4C8DFF";
    public bool IsLocked { get; init; }
    public bool RequiresReason { get; init; }
    public bool IsStart => IsLocked && !IsDone;
    public bool IsEnd => IsLocked && IsDone;
}
