namespace Buoy.Core;

public sealed class TaskLog
{
    public required string Id { get; init; }
    public required string TaskId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public string Kind { get; init; } = TaskLogKind.Note;
    public string Text { get; init; } = "";
    public string? Detail { get; init; }
}

public static class TaskLogKind
{
    public const string Created = "created";
    public const string Stage = "stage";
    public const string Note = "note";
    public const string Done = "done";
    /// <summary>详情页里用户主动发表的评论，与系统流程记录分开显示。</summary>
    public const string Comment = "comment";
}

public sealed class TaskLogView
{
    public required TaskLog Log { get; init; }
    public required string TaskTitle { get; init; }
    public required string LaneName { get; init; }
    public required string StageName { get; init; }
}
