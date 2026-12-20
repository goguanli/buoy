namespace Buoy.App.ViewModels;

public sealed class StickyNoteState
{
    public string Id { get; set; } = "";
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = 280;
    public double Height { get; set; } = 236;
}