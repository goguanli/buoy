namespace Buoy.Core;

public sealed record TaskEdit(
    string Title,
    double Progress,
    string? Note,
    TaskPriority Priority,
    long LaneId,
    long StageId,
    DateTimeOffset? StartAt,
    DateTimeOffset? EndAt,
    string? OwnerId,
    IReadOnlyList<string> MemberIds,
    string? ChangeNote,
    IReadOnlyList<string>? Tags = null,
    string? CardColor = null);