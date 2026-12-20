using System.Windows.Media;

namespace Buoy.App.Plugins;

/// <summary>插件管理界面用的完整条目（含停用状态）。</summary>
public sealed record PluginManagedItem(
    string Id,
    string Title,
    string Version,
    string Description,
    string Glyph,
    ImageSource? Icon,
    string Kind,
    string Directory,
    bool Enabled);

public sealed class PluginBarItem
{
    public PluginBarItem(string id, string title, string glyph, ImageSource? icon)
    {
        Id = id;
        Title = title;
        Glyph = glyph;
        Icon = icon;
    }

    public string Id { get; }

    public string Title { get; }

    public string Glyph { get; }

    public ImageSource? Icon { get; }
}