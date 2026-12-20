namespace Buoy.Core;

public sealed class TaskItem
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public long LaneId { get; init; }
    public long StageId { get; init; }
    public double Progress { get; init; }
    public string? Note { get; init; }
    public TaskPriority Priority { get; init; }
    public string? LatestLogText { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public DateTimeOffset? StartAt { get; init; }
    public DateTimeOffset? EndAt { get; init; }
    /// <summary>负责人人物卡 id；Owner 为解析后的显示名。</summary>
    public string? OwnerId { get; init; }
    public string? OwnerColor { get; init; }
    public string? OwnerAvatarPath { get; init; }
    public IReadOnlyList<string> MemberIds { get; init; } = [];
    public string? Owner { get; init; }
    public IReadOnlyList<string> Members { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>卡片自定义颜色（#RRGGBB）；null 表示默认白色。</summary>
    public string? CardColor { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    /// <summary>归档时间；非空表示已从看板移入归档。</summary>
    public DateTimeOffset? ArchivedAt { get; init; }
    public int SortOrder { get; init; }
    public string? StageReason { get; init; }
    public IReadOnlyList<SubtaskItem> Subtasks { get; init; } = [];
}