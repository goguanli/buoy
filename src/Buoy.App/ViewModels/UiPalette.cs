using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace Buoy.App.ViewModels;

public static class UiPalette
{
    private static readonly Dictionary<string, SolidColorBrush> Cache = [];

    public static Brush Get(string hex)
    {
        if (Cache.TryGetValue(hex, out var cached))
        {
            return cached;
        }

        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Cache[hex] = brush;
        return brush;
    }

    public static Brush Soft(string hex, byte alpha = 0x26)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    // 把颜色按透明度预混到不透明底色上：用于 AllowsTransparency 窗口，
    // 避免半透明外壳把桌面/其他窗口透出来。
    public static Brush TintOn(string hex, byte alpha, Color baseColor)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var weight = alpha / 255.0;
        var brush = new SolidColorBrush(Color.FromRgb(
            (byte)Math.Round(color.R * weight + baseColor.R * (1 - weight)),
            (byte)Math.Round(color.G * weight + baseColor.G * (1 - weight)),
            (byte)Math.Round(color.B * weight + baseColor.B * (1 - weight))));
        brush.Freeze();
        return brush;
    }
}
