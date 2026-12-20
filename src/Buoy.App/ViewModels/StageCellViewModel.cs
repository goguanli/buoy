using System.Collections.Generic;
using System.Globalization;
using System.Windows.Media;

namespace Buoy.App.ViewModels;

public sealed class StageCellViewModel(
    long laneId,
    long stageId,
    string stageName,
    string stageColor,
    bool requiresReason,
    IReadOnlyList<TaskCardViewModel> tasks,
    bool filteredOut = false) : ObservableObject
{
    private bool _isDropTarget;

    public long LaneId { get; } = laneId;
    public long StageId { get; } = stageId;
    public string StageName { get; } = stageName;
    public string StageColor { get; } = stageColor;
    public bool RequiresReason { get; } = requiresReason;
    public IReadOnlyList<TaskCardViewModel> Tasks { get; } = tasks;
    public bool HasTasks => Tasks.Count > 0;

    /// <summary>筛选把本格任务全部隐藏时，空状态改提示「无匹配任务」，不再引导拖拽。</summary>
    public bool FilteredOut { get; } = filteredOut;
    public string EmptyText => FilteredOut ? "无匹配任务" : "＋  拖任务到这里";
    public string CountText => Tasks.Count.ToString(CultureInfo.InvariantCulture);
    public Brush CellTintBrush { get; } = UiPalette.Soft(stageColor, 0x08);
    public Brush CellBorderBrush { get; } = UiPalette.Soft(stageColor, 0x18);
    public Brush CellAddHoverBrush { get; } = UiPalette.Soft(stageColor, 0x16);
    public Brush CellAddBorderBrush { get; } = UiPalette.Soft(stageColor, 0x42);

    public bool IsDropTarget
    {
        get => _isDropTarget;
        set => SetProperty(ref _isDropTarget, value);
    }
}
