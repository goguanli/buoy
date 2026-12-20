using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Buoy.Sample.Meal;

/// <summary>
/// 出球台与飞行中的彩球：与筒内球同款径向渐变、暗色描边、左上高光与最多两行的白色粗体标签。
/// 直径、字号与高亮圈（Glow）都是依赖属性，飞行时可逐帧动画；球画在控件自身中心，布局尺寸由 Width/Height 决定。
/// </summary>
internal sealed class BallBadge : FrameworkElement
{
    private static readonly Typeface LabelFace = new(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush LabelBrush = BallDrumControl.FreezeSolid(Colors.White);
    private static readonly Brush SpecularBrush = BallDrumControl.FreezeSolid(BallDrumControl.WithAlpha(Colors.White, 0x6B));
    private static readonly Pen RingPen = CreateRingPen();

    private readonly string _name;
    private readonly Brush _fill;
    private readonly Pen _edgePen;
    private readonly Brush _glowBrush;
    private FormattedText? _label;
    private double _labelFont = -1;
    private double _labelWidth = -1;
    private double _labelDpi = -1;

    public BallBadge(string name, Color glowColor)
    {
        _name = name ?? string.Empty;
        var color = BallDrumControl.ColorFor(_name);
        _fill = BallDrumControl.BallBrush(color);
        _edgePen = CreateEdgePen(color);
        _glowBrush = BallDrumControl.FreezeSolid(BallDrumControl.WithAlpha(glowColor, 0x29));
        SnapsToDevicePixels = true;
    }

    public static readonly DependencyProperty DiameterProperty = DependencyProperty.Register(
        nameof(Diameter),
        typeof(double),
        typeof(BallBadge),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Diameter
    {
        get => (double)GetValue(DiameterProperty);
        set => SetValue(DiameterProperty, value);
    }

    public static readonly DependencyProperty LabelFontSizeProperty = DependencyProperty.Register(
        nameof(LabelFontSize),
        typeof(double),
        typeof(BallBadge),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double LabelFontSize
    {
        get => (double)GetValue(LabelFontSizeProperty);
        set => SetValue(LabelFontSizeProperty, value);
    }

    public static readonly DependencyProperty GlowProperty = DependencyProperty.Register(
        nameof(Glow),
        typeof(double),
        typeof(BallBadge),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>高亮圈透明度 0..1：最新落台的球、飞行中的球为 1。</summary>
    public double Glow
    {
        get => (double)GetValue(GlowProperty);
        set => SetValue(GlowProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var r = Diameter / 2;
        if (r <= 0.5 || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var glow = Math.Max(0, Math.Min(1, Glow));
        if (glow > 0.01)
        {
            var partial = glow < 0.99;
            if (partial)
            {
                dc.PushOpacity(glow);
            }

            dc.DrawEllipse(_glowBrush, null, center, r + 10, r + 10);
            dc.DrawEllipse(null, RingPen, center, r + 4, r + 4);
            if (partial)
            {
                dc.Pop();
            }
        }

        dc.DrawEllipse(_fill, _edgePen, center, r, r);
        dc.DrawEllipse(SpecularBrush, null, new Point(center.X - r * 0.33, center.Y - r * 0.4), r * 0.27, r * 0.17);

        var font = LabelFontSize;
        if (_name.Length == 0 || font <= 0.5)
        {
            return;
        }

        var maxWidth = Math.Max(8, Diameter * 0.8);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_label is null || _labelFont != font || _labelWidth != maxWidth || _labelDpi != dpi)
        {
            _label = new FormattedText(
                _name,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                LabelFace,
                font,
                LabelBrush,
                dpi)
            {
                MaxTextWidth = maxWidth,
                MaxLineCount = 2,
                Trimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center
            };
            _labelFont = font;
            _labelWidth = maxWidth;
            _labelDpi = dpi;
        }

        dc.DrawText(_label, new Point(center.X - maxWidth / 2, center.Y - _label.Height / 2));
    }

    private static Pen CreateEdgePen(Color color)
    {
        var pen = new Pen(BallDrumControl.FreezeSolid(BallDrumControl.WithAlpha(BallDrumControl.Darken(color, 0.35), 0x73)), 1);
        pen.Freeze();
        return pen;
    }

    private static Pen CreateRingPen()
    {
        var pen = new Pen(BallDrumControl.FreezeSolid(Colors.White), 3.5);
        pen.Freeze();
        return pen;
    }
}
