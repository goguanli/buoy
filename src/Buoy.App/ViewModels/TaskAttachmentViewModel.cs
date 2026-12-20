using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Buoy.App.Services;
using Buoy.Core;

namespace Buoy.App.ViewModels;

/// <summary>任务详情里的附件行：只记录原文件或文件夹路径，移动或改名后会标记为失效。</summary>
public sealed class TaskAttachmentViewModel
{
    private static readonly string[] ImageExtensions =
        [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".svg", ".ico", ".heic"];

    private static readonly string[] DocumentExtensions =
        [".doc", ".docx", ".rtf", ".txt", ".md", ".wps"];

    private static readonly string[] SheetExtensions =
        [".xls", ".xlsx", ".csv", ".et"];

    private static readonly string[] SlideExtensions =
        [".ppt", ".pptx", ".dps"];

    private static readonly string[] ArchiveExtensions =
        [".zip", ".rar", ".7z", ".tar", ".gz", ".bz2"];

    private static readonly string[] MediaExtensions =
        [".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".mp4", ".mov", ".avi", ".mkv", ".wmv"];

    public TaskAttachmentViewModel(TaskAttachment attachment)
    {
        Source = attachment;
        Id = attachment.Id;
        TaskId = attachment.TaskId;
        FileName = attachment.FileName;
        FullPath = attachment.FilePath;
        IsFolder = attachment.IsFolder;
        CreatedAt = attachment.CreatedAt;

        var size = attachment.Size;
        if (!string.IsNullOrWhiteSpace(FullPath))
        {
            if (IsFolder)
            {
                Exists = Directory.Exists(FullPath);
            }
            else
            {
                var info = new FileInfo(FullPath);
                Exists = info.Exists;
                if (Exists)
                {
                    // 链接方式下始终显示磁盘上的当前大小，原文件改动后随之变化。
                    size = info.Length;
                }
            }
        }

        SizeBytes = size;
        SizeText = IsFolder ? "文件夹" : FormatSize(size);
        TimeText = attachment.CreatedAt.ToLocalTime().ToString("MM-dd HH:mm");
        var missingText = IsFolder ? "文件夹已移动或重命名" : "原文件已移动或重命名";
        MetaText = Exists
            ? $"{SizeText} · 链接于 {TimeText}"
            : $"{SizeText} · 链接于 {TimeText} · {missingText}";
        // 工具栏下方的紧凑标签条空间有限，失效时直接给出结论，避免被省略号截断。
        ShortMetaText = Exists
            ? $"{SizeText} · 链接于 {TimeText}"
            : missingText;
        MetaBrush = UiPalette.Get(Exists ? "#8B97AB" : "#B26B00");
        ToolTip = Exists
            ? IsFolder
                ? $"{FileName}\n{FullPath}\n双击打开文件夹（链接本地路径）"
                : $"{FileName}\n{FullPath}\n双击打开（链接原文件）"
            : IsFolder
                ? $"{FileName}\n文件夹已不在这个位置：\n{FullPath}\n移动或重命名后链接会失效，请移除后重新添加。"
                : $"{FileName}\n原文件已不在这个位置：\n{FullPath}\n移动或重命名后链接会失效，请移除后重新添加。";

        var (badge, color) = Describe(FileName, IsFolder);
        BadgeText = badge;
        BadgeBrush = UiPalette.Get(color);
        BadgeSoftBrush = UiPalette.Soft(color, 0x1F);
        Icon = string.IsNullOrWhiteSpace(FullPath)
            ? null
            : ShellIconService.GetIcon(FullPath, IsFolder);
    }

    public TaskAttachment Source { get; }
    public string Id { get; }
    public string TaskId { get; }
    public string FileName { get; }
    public DateTimeOffset CreatedAt { get; }
    public string FullPath { get; }
    public bool IsFolder { get; }
    public bool Exists { get; }
    public long SizeBytes { get; }
    public string SizeText { get; }
    public string TimeText { get; }
    public string MetaText { get; }
    public string ShortMetaText { get; }
    public Brush MetaBrush { get; }
    public string ToolTip { get; }
    public string BadgeText { get; }
    public Brush BadgeBrush { get; }
    public Brush BadgeSoftBrush { get; }
    public ImageSource? Icon { get; }

    // 图片能否在浮标内直接预览/内嵌，取决于系统解码器；这里只按扩展名初筛。
    public static bool IsImage(string fileName) =>
        ImageExtensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    public static string FormatSize(long bytes) => bytes switch
    {
        < 0 => "0 B",
        < 1024 => $"{bytes} B",
        < 1024L * 1024 => (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB",
        < 1024L * 1024 * 1024 => (bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
        _ => (bytes / (1024.0 * 1024 * 1024)).ToString("0.##", CultureInfo.InvariantCulture) + " GB"
    };

    private static (string Badge, string Color) Describe(string fileName, bool isFolder)
    {
        if (isFolder)
        {
            return ("DIR", "#E0A93B");
        }

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var color = extension switch
        {
            ".pdf" => "#D94550",
            _ when ImageExtensions.Contains(extension) => "#7B5BD6",
            _ when DocumentExtensions.Contains(extension) => "#2F6FE4",
            _ when SheetExtensions.Contains(extension) => "#15855F",
            _ when SlideExtensions.Contains(extension) => "#B87400",
            _ when ArchiveExtensions.Contains(extension) => "#66748A",
            _ when MediaExtensions.Contains(extension) => "#C0437F",
            _ => "#66748A"
        };

        var badge = extension.Length > 1 ? extension[1..].ToUpperInvariant() : "";
        if (badge.Length > 4)
        {
            badge = badge[..4];
        }

        return (badge.Length == 0 ? "FILE" : badge, color);
    }
}
