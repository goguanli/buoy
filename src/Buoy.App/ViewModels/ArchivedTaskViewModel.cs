using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using Buoy.Core;

namespace Buoy.App.ViewModels;

/// <summary>归档页一行：已完成并移出看板的任务，可搜索、恢复或删除。</summary>
public sealed class ArchivedTaskViewModel
{
    public ArchivedTaskViewModel(TaskItem task, string laneName, string stageName)
    {
        Id = task.Id;
        Title = task.Title;
        LaneName = laneName;
        StageName = stageName;
        Note = task.Note;
        HasCardColor = !string.IsNullOrWhiteSpace(task.CardColor);
        RowSurfaceBrush = HasCardColor ? UiPalette.Soft(task.CardColor!, 0x1F) : UiPalette.Get("#00FFFFFF");
        RowWireBrush = HasCardColor ? UiPalette.Soft(task.CardColor!, 0x8C) : UiPalette.Get("#00FFFFFF");
        RowHoverWireBrush = HasCardColor ? UiPalette.Soft(task.CardColor!, 0xD0) : UiPalette.Get("#00FFFFFF");

        PriorityLabel = TaskPriorityInfo.Label(task.Priority);
        PriorityBrush = UiPalette.Get(TaskPriorityInfo.Color(task.Priority));
        PrioritySoftBrush = UiPalette.Soft(TaskPriorityInfo.Color(task.Priority));

        MetaText = string.Join(" · ", new[]
        {
            laneName,
            stageName,
            task.Owner
        }.Where(text => !string.IsNullOrWhiteSpace(text)));

        var completed = task.CompletedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var archived = task.ArchivedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        TimeText = archived is null
            ? $"完成 {completed ?? "—"}"
            : $"完成 {completed ?? "—"} · 归档 {archived}";

        TagChips = task.Tags.Select(tag => new TagChipViewModel(tag)).ToList();
        HasTags = TagChips.Count > 0;

        SearchText = string.Join('\n',
            task.Title,
            task.Note ?? "",
            task.Owner ?? "",
            string.Join('\n', task.Members),
            string.Join('\n', task.Tags),
            string.Join('\n', task.Subtasks.Select(subtask => subtask.Title)),
            laneName,
            stageName);
    }

    public string Id { get; }
    public string Title { get; }
    public string LaneName { get; }
    public string StageName { get; }
    public string? Note { get; }
    public string MetaText { get; }
    public string TimeText { get; }
    public string PriorityLabel { get; }
    public Brush PriorityBrush { get; }
    public Brush PrioritySoftBrush { get; }
    public IReadOnlyList<TagChipViewModel> TagChips { get; }
    public bool HasTags { get; }
    public bool HasCardColor { get; }
    public Brush RowSurfaceBrush { get; }
    public Brush RowWireBrush { get; }
    public Brush RowHoverWireBrush { get; }
    public string SearchText { get; }
}
