using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Buoy.Sample.Meal;

/// <summary>
/// 双色球式摇奖筒：玻璃筒里按词条数生成彩球，待机时按黄金角铺开；
/// 开转后球在筒内受重力、碰撞与随机气流冲量翻滚；停摇后中奖球隐藏（由视图的飞行动画接管，
/// 从右上角「出球口」弹出筒外落到出球台），其余球压暗。
/// 物理坐标归一化在单位圆内（1 = 可活动半径），筒体尺寸变化时球不会溢出。
/// </summary>
internal sealed class BallDrumControl : FrameworkElement
{
    public const double BaseRadius = 162; // 筒半径 348/2-12；球径与物理参数都以它为准
    public const double GateAngleDegrees = -38; // 出球口在环上的方向（1 点半），屏幕坐标系（y 向下）
    private const double Gravity = 1500 / BaseRadius;
    private const double Restitution = 0.75;
    private const double StepSeconds = 1.0 / 120;
    private const double MaxFrameSeconds = 0.05;
    private const double GoldenAngle = 2.399963229728653;
    private const double TwoPi = Math.PI * 2;
    private const double DegToRad = Math.PI / 180;
    private static readonly double GateRad = GateAngleDegrees * DegToRad;
    public static readonly double GateDirX = Math.Cos(GateRad);
    public static readonly double GateDirY = Math.Sin(GateRad);
    public const string DefaultEmptyText = "先加点词条，再开转";

    private static readonly Color[] Palette =
    {
        Color.FromRgb(0xEE, 0x6F, 0x3E),
        Color.FromRgb(0xE3, 0xA2, 0x33),
        Color.FromRgb(0x41, 0xA2, 0x73),
        Color.FromRgb(0x2A, 0x9A, 0x95),
        Color.FromRgb(0x44, 0x84, 0xE4),
        Color.FromRgb(0x7E, 0x6E, 0xDD),
        Color.FromRgb(0xDD, 0x5F, 0x92),
        Color.FromRgb(0xD2, 0x54, 0x54),
        Color.FromRgb(0xA0, 0x94, 0x34),
        Color.FromRgb(0x3F, 0x97, 0xB0),
        Color.FromRgb(0x5B, 0x6F, 0xD0),
        Color.FromRgb(0xB5, 0x5C, 0xAD)
    };

    private static readonly Brush[] PaletteBrushes = CreatePaletteBrushes();
    private static readonly Typeface LabelFace = new(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush LabelBrush = FreezeSolid(Colors.White);
    private static readonly Brush SpecularBrush = FreezeSolid(WithAlpha(Colors.White, 0x6B));
    private static readonly Brush GlareStrongBrush = FreezeSolid(WithAlpha(Colors.White, 0x57));
    private static readonly Brush GlareSoftBrush = FreezeSolid(WithAlpha(Colors.White, 0x29));
    private static readonly Brush GlassBrush = CreateGlassBrush();
    private static readonly Pen GlassRimPen = FreezePen(Color.FromRgb(0xD5, 0xDE, 0xEC), 1.5);
    private static readonly Pen RimShadePen = FreezePen(WithAlpha(Color.FromRgb(0x10, 0x18, 0x28), 0x12), 3);
    private static readonly Brush GateHousingBrush = CreateGateHousingBrush();
    private static readonly Pen GateHousingPen = FreezePen(Color.FromRgb(0xC7, 0xD8, 0xFA), 1.5);
    private static readonly Brush GateOpeningBrush = FreezeSolid(Color.FromRgb(0x31, 0x40, 0x5A));
    private static readonly Brush GateGlintBrush = FreezeSolid(WithAlpha(Colors.White, 0x38));
    private static readonly Brush FallbackAccent = FreezeSolid(Color.FromRgb(0x2F, 0x6F, 0xEB));

    private enum Phase
    {
        Idle,
        Mixing,
        Drawing,
        Out
    }

    private sealed class Ball
    {
        public double X;
        public double Y;
        public double Vx;
        public double Vy;
        public double Angle;
        public double Spin;
        public double Radius;
        public Brush Fill = Brushes.Gray;
        public Pen EdgePen = new(Brushes.Black, 1);
        public FormattedText? Label;
        public double LabelWidth;
    }

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _random = new();

    private string[] _names = Array.Empty<string>();
    private Ball[] _balls = Array.Empty<Ball>();
    private double _ballRadius;
    private double _labelFontSize;
    private double _u;
    private Phase _phase = Phase.Idle;
    private int _winner = -1;
    private double _dim;
    private double _drawMs = 1;
    private double _drawElapsedMs;
    private double _mixTime;
    private double _nextBlow;
    private double _wobbleDeg;
    private double _mixWobble;
    private double _acc;
    private double _lastFrame;
    private Action? _completed;
    private string _emptyText = DefaultEmptyText;

    private Brush _accentBrush = FallbackAccent;

    public BallDrumControl()
    {
        SnapsToDevicePixels = true;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => OnTick();
        Loaded += (_, _) =>
        {
            RebuildLabels();
            if (_phase == Phase.Mixing || _phase == Phase.Drawing)
            {
                StartTimer();
            }

            InvalidateVisual();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(
        nameof(IsBusy),
        typeof(bool),
        typeof(BallDrumControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>开转中：外圈轨道上显示一段弧光。</summary>
    public bool IsBusy
    {
        get => (bool)GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public static readonly DependencyProperty BusyAngleProperty = DependencyProperty.Register(
        nameof(BusyAngle),
        typeof(double),
        typeof(BallDrumControl),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>外圈弧光的起始角度，由视图在开转期间循环驱动。</summary>
    public double BusyAngle
    {
        get => (double)GetValue(BusyAngleProperty);
        set => SetValue(BusyAngleProperty, value);
    }

    public Brush AccentBrush
    {
        get => _accentBrush;
        set
        {
            _accentBrush = value;
            InvalidateVisual();
        }
    }

    public Brush EmptyTextBrush { get; set; } = FreezeSolid(Color.FromRgb(0x7D, 0x8A, 0x9E));

    public Brush TrackBrush { get; set; } = FreezeSolid(Color.FromRgb(0xE4, 0xE9, 0xF1));

    /// <summary>筒内没有球时居中的提示文案。</summary>
    public string EmptyText
    {
        get => _emptyText;
        set
        {
            var text = value ?? string.Empty;
            if (_emptyText == text)
            {
                return;
            }

            _emptyText = text;
            InvalidateVisual();
        }
    }

    public int BallCount => _balls.Length;

    public static Color ColorFor(string name) => Palette[ColorIndexFor(name)];

    /// <summary>按名称稳定取色的实心色，用于词条圆点、历史圆点。</summary>
    public static Brush BrushFor(string name) => PaletteBrushes[ColorIndexFor(name)];

    /// <summary>球边描边色：本色压暗后带透明。</summary>
    public static Color EdgeColorFor(string name) => WithAlpha(Darken(ColorFor(name), 0.35), 0x73);

    public static Brush SectorBrush(int index) => PaletteBrushes[((index % Palette.Length) + Palette.Length) % Palette.Length];

    public static double DesignRadius(int count) => Metrics(Math.Max(1, count)).Radius;

    public static double DesignFontSize(int count) => Metrics(Math.Max(1, count)).FontSize;

    /// <summary>待机时第 index 颗球（共 count 颗）的归一化位置（1 = 可活动半径），供放回动画落位衔接。</summary>
    public static Point IdlePosition(int index, int count)
    {
        if (count <= 0 || index < 0 || index >= count)
        {
            return new Point();
        }

        var u = Metrics(count).Radius / BaseRadius;
        var position = IdlePositions(count, u)[index];
        return new Point(position.X, position.Y);
    }

    /// <summary>球面色：径向渐变（高光 → 本色 → 暗部），球与结果色点共用。</summary>
    public static Brush BallBrush(Color color)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.32, 0.28),
            RadiusX = 0.62,
            RadiusY = 0.62
        };
        brush.GradientStops.Add(new GradientStop(Lighten(color, 0.62), 0.0));
        brush.GradientStops.Add(new GradientStop(Lighten(color, 0.18), 0.42));
        brush.GradientStops.Add(new GradientStop(color, 0.82));
        brush.GradientStops.Add(new GradientStop(Darken(color, 0.22), 1.0));
        brush.Freeze();
        return brush;
    }

    private static int ColorIndexFor(string name)
    {
        var hash = 2166136261u;
        foreach (var ch in name ?? string.Empty)
        {
            hash ^= ch;
            hash *= 16777619u;
        }

        return (int)(hash % (uint)Palette.Length);
    }

    private static (double Radius, double FontSize) Metrics(int count) => count switch
    {
        1 => (64, 15),
        2 => (58, 15),
        3 => (54, 14),
        4 => (50, 13.5),
        5 => (46, 13),
        6 => (42, 12.5),
        7 => (39, 12),
        8 => (36, 11.5),
        <= 10 => (32, 11),
        <= 12 => (29, 10.5),
        _ => (25, 9.5)
    };

    private static (double X, double Y)[] IdlePositions(int count, double u)
    {
        var points = new (double X, double Y)[count];
        switch (count)
        {
            case 1:
                points[0] = (0, 0);
                break;
            case 2:
                var half = 1 - u - 0.03;
                points[0] = (-half, 0);
                points[1] = (half, 0);
                break;
            case 3:
                var ring = 1 - u - 0.05;
                for (var i = 0; i < 3; i++)
                {
                    var rad = (-90 + i * 120) * DegToRad;
                    points[i] = (ring * Math.Cos(rad), ring * Math.Sin(rad));
                }

                break;
            case 4:
                const double q = 0.36;
                points[0] = (-q, -q);
                points[1] = (q, -q);
                points[2] = (-q, q);
                points[3] = (q, q);
                break;
            default:
                var reach = 1 - u - 0.04;
                for (var i = 0; i < count; i++)
                {
                    var phi = i * GoldenAngle;
                    var distance = reach * Math.Sqrt((i + 0.5) / count);
                    points[i] = (distance * Math.Cos(phi), distance * Math.Sin(phi));
                }

                break;
        }

        return points;
    }

    public void SetEntries(IReadOnlyList<string> entries)
    {
        _completed = null;
        _timer.Stop();
        _phase = Phase.Idle;
        _winner = -1;
        _dim = 0;
        _wobbleDeg = 0;
        _mixWobble = 0;
        _acc = 0;

        var count = entries.Count;
        _names = new string[count];
        for (var i = 0; i < count; i++)
        {
            _names[i] = entries[i];
        }

        _balls = new Ball[count];
        if (count > 0)
        {
            var (radius, fontSize) = Metrics(count);
            _ballRadius = radius;
            _labelFontSize = fontSize;
            _u = radius / BaseRadius;
            var positions = IdlePositions(count, _u);
            for (var i = 0; i < count; i++)
            {
                var color = ColorFor(_names[i]);
                var ball = new Ball
                {
                    X = positions[i].X,
                    Y = positions[i].Y,
                    Radius = radius,
                    Fill = BallBrush(color),
                    EdgePen = FreezePen(EdgeColorFor(_names[i]), 1)
                };
                ball.LabelWidth = Math.Max(16, 2 * radius * 0.8);
                ball.Label = BuildLabel(_names[i], fontSize, ball.LabelWidth);
                _balls[i] = ball;
            }
        }

        InvalidateVisual();
    }

    public void BeginMix()
    {
        if (_balls.Length == 0)
        {
            return;
        }

        _phase = Phase.Mixing;
        _winner = -1;
        _dim = 0;
        _completed = null;
        _mixTime = 0;
        _nextBlow = 0.12;
        _acc = 0;
        _wobbleDeg = 0;
        _mixWobble = 0;

        foreach (var ball in _balls)
        {
            ball.Vx = Range(-320, 320) / BaseRadius;
            ball.Vy = Range(-560, -140) / BaseRadius;
            ball.Spin = Range(-420, 420) * DegToRad;
        }

        StartTimer();
        InvalidateVisual();
    }

    /// <summary>
    /// 停摇出球：隐藏中奖球并压暗其余球，经过 durationMs 后停表（飞行动画由视图接管）。
    /// </summary>
    public void PlayDraw(int index, double durationMs, Action? completed)
    {
        if (index < 0 || index >= _balls.Length)
        {
            completed?.Invoke();
            return;
        }

        _winner = index;
        _phase = Phase.Drawing;
        _drawMs = Math.Max(1, durationMs);
        _drawElapsedMs = 0;
        _completed = completed;
        StartTimer();
    }

    /// <summary>把已抽中（隐藏）的球落定到出球口内侧并结束出球，供放回动画的落点与之衔接。</summary>
    public void ParkWinner()
    {
        if (_winner < 0 || _winner >= _balls.Length)
        {
            return;
        }

        var winner = _balls[_winner];
        var inner = GateInnerDistance(CurrentRadius());
        winner.X = GateDirX * inner;
        winner.Y = GateDirY * inner;
        winner.Vx = 0;
        winner.Vy = 0;
        winner.Angle = 0;
        winner.Spin = 0;
        _phase = Phase.Out;
        _dim = 1;
        _wobbleDeg = 0;
        _completed = null;
        _timer.Stop();
        InvalidateVisual();
    }

    /// <summary>把已抽出（隐藏）的中奖球从筒里彻底移除；用完最后一颗时筒变空。</summary>
    public void RemoveWinner()
    {
        if (_winner < 0 || _winner >= _balls.Length)
        {
            return;
        }

        var balls = new Ball[_balls.Length - 1];
        var names = new string[_names.Length - 1];
        for (int i = 0, k = 0; i < _balls.Length; i++)
        {
            if (i == _winner)
            {
                continue;
            }

            balls[k] = _balls[i];
            names[k] = _names[i];
            k++;
        }

        _balls = balls;
        _names = names;
        _winner = -1;
        _phase = Phase.Idle;
        _completed = null;
        _timer.Stop();
        _wobbleDeg = 0;
        _acc = 0;
        if (_balls.Length == 0)
        {
            _dim = 0;
        }

        InvalidateVisual();
    }

    /// <summary>取某颗球当前的归一化位置（1 = 可活动半径）、角度与设计球径，供飞行动画衔接。</summary>
    public bool TryGetBallPose(int index, out double nx, out double ny, out double angleDeg, out double radiusDesign)
    {
        if (index < 0 || index >= _balls.Length)
        {
            nx = ny = angleDeg = radiusDesign = 0;
            return false;
        }

        var ball = _balls[index];
        nx = ball.X;
        ny = ball.Y;
        angleDeg = ball.Angle / DegToRad;
        radiusDesign = ball.Radius;
        return true;
    }

    /// <summary>中奖球停靠点（出球口内侧）距圆心的归一化距离。</summary>
    public double GateInnerDistance(double radius) => 1 - _u - 2 / Math.Max(8, radius);

    private void StartTimer()
    {
        _lastFrame = _clock.Elapsed.TotalSeconds;
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private void OnTick()
    {
        if (!IsLoaded || (_phase != Phase.Mixing && _phase != Phase.Drawing))
        {
            _timer.Stop();
            return;
        }

        var now = _clock.Elapsed.TotalSeconds;
        var dt = now - _lastFrame;
        _lastFrame = now;
        if (dt <= 0)
        {
            return;
        }

        if (dt > MaxFrameSeconds)
        {
            dt = MaxFrameSeconds;
        }

        Advance(dt);
        InvalidateVisual();
    }

    private void Advance(double dt)
    {
        if (_phase == Phase.Mixing)
        {
            _mixTime += dt;
            while (_mixTime >= _nextBlow)
            {
                Blow();
                _nextBlow += 0.11 + _random.NextDouble() * 0.05;
            }

            _wobbleDeg = Math.Sin(_mixTime * TwoPi / 0.26) * 1.6;
            _mixWobble = _wobbleDeg;
            StepAccumulated(dt, includeWinner: true);
            return;
        }

        if (_phase != Phase.Drawing)
        {
            return;
        }

        _drawElapsedMs += dt * 1000;
        var envelope = Math.Max(0, 1 - _drawElapsedMs / 220);
        _wobbleDeg = _mixWobble * envelope;
        _dim = Math.Min(1, _drawElapsedMs / 300);
        StepAccumulated(dt, includeWinner: false);

        if (_drawElapsedMs < _drawMs)
        {
            return;
        }

        // 中奖球归位到出球口内侧，等视图的飞行动画把球「接走」
        var winner = _balls[_winner];
        var inner = GateInnerDistance(CurrentRadius());
        winner.X = GateDirX * inner;
        winner.Y = GateDirY * inner;
        winner.Vx = 0;
        winner.Vy = 0;
        winner.Angle = 0;
        winner.Spin = 0;
        _phase = Phase.Out;
        _dim = 1;
        _wobbleDeg = 0;
        _timer.Stop();
        InvalidateVisual();
        var callback = _completed;
        _completed = null;
        callback?.Invoke();
    }

    private void StepAccumulated(double dt, bool includeWinner)
    {
        _acc += dt;
        var steps = 0;
        while (_acc >= StepSeconds && steps < 10)
        {
            StepPhysics(StepSeconds, includeWinner);
            _acc -= StepSeconds;
            steps++;
        }

        if (steps >= 10)
        {
            _acc = 0;
        }
    }

    private void Blow()
    {
        var count = _random.Next(2, 4);
        for (var k = 0; k < count; k++)
        {
            var ball = _balls[_random.Next(_balls.Length)];
            ball.Vx += Range(-260, 260) / BaseRadius;
            ball.Vy -= Range(180, 420) / BaseRadius;
            ball.Spin += Range(-360, 360) * DegToRad;
        }
    }

    private void StepPhysics(double h, bool includeWinner)
    {
        var maxDistance = 1 - _u;
        var minimum = 2 * _u;
        var balls = _balls;
        var count = balls.Length;
        for (var i = 0; i < count; i++)
        {
            if (!includeWinner && i == _winner)
            {
                continue;
            }

            var ball = balls[i];
            ball.Vy += Gravity * h;
            ball.X += ball.Vx * h;
            ball.Y += ball.Vy * h;
            ball.Angle += ball.Spin * h;

            var distance = Math.Sqrt(ball.X * ball.X + ball.Y * ball.Y);
            if (distance > maxDistance && distance > 1e-9)
            {
                var nx = ball.X / distance;
                var ny = ball.Y / distance;
                ball.X = nx * maxDistance;
                ball.Y = ny * maxDistance;
                var vn = ball.Vx * nx + ball.Vy * ny;
                if (vn > 0)
                {
                    ball.Vx -= (1 + Restitution) * vn * nx;
                    ball.Vy -= (1 + Restitution) * vn * ny;
                    ball.Spin += Range(-120, 120) * DegToRad;
                }
            }
        }

        for (var i = 0; i < count; i++)
        {
            if (!includeWinner && i == _winner)
            {
                continue;
            }

            for (var j = i + 1; j < count; j++)
            {
                if (!includeWinner && j == _winner)
                {
                    continue;
                }

                var a = balls[i];
                var b = balls[j];
                var dx = b.X - a.X;
                var dy = b.Y - a.Y;
                var d2 = dx * dx + dy * dy;
                if (d2 >= minimum * minimum || d2 < 1e-12)
                {
                    continue;
                }

                var d = Math.Sqrt(d2);
                var nx = dx / d;
                var ny = dy / d;
                var overlap = (minimum - d) / 2;
                a.X -= nx * overlap;
                a.Y -= ny * overlap;
                b.X += nx * overlap;
                b.Y += ny * overlap;
                var vn = (b.Vx - a.Vx) * nx + (b.Vy - a.Vy) * ny;
                if (vn < 0)
                {
                    var impulse = -(1 + Restitution) * vn / 2;
                    a.Vx -= impulse * nx;
                    a.Vy -= impulse * ny;
                    b.Vx += impulse * nx;
                    b.Vy += impulse * ny;
                }
            }
        }
    }

    private double Range(double min, double max) => min + _random.NextDouble() * (max - min);

    private double CurrentRadius() => Math.Max(8, Math.Min(ActualWidth, ActualHeight) / 2 - 12);

    private void RebuildLabels()
    {
        if (_balls.Length == 0)
        {
            return;
        }

        for (var i = 0; i < _balls.Length; i++)
        {
            var ball = _balls[i];
            ball.Label = BuildLabel(_names[i], _labelFontSize, ball.LabelWidth);
        }
    }

    private FormattedText BuildLabel(string text, double fontSize, double maxWidth) => new(
        text,
        CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight,
        LabelFace,
        fontSize,
        LabelBrush,
        VisualTreeHelper.GetDpi(this).PixelsPerDip)
    {
        MaxTextWidth = maxWidth,
        MaxLineCount = 2,
        Trimming = TextTrimming.CharacterEllipsis,
        TextAlignment = TextAlignment.Center
    };

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        RebuildLabels();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 24)
        {
            return;
        }

        var cx = ActualWidth / 2;
        var cy = ActualHeight / 2;
        var radius = Math.Max(8, size / 2 - 12);
        var ringRadius = radius + 8;
        var center = new Point(cx, cy);
        var scale = radius / BaseRadius;

        // 外圈轨道 + 开转弧光：不随筒体抖动
        dc.DrawEllipse(null, new Pen(TrackBrush, 5), center, ringRadius, ringRadius);
        if (IsBusy)
        {
            DrawBusyArc(dc, center, ringRadius);
        }

        dc.PushTransform(new RotateTransform(_wobbleDeg, cx, cy));

        dc.DrawEllipse(GlassBrush, GlassRimPen, center, radius, radius);

        if (_balls.Length == 0)
        {
            DrawCentered(dc, _emptyText, EmptyTextBrush, 12.5, cx, cy);
        }
        else
        {
            for (var i = 0; i < _balls.Length; i++)
            {
                if (i == _winner)
                {
                    continue;
                }

                DrawBall(dc, _balls[i], cx, cy, radius, scale);
            }
        }

        // 玻璃反光与内沿阴影：画在球之上，让球看起来在玻璃筒里面
        dc.PushClip(new EllipseGeometry(center, radius, radius));
        dc.PushTransform(new RotateTransform(-26, cx, cy));
        dc.DrawEllipse(GlareStrongBrush, null, new Point(cx - radius * 0.26, cy - radius * 0.52), radius * 0.55, radius * 0.2);
        dc.DrawEllipse(GlareSoftBrush, null, new Point(cx + radius * 0.2, cy + radius * 0.62), radius * 0.5, radius * 0.16);
        dc.Pop();
        dc.Pop();
        dc.DrawEllipse(null, RimShadePen, center, radius - 1.5, radius - 1.5);

        DrawGate(dc, cx, cy, ringRadius, radius / BaseRadius);

        dc.Pop();
    }

    private void DrawBall(DrawingContext dc, Ball ball, double cx, double cy, double radius, double scale)
    {
        var px = cx + ball.X * radius;
        var py = cy + ball.Y * radius;
        var opacity = _dim > 0 ? 1 - 0.55 * _dim : 1.0;
        if (opacity < 1)
        {
            dc.PushOpacity(opacity);
        }

        dc.PushTransform(new TranslateTransform(px, py));
        dc.PushTransform(new RotateTransform(ball.Angle / DegToRad));
        dc.PushTransform(new ScaleTransform(scale, scale));

        dc.DrawEllipse(ball.Fill, ball.EdgePen, new Point(0, 0), ball.Radius, ball.Radius);
        dc.DrawEllipse(SpecularBrush, null, new Point(-ball.Radius * 0.33, -ball.Radius * 0.4), ball.Radius * 0.27, ball.Radius * 0.17);
        if (ball.Label is not null)
        {
            dc.DrawText(ball.Label, new Point(-ball.LabelWidth / 2, -ball.Label.Height / 2));
        }

        dc.Pop();
        dc.Pop();
        dc.Pop();
        if (opacity < 1)
        {
            dc.Pop();
        }
    }

    /// <summary>固定在环上 1 点半方向的出球口：白色安装座 + 深色开口 + 两颗蓝色铆钉。</summary>
    private void DrawGate(DrawingContext dc, double cx, double cy, double ringRadius, double scale)
    {
        var s = Math.Max(0.5, scale);
        var gx = cx + ringRadius;
        dc.PushTransform(new RotateTransform(GateAngleDegrees, cx, cy));
        dc.DrawRoundedRectangle(GateHousingBrush, GateHousingPen,
            new Rect(gx - 15 * s, cy - 19 * s, 29 * s, 38 * s), 10 * s, 10 * s);
        dc.DrawRoundedRectangle(GateOpeningBrush, null,
            new Rect(gx + 1 * s, cy - 12 * s, 12 * s, 24 * s), 6 * s, 6 * s);
        dc.DrawRoundedRectangle(GateGlintBrush, null,
            new Rect(gx + 3.5 * s, cy - 9 * s, 3 * s, 18 * s), 1.5 * s, 1.5 * s);
        dc.DrawEllipse(_accentBrush, null, new Point(gx - 8 * s, cy - 13 * s), 2 * s, 2 * s);
        dc.DrawEllipse(_accentBrush, null, new Point(gx - 8 * s, cy + 13 * s), 2 * s, 2 * s);
        dc.Pop();
    }

    private void DrawBusyArc(DrawingContext dc, Point center, double ringRadius)
    {
        var start = BusyAngle;
        var end = start + 68;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(PointAt(center.X, center.Y, ringRadius, start), false, false);
            ctx.ArcTo(PointAt(center.X, center.Y, ringRadius, end), new Size(ringRadius, ringRadius), 0, false, SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        var pen = new Pen(AccentBrush, 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, geometry);
    }

    private static Point PointAt(double cx, double cy, double radius, double deg)
    {
        var rad = (deg - 90) * Math.PI / 180;
        return new Point(cx + radius * Math.Cos(rad), cy + radius * Math.Sin(rad));
    }

    private void DrawCentered(DrawingContext dc, string text, Brush brush, double fontSize, double cx, double cy)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            LabelFace,
            fontSize,
            brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(cx - ft.Width / 2, cy - ft.Height / 2));
    }

    private static Brush[] CreatePaletteBrushes()
    {
        var brushes = new Brush[Palette.Length];
        for (var i = 0; i < Palette.Length; i++)
        {
            brushes[i] = FreezeSolid(Palette[i]);
        }

        return brushes;
    }

    private static Brush CreateGlassBrush()
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.38),
            GradientOrigin = new Point(0.5, 0.38),
            RadiusX = 0.72,
            RadiusY = 0.72
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xF9, 0xFB, 0xFD), 0.58));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xED, 0xF1, 0xF8), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush CreateGateHousingBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xE3, 0xEB, 0xF8), 1.0));
        brush.Freeze();
        return brush;
    }

    internal static Color Lighten(Color color, double amount) => Color.FromRgb(
        (byte)Math.Round(color.R + (255 - color.R) * amount),
        (byte)Math.Round(color.G + (255 - color.G) * amount),
        (byte)Math.Round(color.B + (255 - color.B) * amount));

    internal static Color Darken(Color color, double amount) => Color.FromRgb(
        (byte)Math.Round(color.R * (1 - amount)),
        (byte)Math.Round(color.G * (1 - amount)),
        (byte)Math.Round(color.B * (1 - amount)));

    internal static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    internal static Brush FreezeSolid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FreezePen(Color color, double thickness)
    {
        var pen = new Pen(FreezeSolid(color), thickness);
        pen.Freeze();
        return pen;
    }
}
