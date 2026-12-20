using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls.Primitives;
using Buoy.App.Controls;

namespace Buoy.App.Tests;

public class StretchStackPanelTests
{
    [Fact]
    public void Viewport_height_splits_rows_evenly_across_lanes()
    {
        var result = RunSta(() =>
        {
            var panel = new StretchStackPanel { MinItemHeight = 100, ViewportHeight = 400 };
            var first = new Probe { NaturalHeight = 40 };
            var second = new Probe { NaturalHeight = 40 };
            panel.Children.Add(first);
            panel.Children.Add(second);

            panel.Measure(new Size(300, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, 300, panel.DesiredSize.Height));

            return (
                panel.DesiredSize.Height,
                first.LastMeasureConstraint.Height,
                LayoutInformation.GetLayoutSlot(first).Height,
                LayoutInformation.GetLayoutSlot(second).Height);
        });

        Assert.Equal(400, result.Item1, 3);
        Assert.Equal(200, result.Item2, 3);
        Assert.Equal(200, result.Item3, 3);
        Assert.Equal(200, result.Item4, 3);
    }

    [Fact]
    public void Viewport_height_prefers_larger_min_item_height()
    {
        var result = RunSta(() =>
        {
            var panel = new StretchStackPanel { MinItemHeight = 100, ViewportHeight = 500 };
            var first = new Probe { NaturalHeight = 40 };
            var second = new Probe { NaturalHeight = 40 };
            panel.Children.Add(first);
            panel.Children.Add(second);

            panel.Measure(new Size(300, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, 300, panel.DesiredSize.Height));

            return (
                panel.DesiredSize.Height,
                LayoutInformation.GetLayoutSlot(first).Height,
                LayoutInformation.GetLayoutSlot(second).Height);
        });

        Assert.Equal(500, result.Item1, 3);
        Assert.Equal(250, result.Item2, 3);
        Assert.Equal(250, result.Item3, 3);
    }

    [Fact]
    public void Too_many_rows_keep_min_height_for_outer_scroll()
    {
        var result = RunSta(() =>
        {
            var panel = new StretchStackPanel { MinItemHeight = 100, ViewportHeight = 200 };
            var probes = new[]
            {
                new Probe { NaturalHeight = 40 },
                new Probe { NaturalHeight = 40 },
                new Probe { NaturalHeight = 40 }
            };
            foreach (var probe in probes)
            {
                panel.Children.Add(probe);
            }

            panel.Measure(new Size(300, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, 300, panel.DesiredSize.Height));

            return (
                panel.DesiredSize.Height,
                LayoutInformation.GetLayoutSlot(probes[0]).Height,
                LayoutInformation.GetLayoutSlot(probes[1]).Height,
                LayoutInformation.GetLayoutSlot(probes[2]).Height);
        });

        Assert.Equal(300, result.Item1, 3);
        Assert.Equal(100, result.Item2, 3);
        Assert.Equal(100, result.Item3, 3);
        Assert.Equal(100, result.Item4, 3);
    }

    [Fact]
    public void Without_viewport_height_keeps_natural_stretch_behavior()
    {
        var result = RunSta(() =>
        {
            var panel = new StretchStackPanel { MinItemHeight = 100 };
            var shortChild = new Probe { NaturalHeight = 60 };
            var tallChild = new Probe { NaturalHeight = 140 };
            panel.Children.Add(shortChild);
            panel.Children.Add(tallChild);

            panel.Measure(new Size(300, double.PositiveInfinity));
            var desired = panel.DesiredSize.Height;
            panel.Arrange(new Rect(0, 0, 300, 400));

            return (
                desired,
                shortChild.LastMeasureConstraint.Height,
                LayoutInformation.GetLayoutSlot(shortChild).Height,
                LayoutInformation.GetLayoutSlot(tallChild).Height);
        });

        Assert.Equal(240, result.Item1, 3);
        Assert.True(double.IsPositiveInfinity(result.Item2));
        Assert.Equal(180, result.Item3, 3);
        Assert.Equal(220, result.Item4, 3);
    }

    private sealed class Probe : FrameworkElement
    {
        public double NaturalHeight { get; init; }

        public Size LastMeasureConstraint { get; private set; }

        protected override Size MeasureOverride(Size availableSize)
        {
            LastMeasureConstraint = availableSize;
            var height = double.IsInfinity(availableSize.Height)
                ? NaturalHeight
                : Math.Min(NaturalHeight, availableSize.Height);
            return new Size(0, height);
        }
    }

    private static T RunSta<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            throw new InvalidOperationException("STA test body failed", error);
        }

        return result;
    }
}
