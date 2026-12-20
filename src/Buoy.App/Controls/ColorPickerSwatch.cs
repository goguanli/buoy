using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.App.ViewModels;

namespace Buoy.App.Controls;

/// <summary>预设色板末尾的"自定义颜色"彩虹圆点，各编辑器共用。</summary>
public static class ColorPickerSwatch
{
    private static readonly LinearGradientBrush Rainbow = CreateRainbow();

    public static Border CreateCustom(double hitSize, double dotSize, string toolTip, bool selected = false)
    {
        var ring = new Border
        {
            Width = dotSize,
            Height = dotSize,
            CornerRadius = new CornerRadius(dotSize / 2),
            Background = Rainbow,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Border
            {
                Width = dotSize * 0.4,
                Height = dotSize * 0.4,
                CornerRadius = new CornerRadius(dotSize * 0.2),
                Background = UiPalette.Get("#FFFFFF"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        return new Border
        {
            Child = ring,
            Width = hitSize,
            Height = hitSize,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = toolTip,
            BorderBrush = selected ? UiPalette.Get("#1B2430") : Brushes.Transparent,
            BorderThickness = new Thickness(selected ? 2.5 : 0),
            CornerRadius = new CornerRadius(hitSize / 2)
        };
    }

    private static LinearGradientBrush CreateRainbow()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5)
        };
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#FF5D6C"), 0));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F5A524"), 0.18));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F7C948"), 0.34));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#33D69F"), 0.52));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#38BDF8"), 0.68));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#4C8DFF"), 0.84));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#B07CFF"), 1));
        brush.Freeze();
        return brush;
    }
}
