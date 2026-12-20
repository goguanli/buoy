using System.Windows;

namespace Buoy.Plugins;

public interface IBuoyPlugin
{
    Window? CreateWindow(IPluginContext context) => null;

    FrameworkElement? CreateView(IPluginContext context) => null;

    void Shutdown()
    {
    }
}