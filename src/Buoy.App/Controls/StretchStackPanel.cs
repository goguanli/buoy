using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Buoy.App.Controls;

/// <summary>内容不足时把多余高度平均分给子项，让泳道铺满看板；提供视口高度时按视口均分等高行，超高交给子项内部滚动，行数过多则保持最小行高交给外层滚动。</summary>
public sealed class StretchStackPanel : Panel
{
    public static readonly DependencyProperty MinItemHeightProperty = DependencyProperty.Register(
        nameof(MinItemHeight),
        typeof(double),
        typeof(StretchStackPanel),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ViewportHeightProperty = DependencyProperty.Register(
        nameof(ViewportHeight),
        typeof(double),
        typeof(StretchStackPanel),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private readonly List<double> _heights = [];

    public double MinItemHeight
    {
        get => (double)GetValue(MinItemHeightProperty);
        set => SetValue(MinItemHeightProperty, value);
    }

    public double ViewportHeight
    {
        get => (double)GetValue(ViewportHeightProperty);
        set => SetValue(ViewportHeightProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0d : availableSize.Width;
        _heights.Clear();
        var count = InternalChildren.Count;
        if (count == 0)
        {
            return new Size(width, 0d);
        }

        var viewport = ViewportHeight;
        if (!double.IsInfinity(viewport) && !double.IsNaN(viewport) && viewport > 0)
        {
            var rowHeight = Math.Max(MinItemHeight, viewport / count);
            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(width, rowHeight));
                _heights.Add(rowHeight);
            }

            return new Size(width, rowHeight * count);
        }

        var total = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
            var height = Math.Max(child.DesiredSize.Height, MinItemHeight);
            _heights.Add(height);
            total += height;
        }

        return new Size(width, total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count == 0)
        {
            return finalSize;
        }

        var baseTotal = 0d;
        foreach (var height in _heights)
        {
            baseTotal += height;
        }

        var extra = Math.Max(0d, finalSize.Height - baseTotal) / InternalChildren.Count;
        var y = 0d;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var height = (i < _heights.Count ? _heights[i] : 0d) + extra;
            InternalChildren[i].Arrange(new Rect(0, y, finalSize.Width, height));
            y += height;
        }

        return finalSize;
    }
}