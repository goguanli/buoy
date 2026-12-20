using System.IO;
using System.Text.Json;

namespace Buoy.App.Plugins;

internal sealed class PluginManifest
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string Id { get; set; } = "";

    public string Title { get; set; } = "";

    public string Version { get; set; } = "";

    public string Description { get; set; } = "";

    public string Glyph { get; set; } = "";

    public string Icon { get; set; } = "";

    public string Kind { get; set; } = "interactive";

    public string Entry { get; set; } = "";

    public double Width { get; set; } = 420;

    public double Height { get; set; } = 340;

    public bool KeepAlive { get; set; } = true;

    public static PluginManifest? Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), Options);
        }
        catch
        {
            return null;
        }
    }
}