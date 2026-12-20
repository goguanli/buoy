namespace Buoy.Core;

/// <summary>任务附件：只记录原文件的绝对路径，不复制副本；原文件移动或改名后链接失效。</summary>
public sealed class TaskAttachment
{
    public required string Id { get; init; }
    public required string TaskId { get; init; }
    /// <summary>展示用的文件名（添加时的名字）。</summary>
    public required string FileName { get; init; }
    /// <summary>原文件绝对路径，打开与定位都直接用它。</summary>
    public required string FilePath { get; init; }
    /// <summary>添加时的字节数；展示时优先读取磁盘上的当前大小。</summary>
    public long Size { get; init; }
    /// <summary>链接的是本地文件夹而不是文件。</summary>
    public bool IsFolder { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
