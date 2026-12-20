using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using Buoy.App.Services;
using Buoy.Core;

namespace Buoy.App.ViewModels;

public sealed class TaskCardViewModel
{
    public TaskCardViewModel(
        TaskItem task,
        string laneName,
        string stageName,
        bool stageIsDone,
        string? stageColor = null,
        bool stageIsStart = false)
    {
        Id = task.Id;
        LaneId = task.LaneId;
        StageId = task.StageId;
        LaneName = laneName;
        StageName = stageName;
        StageBrush = UiPalette.Get(stageColor ?? "#4C8DFF");
        StageSoftBrush = UiPalette.Soft(stageColor ?? "#4C8DFF", 0x1F);
        OwnerId = task.OwnerId;
        MemberIds = task.MemberIds;
        Title = task.Title;
        Progress = task.Progress;
        Note = task.Note;
        Priority = task.Priority;
        IsUrgent = TaskPriorityInfo.HasUrgent(task.Priority);
        StartAt = task.StartAt;
        EndAt = task.EndAt;
        Owner = task.Owner;
        Members = task.Members;
        Tags = task.Tags;
        CardColor = task.CardColor;
        HasCardColor = !string.IsNullOrWhiteSpace(task.CardColor);
        CardSurfaceBrush = HasCardColor ? UiPalette.Soft(task.CardColor!, 0x1F) : UiPalette.Get("#00FFFFFF");
        CardWireBrush = HasCardColor ? UiPalette.Soft(task.CardColor!, 0x8C) : UiPalette.Get("#00FFFFFF");
        CardHoverWireBrush = HasCardColor ? UiPalette.Soft(task.CardColor!, 0xD0) : UiPalette.Get("#00FFFFFF");
        LatestLogText = task.LatestLogText;
        CreatedAt = task.CreatedAt;
        IsDone = stageIsDone || task.CompletedAt is not null;
        IsStartStage = stageIsStart;

        Subtasks = task.Subtasks;
        HasSubtasks = task.Subtasks.Count > 0;
        SubtaskTotal = task.Subtasks.Count;
        SubtaskDoneCount = task.Subtasks.Count(item => item.IsDone);
        SubtaskSummary = $"{SubtaskDoneCount} / {SubtaskTotal}";
        SubtaskBadge = $"{SubtaskDoneCount}/{SubtaskTotal}";
        AllSubtasksDone = HasSubtasks && SubtaskDoneCount == SubtaskTotal;
        ProgressTooltip = HasSubtasks
            ? $"进度由子任务自动计算（{SubtaskSummary}）"
            : "拖动或点击调整进度";

        ProgressText = $"{task.Progress:0.#}%";
        PriorityLabel = TaskPriorityInfo.Label(task.Priority);
        PriorityBrush = UiPalette.Get(TaskPriorityInfo.Color(task.Priority));
        PrioritySoftBrush = UiPalette.Soft(TaskPriorityInfo.Color(task.Priority));

        var start = task.StartAt?.ToLocalTime().ToString("MM-dd", CultureInfo.InvariantCulture) ?? "";
        var end = task.EndAt?.ToLocalTime().ToString("MM-dd", CultureInfo.InvariantCulture) ?? "";
        DatesText = (start.Length, end.Length) switch
        {
            (> 0, > 0) => $"{start} → {end}",
            (0, > 0) => $"截止 {end}",
            (> 0, 0) => $"{start} 开始",
            _ => "未设时间"
        };
        HasDates = start.Length > 0 || end.Length > 0;

        var due = IsDone ? ("", "#66748A") : DueDisplay.Describe(task.EndAt);
        DueText = due.Item1;
        DueBrush = UiPalette.Get(due.Item2);
        DueSoftBrush = UiPalette.Soft(due.Item2, 0x1F);
        HasDue = DueText.Length > 0;
        HasLatestLog = !string.IsNullOrWhiteSpace(task.LatestLogText);

        StageReason = task.StageReason;
        HasReason = !string.IsNullOrWhiteSpace(task.StageReason);
        ReasonText = HasReason ? $"原因：{task.StageReason}" : "";

        HasOwner = !string.IsNullOrWhiteSpace(task.Owner);
        OwnerInitial = HasOwner ? task.Owner![..1] : "";
        OwnerBrush = UiPalette.Get(string.IsNullOrWhiteSpace(task.OwnerColor) ? "#8B97AB" : task.OwnerColor);
        OwnerAvatar = PersonAvatarStore.Load(task.OwnerAvatarPath);
        OwnerAvatarBackground = OwnerAvatar is null
            ? OwnerBrush
            : new ImageBrush(OwnerAvatar) { Stretch = Stretch.UniformToFill };
        MemberAvatars = task.Members.Take(3).Select(name => new MemberAvatar(name[..1], name)).ToList();
        HasMembers = task.Members.Count > 0;
        ExtraMemberCount = Math.Max(0, task.Members.Count - 3);
        HasExtraMembers = ExtraMemberCount > 0;
        ExtraMemberText = $"+{ExtraMemberCount}";
        ExtraMemberTooltip = "参与人：" + string.Join("、", task.Members.Skip(3));

        var tagChips = task.Tags.Select(tag => new TagChipViewModel(tag)).ToList();
        CardTags = tagChips.Take(2).ToList();
        HasTags = tagChips.Count > 0;
        ExtraTagCount = Math.Max(0, tagChips.Count - 2);
        HasExtraTags = ExtraTagCount > 0;
        ExtraTagText = $"+{ExtraTagCount}";
        ExtraTagTooltip = "标签：" + string.Join("、", task.Tags);
    }

    public string Id { get; }
    public long LaneId { get; }
    public long StageId { get; }
    public string LaneName { get; }
    public string StageName { get; }
    public Brush StageBrush { get; }
    public Brush StageSoftBrush { get; }
    public string Title { get; }
    public double Progress { get; }
    public string? Note { get; }
    public TaskPriority Priority { get; }
    public bool IsUrgent { get; }
    public DateTimeOffset? StartAt { get; }
    public DateTimeOffset? EndAt { get; }
    public string? Owner { get; }
    public string? OwnerId { get; }
    public IReadOnlyList<string> MemberIds { get; }
    public Brush OwnerBrush { get; }
    public ImageSource? OwnerAvatar { get; }
    public bool HasOwnerAvatar => OwnerAvatar is not null;
    public Brush OwnerAvatarBackground { get; }
    public IReadOnlyList<string> Members { get; }
    public IReadOnlyList<string> Tags { get; }
    public string? CardColor { get; }
    public bool HasCardColor { get; }
    public Brush CardSurfaceBrush { get; }
    public Brush CardWireBrush { get; }
    public Brush CardHoverWireBrush { get; }
    public bool CanScrub => !IsDone && !HasSubtasks;
    public IReadOnlyList<SubtaskItem> Subtasks { get; }
    public bool HasSubtasks { get; }
    public int SubtaskTotal { get; }
    public int SubtaskDoneCount { get; }
    /// <summary>带空格的「2 / 5」，用于提示文案。</summary>
    public string SubtaskSummary { get; }
    /// <summary>紧凑的「2/5」，用于看板卡片徽标。</summary>
    public string SubtaskBadge { get; }
    public bool AllSubtasksDone { get; }
    public string ProgressTooltip { get; }
    public DateTimeOffset CreatedAt { get; }
    public string? LatestLogText { get; }
    public bool IsDone { get; }
    public bool IsStartStage { get; }
    public string ProgressText { get; }
    /// <summary>待办（起点）之外的泳道始终显示进度条，0% 也能直接拖拽调整；有子任务的任务始终显示。</summary>
    public bool ShowProgress => HasSubtasks || Progress > 0 || (!IsStartStage && !IsDone);
    public string PriorityLabel { get; }
    public Brush PriorityBrush { get; }
    public Brush PrioritySoftBrush { get; }
    public string DatesText { get; }
    public bool HasDates { get; }
    public string DueText { get; }
    public Brush DueBrush { get; }
    public Brush DueSoftBrush { get; }
    public bool HasDue { get; }
    public bool HasLatestLog { get; }
    public string? StageReason { get; }
    public bool HasReason { get; }
    public string ReasonText { get; }
    public bool HasOwner { get; }
    public string OwnerInitial { get; }
    public IReadOnlyList<MemberAvatar> MemberAvatars { get; }
    public bool HasMembers { get; }
    public int ExtraMemberCount { get; }
    public bool HasExtraMembers { get; }
    public string ExtraMemberText { get; }
    public string ExtraMemberTooltip { get; }
    public IReadOnlyList<TagChipViewModel> CardTags { get; }
    public bool HasTags { get; }
    public int ExtraTagCount { get; }
    public bool HasExtraTags { get; }
    public string ExtraTagText { get; }
    public string ExtraTagTooltip { get; }
}

public sealed record MemberAvatar(string Initial, string Name);

public sealed class StageHeaderViewModel : ObservableObject
{
    private bool _isRenaming;
    private bool _isPopoverOpen;

    public StageHeaderViewModel(Stage stage, int count)
    {
        Id = stage.Id;
        Name = stage.Name;
        IsDone = stage.IsDone;
        IsLocked = stage.IsLocked;
        Count = count;
        RequiresReason = stage.RequiresReason;
        IsStart = stage.IsStart;
        IsEnd = stage.IsEnd;
        ColorHex = stage.Color;
        ColorBrush = UiPalette.Get(stage.Color);
        SoftBrush = UiPalette.Soft(stage.Color, 0x1F);
        HeaderTintBrush = UiPalette.Soft(stage.Color, 0x0D);
        HeaderLineBrush = UiPalette.Soft(stage.Color, 0x59);

        CountText = count.ToString(CultureInfo.InvariantCulture);
        CountTooltip = $"当前 {count} 件";
        FlagsText = string.Join(" · ", new[]
        {
            IsStart ? "起点" : null,
            IsEnd ? "终点" : null,
            RequiresReason ? "需填原因" : null
        }.Where(text => text is not null));
    }

    public long Id { get; }
    public string Name { get; }
    public bool IsDone { get; }
    public bool IsLocked { get; }
    public bool IsStart { get; }
    public bool IsEnd { get; }
    public int Count { get; }
    public bool RequiresReason { get; }
    public string CountText { get; }
    public string CountTooltip { get; }
    public string FlagsText { get; }
    public bool HasFlags => FlagsText.Length > 0;
    public string ColorHex { get; }
    public Brush ColorBrush { get; }
    public Brush SoftBrush { get; }
    public Brush HeaderTintBrush { get; }
    public Brush HeaderLineBrush { get; }

    public bool IsRenaming
    {
        get => _isRenaming;
        set => SetProperty(ref _isRenaming, value);
    }

    public bool IsPopoverOpen
    {
        get => _isPopoverOpen;
        set => SetProperty(ref _isPopoverOpen, value);
    }
}

public sealed class TaskLogViewModel
{
    public TaskLogViewModel(
        TaskLog log,
        IReadOnlyList<string>? stageOrder = null,
        bool isDayStart = false,
        string dayText = "")
    {
        var local = log.OccurredAt.ToLocalTime();
        var today = DateTimeOffset.Now.Date;
        TimeText = local.Date == today
            ? $"今天 {local:HH:mm}"
            : local.Date == today.AddDays(-1)
                ? $"昨天 {local:HH:mm}"
                : local.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        MetaText = $"我 · {TimeText}";
        Text = log.Text;
        Detail = log.Detail;
        HasDetail = !string.IsNullOrWhiteSpace(log.Detail);
        IsComment = log.Kind == TaskLogKind.Comment;
        IsDayStart = isDayStart;
        DayText = dayText;

        // 带进展说明的进度变更也升格为状态变更行，和泳道变更统一展示
        var change = log.Kind is TaskLogKind.Stage or TaskLogKind.Done
            ? ParseChange(log.Text, "泳道")
            : log.Kind == TaskLogKind.Note && HasDetail
                ? ParseProgressChange(log.Text)
                : null;
        IsStageChange = change is not null;
        ChangeLabel = change?.Label ?? "";
        FromText = change?.From ?? "";
        ToText = change?.To ?? "";
        IsProgressChange = change?.Label == "进度";
        IsBackward = log.Kind is TaskLogKind.Stage or TaskLogKind.Done
            && change is not null && stageOrder is not null
            && IndexOf(stageOrder, change.Value.From) is var fromIndex
            && IndexOf(stageOrder, change.Value.To) is var toIndex
            && fromIndex >= 0 && toIndex >= 0 && toIndex < fromIndex;

        Glyph = log.Kind switch
        {
            TaskLogKind.Created => "＋",
            TaskLogKind.Stage => IsBackward ? "←" : "→",
            TaskLogKind.Done => "✓",
            TaskLogKind.Note when IsProgressChange => change!.Value.Decrease ? "↓" : "↑",
            _ => "✎"
        };
        var (color, soft) = log.Kind switch
        {
            TaskLogKind.Stage => IsBackward ? ("#B26B00", "#B26B00") : ("#2F6FE4", "#3B7BEA"),
            TaskLogKind.Done => ("#15855F", "#15855F"),
            TaskLogKind.Created => ("#3B7BEA", "#3B7BEA"),
            TaskLogKind.Note when IsProgressChange => ("#2F6FE4", "#3B7BEA"),
            _ => ("#66748A", "#66748A")
        };
        GlyphBrush = UiPalette.Get(color);
        GlyphSoftBrush = UiPalette.Soft(soft, 0x1F);
        DotBrush = UiPalette.Get(log.Kind switch
        {
            TaskLogKind.Created => "#3B7BEA",
            TaskLogKind.Stage => IsBackward ? "#B26B00" : "#2F6FE4",
            TaskLogKind.Done => "#15855F",
            TaskLogKind.Note when IsProgressChange => "#2F6FE4",
            _ => "#66748A"
        });
    }

    public string TimeText { get; }
    public string MetaText { get; }
    public string Text { get; }
    public string? Detail { get; }
    public bool HasDetail { get; }
    public bool IsComment { get; }
    public bool IsDayStart { get; }
    public string DayText { get; }
    public bool IsStageChange { get; }
    public bool IsProgressChange { get; }
    public bool IsBackward { get; }
    public string ChangeLabel { get; }
    public string FromText { get; }
    public string ToText { get; }
    public string Glyph { get; }
    public Brush GlyphBrush { get; }
    public Brush GlyphSoftBrush { get; }
    public Brush DotBrush { get; }

    private static (string From, string To, string Label, bool Decrease)? ParseChange(string text, string defaultLabel)
    {
        var raw = text;
        var label = defaultLabel;
        if (raw.StartsWith("分组：", StringComparison.Ordinal))
        {
            raw = raw["分组：".Length..];
            label = "分组";
        }
        else if (raw.StartsWith("泳道：", StringComparison.Ordinal))
        {
            raw = raw["泳道：".Length..];
            label = "泳道";
        }

        var arrow = raw.IndexOf('→');
        if (arrow <= 0 || arrow >= raw.Length - 1)
        {
            return null;
        }

        var from = raw[..arrow].Trim();
        var to = raw[(arrow + 1)..].Trim();
        return from.Length == 0 || to.Length == 0 ? null : (from, to, label, false);
    }

    private static (string From, string To, string Label, bool Decrease)? ParseProgressChange(string text)
    {
        const string prefix = "进度：";
        if (!text.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var parsed = ParseChange(text[prefix.Length..], "进度");
        if (parsed is not { } change)
        {
            return null;
        }

        var decrease = TryPercent(change.From) is { } from
            && TryPercent(change.To) is { } to
            && to < from;
        return (change.From, change.To, "进度", decrease);
    }

    private static double? TryPercent(string text)
    {
        var raw = text.EndsWith('%') ? text[..^1] : text;
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (var i = 0; i < names.Count; i++)
        {
            if (string.Equals(names[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}

public sealed record UrgentTaskInfo(string Id, string Title, string Meta, string DueText, Brush DueBrush);

public sealed class PanelTaskViewModel
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Meta { get; init; }
    public long StageId { get; init; }
    public string DueText { get; init; } = "";
    public Brush DueBrush { get; init; } = UiPalette.Get("#66748A");
    public double Progress { get; init; }
    public string ProgressText { get; init; } = "0%";

    // 跟随看板卡片的自定义颜色，边条任务行与卡片保持一致
    public string? CardColor { get; init; }
    public bool HasCardColor { get; init; }
    public Brush CardSurfaceBrush { get; init; } = UiPalette.Get("#00FFFFFF");
    public Brush CardWireBrush { get; init; } = UiPalette.Get("#00FFFFFF");
    public Brush CardHoverWireBrush { get; init; } = UiPalette.Get("#00FFFFFF");
}

public static class DueDisplay
{
    public static (string Text, string Color) Describe(DateTimeOffset? dueAt)
    {
        if (dueAt is null)
        {
            return ("", "#66748A");
        }

        var days = (dueAt.Value.ToLocalTime().Date - DateTimeOffset.Now.Date).Days;
        return days switch
        {
            < 0 => ($"逾期 {-days} 天", "#D94550"),
            0 => ("今天到期", "#D94550"),
            <= 5 => ($"剩 {days} 天", "#B87400"),
            _ => ($"剩 {days} 天", "#66748A")
        };
    }
}