using System;
using System.Windows;
using System.Windows.Media;

namespace Buoy.App.Plugins;

internal sealed class PluginShellWindow : Window
{
    public PluginShellWindow(string title, double width, double height, FrameworkElement content)
    {
        Title = title;
        Width = Math.Max(280, width);
        Height = Math.Max(200, height);
        MinWidth = 280;
        MinHeight = 200;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = content;
        Background = TryFindResource("WindowBrush") is Brush brush ? brush : Brushes.White;
    }
}