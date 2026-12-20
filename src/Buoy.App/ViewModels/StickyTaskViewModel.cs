using System.Windows.Media;

namespace Buoy.App.ViewModels;

/// <summary>桌面任务便签的展示快照：每次看板刷新后重新生成，保证便签和看板指向同一个任务。</summary>
public sealed class StickyTaskViewModel
{
    public StickyTaskViewModel(TaskCardViewModel task)
    {
        TaskId = task.Id;
        Title = task.Title;
        StageName = task.StageName;
        StageBrush = task.StageBrush;
        StageSoftBrush = task.StageSoftBrush;
        PriorityLabel = task.PriorityLabel;
        PriorityBrush = task.PriorityBrush;
        PrioritySoftBrush = task.PrioritySoftBrush;
        Progress = task.Progress;
        ProgressText = task.ProgressText;
        HasProgress = task.Progress > 0;
        DueText = task.DueText;
        DueBrush = task.DueBrush;
        DueSoftBrush = task.DueSoftBrush;
        HasDue = task.HasDue;
        IsDone = task.IsDone;
        HasSubtasks = task.HasSubtasks;
        ProgressTooltip = HasSubtasks
            ? task.ProgressTooltip
            : IsDone ? "已完成的任务不可调整进度" : "拖动或点击调整进度";
        MetaText = "与看板同步";

        Note = task.Note;

        if (task.HasCardColor)
        {
            PaperBrush = UiPalette.TintOn(task.CardColor!, 0x22, Color.FromRgb(0xFD, 0xFE, 0xFF));
            PaperBorderBrush = UiPalette.TintOn(task.CardColor!, 0x80, Color.FromRgb(0xF2, 0xF7, 0xFD));
            HeadBrush = UiPalette.TintOn(task.CardColor!, 0x14, Color.FromRgb(0xFF, 0xFF, 0xFF));
        }
        else
        {
            PaperBrush = UiPalette.Get("#FDFEFF");
            PaperBorderBrush = UiPalette.Get("#DCE7F5");
            HeadBrush = UiPalette.Get("#F5F9FF");
        }
    }

    public string TaskId { get; }
    public string Title { get; }
    public string StageName { get; }
    public Brush StageBrush { get; }
    public Brush StageSoftBrush { get; }
    public string PriorityLabel { get; }
    public Brush PriorityBrush { get; }
    public Brush PrioritySoftBrush { get; }
    public double Progress { get; }
    public string ProgressText { get; }
    public bool HasProgress { get; }
    public bool HasSubtasks { get; }
    public bool CanScrub => !IsDone && !HasSubtasks;
    public string ProgressTooltip { get; }
    public string DueText { get; }
    public Brush DueBrush { get; }
    public Brush DueSoftBrush { get; }
    public bool HasDue { get; }
    public bool IsDone { get; }
    public bool CanComplete => !IsDone;
    public string MetaText { get; }
    /// <summary>任务详情富文本原文，便签内联编辑器直接载入/保存。</summary>
    public string? Note { get; }
    public Brush PaperBrush { get; }
    public Brush PaperBorderBrush { get; }
    public Brush HeadBrush { get; }
    public Brush NoteTextBrush { get; } = UiPalette.Get("#223049");
    public Brush NoteMutedBrush { get; } = UiPalette.Get("#6B7A90");
    public Brush TrackBrush { get; } = UiPalette.Get("#E7EEF8");
    public Brush InputBackgroundBrush { get; } = UiPalette.Get("#F4F8FE");
    public Brush InputBorderBrush { get; } = UiPalette.Get("#D9E4F2");
    public string DoneHint => "已完成 · 便签会停留在这里，直到你收回";
}
