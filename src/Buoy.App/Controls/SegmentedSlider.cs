using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Buoy.App.Controls;

public sealed class SegmentedSlider : Slider
{
    private const double DefaultThumbDiameter = 14;

    /// <summary>
    /// 拖拽/点选松手后抛出（冒泡）。Slider 基类会把 Thumb.DragCompleted 标记为已处理，
    /// 外层只能通过本事件拿到提交时机。
    /// </summary>
    public static readonly RoutedEvent CommitConfirmedEvent = EventManager.RegisterRoutedEvent(
        nameof(CommitConfirmed),
        RoutingStrategy.Bubble,
        typeof(RoutedEventHandler),
        typeof(SegmentedSlider));

    public event RoutedEventHandler CommitConfirmed
    {
        add => AddHandler(CommitConfirmedEvent, value);
        remove => RemoveHandler(CommitConfirmedEvent, value);
    }

    // 值变化后停稳的防抖提交：拖拽（DragCompleted）即时提交之外，
    // 点轨道跳变（MoveToPoint 不触发 DragCompleted）与键盘改值也都能落库
    private readonly DispatcherTimer _commitTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    static SegmentedSlider()
    {
        // 基类可能吞掉 Thumb.DragCompleted，注册带 handledEventsToo 的类处理器即时提交
        EventManager.RegisterClassHandler(
            typeof(SegmentedSlider),
            Thumb.DragCompletedEvent,
            new DragCompletedEventHandler(OnThumbDragCompletedStatic),
            true);
    }

    private static void OnThumbDragCompletedStatic(object sender, DragCompletedEventArgs e)
    {
        var slider = (SegmentedSlider)sender;
        slider._commitTimer.Stop();
        slider.RaiseEvent(new RoutedEventArgs(CommitConfirmedEvent));
    }

    public SegmentedSlider()
    {
        _commitTimer.Tick += (_, _) =>
        {
            _commitTimer.Stop();
            RaiseEvent(new RoutedEventArgs(CommitConfirmedEvent));
        };
    }

    private static readonly Brush DefaultTrackBrush = Freeze(Color.FromRgb(0xE5, 0xEA, 0xF1));
    private static readonly Brush DefaultFillBrush = Freeze(Color.FromRgb(0x3B, 0x7B, 0xEA));
    private static readonly Brush DefaultDividerBrush = Freeze(Color.FromArgb(0x33, 0x00, 0x00, 0x00));
    private static readonly Brush DefaultThumbFill = Freeze(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly Brush DefaultThumbStroke = Freeze(Color.FromRgb(0x3B, 0x7B, 0xEA));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush),
        typeof(Brush),
        typeof(SegmentedSlider),
        new FrameworkPropertyMetadata(DefaultTrackBrush, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush),
        typeof(Brush),
        typeof(SegmentedSlider),
        new FrameworkPropertyMetadata(DefaultFillBrush, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DividerBrushProperty = DependencyProperty.Register(
        nameof(DividerBrush),
        typeof(Brush),
        typeof(SegmentedSlider),
        new FrameworkPropertyMetadata(DefaultDividerBrush, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThumbFillProperty = DependencyProperty.Register(
        nameof(ThumbFill),
        typeof(Brush),
        typeof(SegmentedSlider),
        new FrameworkPropertyMetadata(DefaultThumbFill, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThumbStrokeProperty = DependencyProperty.Register(
        nameof(ThumbStroke),
        typeof(Brush),
        typeof(SegmentedSlider),
        new FrameworkPropertyMetadata(DefaultThumbStroke, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SegmentCountProperty = DependencyProperty.Register(
        nameof(SegmentCount),
        typeof(int),
        typeof(SegmentedSlider),
        new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackThicknessProperty = DependencyProperty.Register(
        nameof(TrackThickness),
        typeof(double),
        typeof(SegmentedSlider),
        new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThumbDiameterProperty = DependencyProperty.Register(
        nameof(ThumbDiameter),
        typeof(double),
        typeof(SegmentedSlider),
        new FrameworkPropertyMetadata(DefaultThumbDiameter, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush? FillBrush
    {
        get => (Brush?)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public Brush? DividerBrush
    {
        get => (Brush?)GetValue(DividerBrushProperty);
        set => SetValue(DividerBrushProperty, value);
    }

    public Brush? ThumbFill
    {
        get => (Brush?)GetValue(ThumbFillProperty);
        set => SetValue(ThumbFillProperty, value);
    }

    public Brush? ThumbStroke
    {
        get => (Brush?)GetValue(ThumbStrokeProperty);
        set => SetValue(ThumbStrokeProperty, value);
    }

    public int SegmentCount
    {
        get => (int)GetValue(SegmentCountProperty);
        set => SetValue(SegmentCountProperty, value);
    }

    public double TrackThickness
    {
        get => (double)GetValue(TrackThicknessProperty);
        set => SetValue(TrackThicknessProperty, value);
    }

    public double ThumbDiameter
    {
        get => (double)GetValue(ThumbDiameterProperty);
        set => SetValue(ThumbDiameterProperty, value);
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        InvalidateVisual();
        _commitTimer.Stop();
        _commitTimer.Start();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var barHeight = Math.Clamp(TrackThickness, 2, height);
        var top = (height - barHeight) / 2;
        var radius = barHeight / 2;
        var range = Maximum - Minimum;
        var fraction = range <= 0 ? 0 : Math.Clamp((Value - Minimum) / range, 0, 1);
        var thumbSize = Math.Clamp(ThumbDiameter, 6, Math.Min(width, height));
        var thumbCenter = thumbSize / 2 + Math.Max(0, width - thumbSize) * fraction;

        if (TrackBrush is { } track)
        {
            drawingContext.DrawRoundedRectangle(track, null, new Rect(0, top, width, barHeight), radius, radius);
        }

        var filledWidth = fraction >= 1 ? width : Math.Min(width, thumbCenter);
        if (filledWidth > 0.5 && FillBrush is { } fill)
        {
            drawingContext.DrawRoundedRectangle(fill, null, new Rect(0, top, filledWidth, barHeight), radius, radius);
        }

        var segments = Math.Max(2, SegmentCount);
        if (DividerBrush is { } divider)
        {
            for (var i = 1; i < segments; i++)
            {
                var x = width * i / segments - 1;
                drawingContext.DrawRoundedRectangle(divider, null, new Rect(x, top + 1, 2, barHeight - 2), 1, 1);
            }
        }

        if (ThumbFill is not { } thumbFill)
        {
            return;
        }

        var center = new Point(thumbCenter, top);
        var pen = ThumbStroke is { } stroke ? new Pen(stroke, 2) : null;
        drawingContext.DrawEllipse(thumbFill, pen, center, thumbSize / 2, thumbSize / 2);
    }

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}