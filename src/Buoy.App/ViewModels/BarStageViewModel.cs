using System.Globalization;
using System.Windows.Media;
using Buoy.App.Services;

namespace Buoy.App.ViewModels;

public sealed class BarStageViewModel
{
    public BarStageViewModel(long id, string name, int count, string colorHex)
    {
        Id = id;
        Name = name;
        Count = count;
        CountText = count.ToString(CultureInfo.InvariantCulture);
        ColorBrush = UiPalette.Get(colorHex);
        SoftBrush = UiPalette.Soft(colorHex, 0x14);
    }

    public long Id { get; }
    public string Name { get; }
    public int Count { get; }
    public string CountText { get; }
    public Brush ColorBrush { get; }
    public Brush SoftBrush { get; }
    public string ToolTip => $"{Name} · {Count} 项任务 · 点击查看，右键移除";
}