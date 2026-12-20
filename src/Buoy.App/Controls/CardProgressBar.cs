using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Buoy.App.Controls;

/// <summary>
/// 卡片底部的一体化进度条：点击或拖动即可修改进度，
/// 松手（或失去捕获）时抛出 <see cref="CommittedEvent"/> 交给外层持久化。
/// </summary>
public sealed class CardProgressBar : FrameworkElement
{
    private const double ThumbDiameter = 9;

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value),
        typeof(double),
        typeof(CardProgressBar),
        new FrameworkPropertyMetadata(
            0d,
            FrameworkPropertyMetadataOptions.AffectsRender,
            null,
            (_, value) => Math.Clamp((double)value, 0, 100)));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush),
        typeof(Brush),
        typeof(CardProgressBar),
        new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush),
        typeof(Brush),
        typeof(CardProgressBar),
        new FrameworkPropertyMetadata(Brushes.Gainsboro, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThumbBrushProperty = DependencyProperty.Register(
        nameof(ThumbBrush),
        typeof(Brush),
        typeof(CardProgressBar),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsEditableProperty = DependencyProperty.Register(
        nameof(IsEditable),
        typeof(bool),
        typeof(CardProgressBar),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly RoutedEvent CommittedEvent = EventManager.RegisterRoutedEvent(
        nameof(Committed),
        RoutingStrategy.Bubble,
        typeof(RoutedEventHandler),
        typeof(CardProgressBar));

    public event RoutedEventHandler Committed
    {
        add => AddHandler(CommittedEvent, value);
        remove => RemoveHandler(CommittedEvent, value);
    }

    private bool _dragging;
    private bool _hover;

    public CardProgressBar()
    {
        Focusable = false;
        SnapsToDevicePixels = true;
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush? FillBrush
    {
        get => (Brush?)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush? ThumbBrush
    {
        get => (Brush?)GetValue(ThumbBrushProperty);
        set => SetValue(ThumbBrushProperty, value);
    }

    public bool IsEditable
    {
        get => (bool)GetValue(IsEditableProperty);
        set => SetValue(IsEditableProperty, value);
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, hitTestParameters.HitPoint);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var active = _hover || _dragging;
        var barHeight = active ? Math.Min(5, height) : Math.Min(3, height);
        var top = (height - barHeight) / 2;
        var radius = barHeight / 2;
        var fraction = Math.Clamp(Value / 100, 0, 1);
        var fillWidth = fraction >= 1 ? width : width * fraction;

        if (TrackBrush is { } track)
        {
            drawingContext.DrawRoundedRectangle(track, null, new Rect(0, top, width, barHeight), radius, radius);
        }

        if (fillWidth > 0.5 && FillBrush is { } fill)
        {
            drawingContext.DrawRoundedRectangle(fill, null, new Rect(0, top, fillWidth, barHeight), radius, radius);
        }

        if (!active || ThumbBrush is not { } thumb)
        {
            return;
        }

        var centerX = Math.Clamp(width * fraction, ThumbDiameter / 2, Math.Max(ThumbDiameter / 2, width - ThumbDiameter / 2));
        var pen = FillBrush is { } ring ? new Pen(ring, 2) : null;
        drawingContext.DrawEllipse(thumb, pen, new Point(centerX, height / 2), ThumbDiameter / 2, ThumbDiameter / 2);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (!IsEditable)
        {
            return;
        }

        _hover = true;
        Cursor = Cursors.Hand;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragging)
        {
            return;
        }

        _hover = false;
        Cursor = IsEditable ? Cursors.Hand : null;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEditable)
        {
            return;
        }

        _dragging = true;
        CaptureMouse();
        TrackPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging)
        {
            return;
        }

        TrackPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging)
        {
            return;
        }

        TrackPoint(e.GetPosition(this));
        FinishDrag();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging)
        {
            FinishDrag();
        }
    }

    private void TrackPoint(Point point)
    {
        var width = ActualWidth;
        if (width <= 0)
        {
            return;
        }

        var fraction = Math.Clamp(point.X / width, 0, 1);
        SetCurrentValue(ValueProperty, Math.Round(fraction * 100));
        InvalidateVisual();
    }

    private void FinishDrag()
    {
        _dragging = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        InvalidateVisual();
        RaiseEvent(new RoutedEventArgs(CommittedEvent));
    }
}
