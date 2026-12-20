using System.Windows.Media;

namespace Buoy.App.ViewModels;

public sealed class TagChipViewModel
{
    private static readonly string[] Palette =
    [
        "#3B7BEA", "#15855F", "#B87400", "#7B5BD6", "#C0437F", "#0F7C8C"
    ];

    public TagChipViewModel(string text)
    {
        Text = text;
        var color = Palette[ColorIndex(text)];
        Foreground = UiPalette.Get(color);
        SoftBackground = UiPalette.Soft(color, 0x1F);
    }

    public string Text { get; }
    public Brush Foreground { get; }
    public Brush SoftBackground { get; }

    private static int ColorIndex(string text)
    {
        var hash = 0;
        foreach (var ch in text)
        {
            hash = unchecked(hash * 31 + ch);
        }

        return (int)((uint)hash % Palette.Length);
    }
}