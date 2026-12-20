using System.Windows;
using Buoy.Plugins;

namespace Buoy.Sample.Shot;

public sealed class ShotPlugin : IBuoyPlugin
{
    public Window? CreateWindow(IPluginContext context) => new ShotWindow();
}
