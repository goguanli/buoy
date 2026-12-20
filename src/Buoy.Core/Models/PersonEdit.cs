namespace Buoy.Core;

/// <summary>人物卡可编辑资料；空字符串按未填写处理。</summary>
public sealed record PersonEdit(
    string Name,
    string Color,
    string? Title = null,
    string? Department = null,
    string? Phone = null,
    string? Email = null,
    string? Note = null,
    string? AvatarPath = null);
