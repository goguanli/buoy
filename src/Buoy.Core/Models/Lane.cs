namespace Buoy.Core;

public sealed class Lane
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Color { get; init; } = "#4C8DFF";
    public int SortOrder { get; init; }
}
