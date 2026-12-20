using System.Diagnostics;
using System.Windows;
using Buoy.Plugins;

namespace Buoy.App.Plugins;

internal sealed class PluginEntry
{
    public PluginEntry(PluginManifest manifest, string directory, PluginBarItem barItem)
    {
        Manifest = manifest;
        Directory = directory;
        BarItem = barItem;
    }

    public PluginManifest Manifest { get; }

    public string Directory { get; }

    public PluginBarItem BarItem { get; }

    public bool IsInteractive => Manifest.Kind == "interactive";

    public PluginLoadContext? Context { get; set; }

    public IBuoyPlugin? Plugin { get; set; }

    public Window? Window { get; set; }

    public Process? Process { get; set; }
}