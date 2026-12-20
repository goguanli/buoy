namespace Buoy.Core;

public sealed class Cabinet
{
    public static readonly string[] Palette =
        ["#4C8DFF", "#7FB0FF", "#B07CFF", "#F5A524", "#FF7A5C", "#33D69F", "#FF5D6C", "#7F8EA6"];

    public long Id { get; init; }
    public long? ParentId { get; init; }
    public required string Name { get; init; }
    public required string Color { get; init; }
    public int SortOrder { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}