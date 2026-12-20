namespace Buoy.Core;

public sealed class Person
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Color { get; init; } = "#4C8DFF";
    public string? Note { get; init; }
    /// <summary>头像文件名（位于本机 Buoy\avatars 下）；为空时用首字圆形头像。</summary>
    public string? AvatarPath { get; init; }
    public string? Title { get; init; }
    public string? Department { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public int SortOrder { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}
