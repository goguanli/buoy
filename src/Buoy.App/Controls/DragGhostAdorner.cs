using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Buoy.App.Controls;

/// <summary>拖动卡片时跟随鼠标的浮起副本：卡片快照，阴影一次烘焙，位移直接跟手。</summary>
public sealed class DragGhostAdorner : Adorner
{
    public const double ShadowPad = 22;
    private const double ShadowOffset = 6;

    private readonly Border _ghost;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _move = new(0, 0);

    public DragGhostAdorner(UIElement adornedElement, FrameworkElement source)
        : base(adornedElement)
    {
        IsHitTestVisible = false;

        var width = Math.Max(source.ActualWidth, 32);
        var height = Math.Max(source.ActualHeight, 32);
        var dpi = VisualTreeHelper.GetDpi(source);
        var snapshot = Capture(source, width, height, dpi.DpiScaleX);
        // 特征色卡底是半透明浅色，直接做快照拖到桌面上会透出壁纸；先垫一层不透明的卡片底色。
        var backdrop = default(Color?);
        var cornerRadius = 0d;
        if (source is Border border && border.CornerRadius.TopLeft > 0 && border.Background is SolidColorBrush { Color.A: < 255 })
        {
            cornerRadius = border.CornerRadius.TopLeft;
            backdrop = (Application.Current?.TryFindResource("CardBrush") as SolidColorBrush)?.Color ?? Colors.White;
        }

        var ghostImage = BakeShadow(snapshot, width, height, dpi.DpiScaleX, backdrop, cornerRadius);
        GhostImage = ghostImage;
        GhostWidth = width + ShadowPad * 2;
        GhostHeight = height + ShadowPad * 2;

        _ghost = new Border
        {
            Width = GhostWidth,
            Height = GhostHeight,
            Background = new ImageBrush(ghostImage) { Stretch = Stretch.Fill },
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0, 0),
            RenderTransform = new TransformGroup { Children = { _scale, _move } },
        };

        AddVisualChild(_ghost);

        // 起拖弹出：略小、透明 → 浮起（只跑一次，不参与跟手）。
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var pop = TimeSpan.FromMilliseconds(140);
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1, pop) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, pop) { EasingFunction = ease });
        _ghost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, 1, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease });
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _ghost;

    public BitmapSource GhostImage { get; }

    public double GhostWidth { get; }

    public double GhostHeight { get; }

    protected override Size MeasureOverride(Size constraint)
    {
        _ghost.Measure(constraint);
        return _ghost.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _ghost.Arrange(new Rect(new Point(0, 0), finalSize));
        return finalSize;
    }

    /// <summary>把卡片左上角放到窗口坐标 (x, y)；直接赋值，无动画，避免跟手拖尾与逐帧开销。</summary>
    public void MoveTo(double x, double y)
    {
        if (double.IsNaN(x) || double.IsNaN(y))
        {
            return;
        }

        _move.X = x - ShadowPad;
        _move.Y = y - ShadowPad;
    }

    /// <summary>松手或取消时收缩淡出，结束后从装饰层移除。</summary>
    public void FadeOut(AdornerLayer layer)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var duration = TimeSpan.FromMilliseconds(140);
        var fade = new DoubleAnimation(0, duration) { EasingFunction = ease };
        fade.Completed += (_, _) => layer.Remove(this);
        _ghost.BeginAnimation(OpacityProperty, fade);
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, duration) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, duration) { EasingFunction = ease });
    }

    private static BitmapSource Capture(FrameworkElement source, double width, double height, double scale)
    {
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(width * scale)),
            Math.Max(1, (int)Math.Ceiling(height * scale)),
            96 * scale,
            96 * scale,
            PixelFormats.Pbgra32);
        bitmap.Render(source);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>把卡片快照与柔和阴影合成到一张位图，动画期间不再有特效开销。</summary>
    private static BitmapSource BakeShadow(
        BitmapSource card,
        double width,
        double height,
        double scale,
        Color? backdrop,
        double cornerRadius)
    {
        var totalW = width + ShadowPad * 2;
        var totalH = height + ShadowPad * 2;
        var pxW = Math.Max(1, (int)Math.Ceiling(totalW * scale));
        var pxH = Math.Max(1, (int)Math.Ceiling(totalH * scale));

        var shadow = new DrawingVisual
        {
            Effect = new BlurEffect { Radius = 13, RenderingBias = RenderingBias.Quality },
        };
        using (var dc = shadow.RenderOpen())
        {
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromArgb(0x66, 0x0B, 0x16, 0x24)),
                null,
                new Rect(ShadowPad, ShadowPad + ShadowOffset, width, height),
                10,
                10);
        }

        var shadowBmp = new RenderTargetBitmap(pxW, pxH, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        shadowBmp.Render(shadow);
        shadowBmp.Freeze();

        var composed = new DrawingVisual();
        using (var dc = composed.RenderOpen())
        {
            dc.DrawImage(shadowBmp, new Rect(0, 0, totalW, totalH));
            if (backdrop is { } baseColor)
            {
                var opaque = Color.FromArgb(0xFF, baseColor.R, baseColor.G, baseColor.B);
                dc.DrawRoundedRectangle(
                    new SolidColorBrush(opaque),
                    null,
                    new Rect(ShadowPad, ShadowPad, width, height),
                    cornerRadius,
                    cornerRadius);
            }

            dc.DrawImage(card, new Rect(ShadowPad, ShadowPad, width, height));
        }

        var result = new RenderTargetBitmap(pxW, pxH, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        result.Render(composed);
        result.Freeze();
        return result;
    }
}
