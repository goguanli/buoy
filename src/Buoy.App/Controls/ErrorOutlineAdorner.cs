using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Buoy.App.Controls;

/// <summary>表单校验出错时叠加在字段控件上的红色描边。</summary>
public sealed class ErrorOutlineAdorner : Adorner
{
    private static readonly Brush StrokeBrush = Freeze("#D94550");

    public ErrorOutlineAdorner(UIElement adornedElement)
        : base(adornedElement)
    {
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var radius = Math.Min(9, height / 2);
        var rect = new Rect(-2, -2, width + 4, height + 4);
        drawingContext.DrawRoundedRectangle(null, new Pen(StrokeBrush, 1.5), rect, radius, radius);
    }

    private static Brush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
