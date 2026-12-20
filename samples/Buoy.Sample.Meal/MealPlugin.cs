using System.Windows;
using Buoy.Plugins;

namespace Buoy.Sample.Meal;

public sealed class MealPlugin : IBuoyPlugin
{
    public FrameworkElement? CreateView(IPluginContext context) => new MealView(context);
}
