namespace Buoy.Core;

public sealed class Item
{
    public required string Id { get; init; }
    public long CabinetId { get; init; }
    public required string Name { get; init; }
    public string? Spot { get; init; }
    public string? Quantity { get; init; }
    public string? Note { get; init; }
    public string? Category { get; init; }
    public string? Photo { get; init; }
    public string Status { get; init; } = ItemStatus.Normal;
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public static class ItemStatus
{
    public const string Normal = "正常";
    public const string OutOfStock = "缺货";

    public static readonly string[] All = [Normal, OutOfStock];

    public static string Normalize(string? status) =>
        status is OutOfStock ? OutOfStock : Normal;
}
