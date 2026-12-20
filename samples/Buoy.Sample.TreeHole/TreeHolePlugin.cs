using System.Windows;
using Buoy.Plugins;

namespace Buoy.Sample.TreeHole;

public sealed class TreeHolePlugin : IBuoyPlugin
{
    public FrameworkElement? CreateView(IPluginContext context) => new TreeHoleView(context);
}
