using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Buoy.App.Controls;
using Buoy.App.Platform;
using Buoy.App.Plugins;
using Buoy.App.Services;
using Buoy.App.ViewModels;

namespace Buoy.App.Windows;

/// <summary>
/// 桌宠形态的驻留入口。平时只有一只桌宠，悬停浮出卡通气泡胶囊（尾巴指着脸，按屏幕剩余空间自动选边），单击直接打开主界面；
/// 情绪由任务决定，5 分钟没人理就像浮标一样随波漂流。所有动画由同一个定时器驱动。
/// </summary>
public partial class PetWindow : Window, IResidentHost
{
    private const double PetWidth = 160;
    private const double PetHeight = 150;
    private const double PetCanvasLeft = 20;
    private const double PetCanvasTop = 14;
    private const double HintHeadroom = 44;
    private const double CapsulePad = PetCapsuleView.Pad;
    private const double CapsuleGap = 14;
    private const double CapsuleMargin = 6;
    private const double CapsuleTailEdge = PetCapsuleView.TailEdge;
    private const double DragThreshold = 12;
    private const double BuoyAfterMs = 5 * 60 * 1000;
    private const double FastTickMs = 33;
    private const double SlowTickMs = 66;

    private static readonly SolidColorBrush LampBlueRing = Frozen("#2F6FEB");
    private static readonly SolidColorBrush LampRed = Frozen("#DC4C56");
    private static readonly SolidColorBrush LampYellow = Frozen("#FFD666");
    private static readonly SolidColorBrush LampOff = Frozen("#E4EAF2");
    private static readonly SolidColorBrush LampOffRing = Frozen("#C7D0DD");
    private static readonly SolidColorBrush HaloYellow = Frozen("#FFC94D");
    private static readonly SolidColorBrush HeartBrush = Frozen("#FF7FA5");
    private static readonly SolidColorBrush WaveBrush = Frozen("#2F6FEB");
    private static readonly SolidColorBrush ZOutline = Frozen("#2A62E2");
    private static readonly DropShadowEffect DropGlow = CreateDropGlow();

    private readonly BoardViewModel _viewModel;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(SlowTickMs) };
    private readonly Random _rng = new();
    private readonly QuipBag _quips = new();
    private readonly List<long> _rubTimes = [];
    private readonly List<Fx> _hearts = [];
    private readonly List<Fx> _drops = [];
    private readonly List<Fx> _ripples = [];
    private readonly List<Fx> _zs = [];
    private IReadOnlyList<PluginBarItem> _plugins = [];
    private readonly bool _reduceMotion;
    private readonly ScaleTransform _capsuleScale = new(1, 1);
    private readonly TranslateTransform _capsuleSlide = new();
    private readonly TranslateTransform _bubbleSlide = new();
    private IntPtr _handle;

    // 位置：桌宠盒子左上角（屏幕 DIP）
    private double _petLeft;
    private double _petTop;

    // 指针与拖动
    private bool _hover;
    private bool _capsuleHover;
    private bool _bubbleHover;
    private long _capsuleHideAt;
    private bool _dragPressed;
    private bool _dragging;
    private Point _dragStartCursor;
    private double _dragStartLeft;
    private double _dragStartTop;
    private bool _dropTarget;
    private double _pointerX;
    private long _stillSince;
    private long _lastMoveAt;
    private double _lastMoveX;
    private long _sweepCool;
    private long _rubCool;
    private int _rubDir;
    private int _tilt;

    // 悬停胶囊 / 气泡
    private bool _capsuleShown;
    private bool _capsuleVisible;
    private double _capsuleAlpha;
    private double _capsuleHeight;
    private bool _capsuleHeightDirty = true;
    private PetCapsuleTail _capsuleSide = PetCapsuleTail.Right;
    private double _capsuleTailOffset = 60;
    private string? _bubbleKind;
    private string? _bubbleTaskId;
    private long _bubbleUntil;
    private bool _bubbleShown;
    private bool _bubbleVisible;
    private double _bubbleAlpha;
    private long _flyoutCloseAt;

    // 陪伴
    private long _lastTouch;
    private bool _buoy;
    private long _nextYawnAt;
    private long _nextQuipAt;
    private long _nextSecond;
    private DateTime _today = DateTime.Now.Date;
    private long _happyUntil;
    private long _pettedAt;
    private long _pettedUntil;
    private bool _diving;
    private long _diveAt;
    private bool _hiddenByFullscreen;

    // 一次性动画
    private Flash? _squashFlash;
    private Flash? _rockFlash;
    private Flash? _bodyFlash;
    private Flash? _fxFlash;
    private Flash? _yawnFlash;
    private Flash? _greetFlash;
    private long _pokeUntil;

    // 柔和的小动作：眨眼、瞄旁边、自己弹一下、拖动惯性和挥手
    private long _nextBlinkAt;
    private long _blinkStart;
    private bool _doubleBlink;
    private long _nextGlanceAt;
    private long _glanceUntil;
    private double _glanceX;
    private long _nextBeatAt;
    private double _dragTiltTarget;
    private double _dragLastX;
    private long _dragLastAt;
    private double _armLAngle;
    private double _armRAngle;
    private double _cheekScale = 1;
    private double _cheekOpacity = 0.82;

    // 平滑中的量
    private long _lastTickAt;
    private double _liftY;
    private double _liftScale = 1;
    private double _rockAngle;
    private double _eyeX;
    private double _eyeY;
    private double _eyeTargetX;
    private double _eyeTargetY;
    private double _waveAlpha = 1;
    private double _waveScale = 1;
    private double _waveBackPhase;
    private double _waveFrontPhase;
    private (int State, bool Happy, bool Petted, bool Yawn, bool Dragging, bool BuoyCalm, bool Greet, bool Poke) _expressionKey;
    private Canvas _heartsHost = null!;
    private Canvas _zzzHost = null!;

    /// <summary>一次性动画：记下开始时间和时长，tick 按经过的时间算，到点清掉。</summary>
    private sealed class Flash
    {
        public Flash(string name, long now, double durationMs, double arg = 0)
        {
            Name = name;
            Start = now;
            Duration = durationMs;
            Arg = arg;
        }

        public string Name { get; }
        public long Start { get; }
        public double Duration { get; }
        public double Arg { get; }
        public double Progress(long now) => Math.Clamp((now - Start) / Duration, 0, 1);
        public bool Done(long now) => now - Start >= Duration;
    }

    /// <summary>预置在可视树里的循环小动画：水花、涟漪、爱心、z。</summary>
    private sealed class Fx
    {
        public Fx(UIElement element, int index, double dx = 0)
        {
            Element = element;
            Index = index;
            Dx = dx;
        }

        public UIElement Element { get; }
        public int Index { get; }
        public double Dx { get; }
        public TranslateTransform? Move { get; init; }
        public ScaleTransform? Scale { get; init; }
    }

    public PetWindow(BoardViewModel viewModel)
    {
        InitializeComponent();
        // 桌宠窗口没有文字输入；不关掉输入法的话首次点击聚焦会去注册 TSF 文本服务，卡住 UI 线程几百毫秒
        InputMethod.SetIsInputMethodEnabled(this, false);
        _viewModel = viewModel;
        _reduceMotion = !SystemParameters.ClientAreaAnimation;

        var now = Environment.TickCount64;
        _lastTouch = now;
        _nextSecond = now + 1000;
        _nextQuipAt = now + NextQuipDelay();
        _nextBlinkAt = now + _rng.Next(3800, 5800);
        _nextGlanceAt = now + _rng.Next(2200, 4200);
        _nextBeatAt = now + _rng.Next(6000, 11000);

        var work = SystemParameters.WorkArea;
        _petLeft = double.IsNaN(viewModel.PetLeft) ? work.Right - 36 - PetWidth : viewModel.PetLeft;
        _petTop = double.IsNaN(viewModel.PetTop) ? work.Bottom - 48 - PetHeight : viewModel.PetTop;
        Topmost = viewModel.PetTopmost;

        var capsuleTransform = new TransformGroup();
        capsuleTransform.Children.Add(_capsuleScale);
        capsuleTransform.Children.Add(_capsuleSlide);
        CapsuleHost.RenderTransform = capsuleTransform;
        Bubble.RenderTransform = _bubbleSlide;
        Capsule.Stages = viewModel.BarStages;
        Capsule.SetState(viewModel.TotalTasks, viewModel.OpenTasks, viewModel.OverdueCount, viewModel.UrgentCount);
        Capsule.SetFocus(viewModel.FocusTask);
        Capsule.BoardPresetRequested += preset => BoardPresetRequested?.Invoke(preset);
        Capsule.NewTaskRequested += (_, _) => NewTaskRequested?.Invoke(this, EventArgs.Empty);
        Capsule.TaskOpenRequested += id => TaskOpenRequested?.Invoke(id);
        Capsule.StageUnpinRequested += id => _viewModel.UnpinBarStage(id);
        Capsule.PluginMenuRequested += Capsule_PluginMenuRequested;
        viewModel.BarStages.CollectionChanged += OnBarStagesChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.TasksReloaded += OnTasksReloaded;
        viewModel.PetHappy += OnPetHappy;

        PluginBrowser.Attach(viewModel);
        PluginBrowser.OpenRequested += id =>
        {
            PluginFlyout.IsOpen = false;
            PluginRequested?.Invoke(id);
        };
        PluginBrowser.ManageRequested += (_, _) =>
        {
            PluginFlyout.IsOpen = false;
            ManagePluginsRequested?.Invoke(this, EventArgs.Empty);
        };

        _timer.Tick += OnTick;
        BuildEffects();
        Loaded += OnLoaded;
        ApplyBounds();
        ApplyExpression(PetState.Calm, false, false, false, false, false, false, false);
    }

    public event EventHandler? BoardRequested;
    public event Action<BoardPreset>? BoardPresetRequested;
    public event EventHandler? ManagePluginsRequested;
    public event EventHandler? NewTaskRequested;
    public event Action<string>? TaskOpenRequested;
    public event Action<string>? PluginRequested;

    /// <summary>右键菜单「切换为边条」。</summary>
    public event EventHandler? FormSwitchRequested;

    /// <summary>右键菜单「退出小浮标」。</summary>
    public event EventHandler? ExitRequested;

    /// <summary>主界面开着时不躲全屏应用。</summary>
    public bool KeepVisible { get; set; }

    private static SolidColorBrush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static DropShadowEffect CreateDropGlow()
    {
        var effect = new DropShadowEffect
        {
            Color = Color.FromRgb(0x2F, 0x6F, 0xEB),
            ShadowDepth = 0,
            BlurRadius = 12,
            Opacity = 0.8,
            RenderingBias = RenderingBias.Performance
        };
        effect.Freeze();
        return effect;
    }

    // 段子：10–20 分钟一条；哈欠：漂流中每 1–2 分钟一次
    private static long NextQuipDelay() => 600_000 + Random.Shared.Next(0, 600_000);

    private long NextYawnDelay() => 60_000 + _rng.Next(0, 60_000);

    private static double Lerp(double from, double to, double t) => from + (to - from) * t;

    /// <summary>按 (进度, 值) 折线取值。</summary>
    private static double Piece(double t, params (double At, double Value)[] points)
    {
        for (var i = 1; i < points.Length; i++)
        {
            if (t <= points[i].At)
            {
                var (a, va) = points[i - 1];
                var (b, vb) = points[i];
                return b > a ? Lerp(va, vb, (t - a) / (b - a)) : vb;
            }
        }

        return points[^1].Value;
    }

    private static void SetVisible(UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void BuildEffects()
    {
        var hearts = new Canvas { Width = 120, Height = 120, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        foreach (var (x, y, index) in new[] { (88.0, 22.0, 0), (98.0, 34.0, 1), (79.0, 10.0, 2) })
        {
            var move = new TranslateTransform();
            var scale = new ScaleTransform(0.5, 0.5, 2.8, 2.7);
            var heart = new Canvas
            {
                Width = 5.6,
                Height = 5.4,
                Opacity = 0,
                RenderTransform = new TransformGroup { Children = { move, scale } }
            };
            heart.Children.Add(new Path
            {
                Data = Geometry.Parse("M2.8,1.6 C2.8,-0.2 0,-0.6 0,1.6 C0,3.2 1.8,4 2.8,5.4 C3.8,4 5.6,3.2 5.6,1.6 C5.6,-0.6 2.8,-0.2 2.8,1.6 Z"),
                Fill = HeartBrush
            });
            Canvas.SetLeft(heart, x);
            Canvas.SetTop(heart, y);
            hearts.Children.Add(heart);
            _hearts.Add(new Fx(heart, index) { Move = move, Scale = scale });
        }

        BodyVisuals.Children.Add(hearts);
        _heartsHost = hearts;

        foreach (var (cx, cy, radius, dx, index) in new[]
                 {
                     (48.0, 101.0, 2.0, -9.0, 0),
                     (60.0, 99.0, 2.2, 2.0, 1),
                     (72.0, 101.0, 2.0, 9.0, 2)
                 })
        {
            var move = new TranslateTransform();
            var drop = new Ellipse
            {
                Width = radius * 2,
                Height = radius * 2,
                Fill = WaveBrush,
                Opacity = 0.55,
                RenderTransform = move
            };
            Canvas.SetLeft(drop, cx - radius);
            Canvas.SetTop(drop, cy - radius);
            Droplets.Children.Add(drop);
            _drops.Add(new Fx(drop, index, dx) { Move = move });
        }

        for (var i = 0; i < 3; i++)
        {
            var scale = new ScaleTransform(0.5, 0.5, 24, 5);
            var ripple = new Ellipse
            {
                Width = 48,
                Height = 10,
                Stroke = WaveBrush,
                StrokeThickness = 1.6,
                Opacity = 0,
                RenderTransform = scale
            };
            Canvas.SetLeft(ripple, 36);
            Canvas.SetTop(ripple, 98);
            Ripples.Children.Add(ripple);
            _ripples.Add(new Fx(ripple, i) { Scale = scale });
        }

        var zzz = new Canvas { Width = 120, Height = 120, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        foreach (var (x, y, size, index) in new[]
                 {
                     (100.0, 28.5, 4.0, 0),
                     (106.5, 16.5, 5.0, 1),
                     (113.5, 4.5, 6.0, 2)
                 })
        {
            var move = new TranslateTransform();
            var z = new Canvas { Opacity = 0, RenderTransform = move };
            var line = $"M{x},{y} L{x + size},{y} L{x},{y + size} L{x + size},{y + size}";
            z.Children.Add(MakeZLine(line, ZOutline, 2.6));
            z.Children.Add(MakeZLine(line, Brushes.White, 1.2));
            zzz.Children.Add(z);
            _zs.Add(new Fx(z, index) { Move = move });
        }

        BodyVisuals.Children.Add(zzz);
        _zzzHost = zzz;
    }

    private static Path MakeZLine(string line, Brush brush, double thickness) => new()
    {
        Data = Geometry.Parse(line),
        Stroke = brush,
        StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round
    };

    // ---------------- 生命周期 ----------------

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
        _lastTickAt = Environment.TickCount64;
        UpdateTimerRate();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLong(_handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLong(
            _handle,
            NativeMethods.GwlExStyle,
            style | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _viewModel.BarStages.CollectionChanged -= OnBarStagesChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.TasksReloaded -= OnTasksReloaded;
        _viewModel.PetHappy -= OnPetHappy;
        base.OnClosed(e);
    }

    private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible)
        {
            PluginFlyout.IsOpen = false;
        }

        UpdateTimerRate();
    }

    // 定时器只在窗口可见时跑；躲全屏应用时降到每秒一次，只为看它退没退
    private void UpdateTimerRate()
    {
        if (!IsVisible)
        {
            if (_hiddenByFullscreen)
            {
                _timer.Interval = TimeSpan.FromMilliseconds(1000);
                if (!_timer.IsEnabled)
                {
                    _timer.Start();
                }
            }
            else
            {
                _timer.Stop();
            }

            return;
        }

        var now = Environment.TickCount64;
        var fast = _dragPressed || _hover || _diving || _dropTarget
                   || _squashFlash is not null || _rockFlash is not null || _bodyFlash is not null
                   || _greetFlash is not null || now < _pokeUntil
                   || (_capsuleVisible && _capsuleAlpha is > 0 and < 1)
                   || (_bubbleVisible && _bubbleAlpha is > 0 and < 1)
                   || now < _happyUntil
                   || _viewModel.PetState is PetState.Working or PetState.Alert;
        _timer.Interval = TimeSpan.FromMilliseconds(_reduceMotion ? 250 : fast ? FastTickMs : SlowTickMs);
        if (!_timer.IsEnabled)
        {
            _lastTickAt = now;
            _timer.Start();
        }
    }

    // ---------------- IResidentHost ----------------

    public void SetState(int total, int open, int overdue, int urgent)
    {
        Capsule.SetState(total, open, overdue, urgent);
        _capsuleHeightDirty = true;
        ApplyBounds();
    }

    public void SetPlugins(IReadOnlyList<PluginBarItem> plugins)
    {
        _plugins = plugins;
        Capsule.ShowPlugins(plugins.Count > 0);
        _capsuleHeightDirty = true;
        ApplyBounds();
    }

    // 被叫到前面：已经露面时跳一下、浮到最前；藏着时浮出水面
    public void ShowBar()
    {
        if (!IsVisible)
        {
            if (_hiddenByFullscreen || _diving)
            {
                Surface();
            }
            else
            {
                Show();
                Splash(Environment.TickCount64);
            }

            return;
        }

        BringToFront();
        var now = Environment.TickCount64;
        _bodyFlash = new Flash("hop", now, 700);
        _fxFlash = new Flash("splash", now, 1300);
        Touch(now);
    }

    public void HideBar() => Dive(Environment.TickCount64);

    private void BringToFront()
    {
        if (_handle != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _handle, NativeMethods.HwndTop, 0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        }
    }

    // ---------------- 数据变化 ----------------

    private void OnBarStagesChanged(object? sender, EventArgs e)
    {
        _capsuleHeightDirty = true;
        ApplyBounds();
    }

    private void OnTasksReloaded(object? sender, EventArgs e)
    {
        // 任务一变就算「有事找它」：退出漂流，盯住的小方块也跟着变
        Touch(Environment.TickCount64);
        Capsule.SetFocus(_viewModel.FocusTask);
        _capsuleHeightDirty = true;
        ApplyBounds();
    }

    private void OnPetHappy(object? sender, EventArgs e) => Celebrate(Environment.TickCount64, 2000);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BoardViewModel.FocusTask):
                Capsule.SetFocus(_viewModel.FocusTask);
                _capsuleHeightDirty = true;
                ApplyBounds();
                break;
            case nameof(BoardViewModel.PetTopmost):
                Topmost = _viewModel.PetTopmost;
                break;
            case nameof(BoardViewModel.PetQuips):
                if (_viewModel.PetQuips)
                {
                    _nextQuipAt = Environment.TickCount64 + NextQuipDelay();
                }
                else if (_bubbleKind == "quip")
                {
                    HideBubble();
                }

                break;
            case nameof(BoardViewModel.PetRemind) when !_viewModel.PetRemind:
                if (_bubbleKind == "alert")
                {
                    HideBubble();
                }

                break;
        }
    }

    // ---------------- 陪伴 ----------------

    private bool BubbleShowing
    {
        get
        {
            var now = Environment.TickCount64;
            return _bubbleVisible && (_bubbleUntil > now || _bubbleHover);
        }
    }

    private bool CanBuoy(long now) =>
        _viewModel.PetState is PetState.Calm or PetState.Empty
        && !_hover && !_dragging && !_diving && !BubbleShowing && now >= _happyUntil;

    private bool QuipOk() =>
        _viewModel.PetQuips && !_diving && !_hover && !_dragging
        && _viewModel.PetState != PetState.Alert && !BubbleShowing;

    // 任何互动都算「理它」
    private void Touch(long now)
    {
        _lastTouch = now;
        if (_buoy)
        {
            ExitBuoy();
        }
    }

    private void EnterBuoy(long now)
    {
        _buoy = true;
        _nextYawnAt = now + NextYawnDelay();
    }

    private void ExitBuoy()
    {
        _buoy = false;
        _yawnFlash = null;
    }

    private void Celebrate(long now, double ms)
    {
        _happyUntil = now + (long)ms;
        _bodyFlash = new Flash("jump", now, ms);
        Touch(now);
    }

    // 扑通落水 / 浮出水面
    private void Splash(long now)
    {
        _squashFlash = new Flash("plop", now, 700);
        _bodyFlash = new Flash("hop", now, 700);
        _fxFlash = new Flash("splash", now, 1300);
    }

    private void Petted(long now)
    {
        _pettedAt = now;
        _pettedUntil = now + 1600;
        _rockFlash = new Flash("wiggle", now, 1600);
        _squashFlash = new Flash("giggle", now, 850);
        if (!_reduceMotion)
        {
            _greetFlash = new Flash("greet", now, 900);
        }

        Touch(now);
        if (_viewModel.PetQuips)
        {
            var lines = PetQuips.PetLines;
            ShowBubble("pet", lines[_rng.Next(lines.Length)], null, now, 3000);
        }
    }

    // 指针第一次搭上来：弹一下 + 挥手打招呼
    private void Greet(long now)
    {
        if (_reduceMotion || _diving || _dragging || _viewModel.PetState == PetState.Empty)
        {
            return;
        }

        _greetFlash = new Flash("greet", now, 960);
        _squashFlash = new Flash("greet", now, 460);
        _nextBeatAt = Math.Max(_nextBeatAt, now + 3000);
    }

    // 闲着时自己憋一下：像被轻轻戳了一下的果冻
    private void Beat(long now)
    {
        _squashFlash = new Flash("beat", now, 550);
        _bodyFlash = new Flash("bounce", now, 550);
        _fxFlash = new Flash("beat", now, 1000);
    }

    // 潜入水下，随后藏起来
    private void Dive(long now)
    {
        if (_diving)
        {
            return;
        }

        _diving = true;
        _diveAt = now;
        _capsuleShown = false;
        _bubbleShown = false;
        ExitBuoy();
        PluginFlyout.IsOpen = false;
        _fxFlash = new Flash("dive", now, 1300);
    }

    private void Surface()
    {
        _hiddenByFullscreen = false;
        _diving = false;
        SinkTransform.Y = 0;
        Character.Opacity = 1;
        Show();
        Splash(Environment.TickCount64);
        Touch(Environment.TickCount64);
    }

    // ---------------- 定时器 ----------------

    private void OnTick(object? sender, EventArgs e)
    {
        var now = Environment.TickCount64;
        if (_hiddenByFullscreen)
        {
            if (!IsFullscreenAppForeground())
            {
                Surface();
            }

            return;
        }

        var dt = Math.Clamp(now - _lastTickAt, 0, 250) / 1000.0;
        _lastTickAt = now;
        if (now >= _nextSecond)
        {
            _nextSecond = now + 1000;
            RunSecondChecks(now);
        }

        Animate(now, dt);
        UpdateTimerRate();
    }

    // 每秒看一眼：躲全屏、该不该漂起来、打哈欠、歪头、冒段子、提醒
    private void RunSecondChecks(long now)
    {
        if (!_diving && !KeepVisible && _viewModel.PetTopmost && IsFullscreenAppForeground())
        {
            Dive(now);
            return;
        }

        var canBuoy = CanBuoy(now);
        if (!_buoy && now - _lastTouch >= BuoyAfterMs && canBuoy)
        {
            EnterBuoy(now);
        }

        if (_buoy && !canBuoy)
        {
            ExitBuoy();
        }

        if (_buoy && now >= _nextYawnAt)
        {
            _yawnFlash = new Flash("yawn", now, 1400);
            _nextYawnAt = now + NextYawnDelay();
        }

        // 闲着时偶尔自己弹一下，给点活气
        if (!_reduceMotion && now >= _nextBeatAt)
        {
            if (_viewModel.PetState == PetState.Calm && !_buoy && !_hover && !_dragging
                && now >= _happyUntil && now >= _pettedUntil)
            {
                Beat(now);
                _nextBeatAt = now + _rng.Next(6000, 11000);
            }
            else
            {
                _nextBeatAt = now + 2000;
            }
        }

        // 停住不动：朝指针那一侧歪头
        _tilt = _hover && !_dragPressed && now - _stillSince >= 3000
            ? (_pointerX < _petLeft + PetWidth / 2 ? -1 : 1)
            : 0;

        // 过了零点：逾期要重新算
        if (DateTime.Now.Date != _today)
        {
            _today = DateTime.Now.Date;
            _viewModel.Reload();
        }

        if (!BubbleShowing && !_diving && _viewModel.PetRemind && _viewModel.HasPetAlerts
            && _viewModel.TakePetAlert() is { } line)
        {
            ShowBubble("alert", line.Text, line.TaskId, now, 6000);
        }

        if (now >= _nextQuipAt)
        {
            if (QuipOk())
            {
                var isEmpty = _viewModel.PetState == PetState.Empty;
                ShowBubble("quip", _quips.Next(PetQuips.Pool(DateTime.Now, isEmpty)), null, now, 8000);
                _nextQuipAt = now + NextQuipDelay();
            }
            else
            {
                // 正忙着（指针在身上、告急、提醒气泡还没收起）：过一分钟再看
                _nextQuipAt = now + 60_000;
            }
        }

        if (_flyoutCloseAt > 0 && now >= _flyoutCloseAt)
        {
            _flyoutCloseAt = 0;
            if (!IsPointerOver(CapsuleHost) && !IsPointerOver(PluginFlyoutCard))
            {
                PluginFlyout.IsOpen = false;
            }
        }
    }

    // ---------------- 每帧：表情、变换、小动画 ----------------

    private void Animate(long now, double dt)
    {
        if (_greetFlash is { } greetFlash && greetFlash.Done(now))
        {
            _greetFlash = null;
        }

        var state = _viewModel.PetState;
        var happy = now < _happyUntil;
        var petted = now < _pettedUntil;
        var yawn = _yawnFlash is not null;
        var buoyCalm = _buoy && state == PetState.Calm;
        var greet = _greetFlash is not null;
        var greetStart = _greetFlash?.Start ?? 0;
        var poke = now < _pokeUntil;
        var key = ((int)state, happy, petted, yawn, _dragging, buoyCalm, greet, poke);
        if (key != _expressionKey)
        {
            _expressionKey = key;
            ApplyExpression(state, happy, petted, yawn, _dragging, buoyCalm, greet, poke);
        }

        FadeCapsule(now, dt);
        FadeBubble(now, dt);

        // 信号灯：告急时闪；表情和信号灯不受「减少动画」影响
        LampDot.Opacity = state == PetState.Alert && !happy && now % 800 >= 480 ? 0.35 : 1;

        if (_reduceMotion)
        {
            return;
        }

        var smooth = 1 - Math.Exp(-dt / 0.06);
        var smooth25 = 1 - Math.Exp(-dt / 0.085);

        // 下沉：潜水
        if (_diving)
        {
            var t = Math.Clamp((now - _diveAt) / 350.0, 0, 1);
            SinkTransform.Y = 30 * t * t;
            Character.Opacity = Math.Clamp(1 - (now - _diveAt - 200) / 180.0, 0, 1);
            if (now - _diveAt >= 420)
            {
                _hiddenByFullscreen = true;
                Hide();
                return;
            }
        }
        else
        {
            SinkTransform.Y = 0;
            Character.Opacity = 1;
        }

        // 抬头：悬停 / 被拎出水面 / 任务卡压在身上
        var liftTarget = _dragging ? -6 : _dropTarget ? -4 : _hover ? -2.5 : 0;
        var liftScaleTarget = _dropTarget ? 1.05 : 1;
        _liftY += (liftTarget - _liftY) * smooth;
        _liftScale += (liftScaleTarget - _liftScale) * smooth;
        LiftTranslate.Y = _liftY;
        LiftScale.ScaleX = _liftScale;
        LiftScale.ScaleY = _liftScale;

        // 压扁：被戳、落水，或者正被拎着
        double scaleX = 1, scaleY = 1, squashY = 0;
        if (_squashFlash is { } squash)
        {
            var t = squash.Progress(now);
            switch (squash.Name)
            {
                case "poke":
                    scaleX = Piece(t, (0, 1.0), (0.16, 1.11), (0.38, 0.93), (0.62, 1.035), (0.82, 0.99), (1, 1.0));
                    scaleY = Piece(t, (0, 1.0), (0.16, 0.82), (0.38, 1.09), (0.62, 0.975), (0.82, 1.01), (1, 1.0));
                    break;
                case "greet":
                    scaleX = Piece(t, (0, 1.0), (0.18, 1.07), (0.44, 0.96), (0.70, 1.02), (1, 1.0));
                    scaleY = Piece(t, (0, 1.0), (0.18, 0.90), (0.44, 1.06), (0.70, 0.985), (1, 1.0));
                    break;
                case "giggle":
                    scaleX = Piece(t, (0, 1.0), (0.20, 1.05), (0.40, 0.97), (0.60, 1.03), (0.80, 0.99), (1, 1.0));
                    scaleY = Piece(t, (0, 1.0), (0.20, 0.93), (0.40, 1.05), (0.60, 0.96), (0.80, 1.02), (1, 1.0));
                    break;
                case "beat":
                    scaleX = Piece(t, (0, 1.0), (0.30, 1.05), (0.60, 0.975), (0.82, 1.01), (1, 1.0));
                    scaleY = Piece(t, (0, 1.0), (0.30, 0.93), (0.60, 1.04), (0.82, 0.99), (1, 1.0));
                    break;
                default:
                    squashY = Piece(t, (0, -5.0), (0.45, 3.0), (1, 0.0));
                    scaleX = Piece(t, (0, 1.0), (0.45, 1.06), (1, 1.0));
                    scaleY = Piece(t, (0, 1.05), (0.45, 0.94), (1, 1.0));
                    break;
            }

            if (squash.Done(now))
            {
                _squashFlash = null;
            }
        }
        else if (_dragging)
        {
            scaleX = 0.98;
            scaleY = 1.05;
        }

        SquashOffset.Y = squashY;
        SquashScale.ScaleX = scaleX;
        SquashScale.ScaleY = scaleY;

        // 摇摆：划过 / 摸头 / 歪头 / 拖动惯性 / 悬停时朝指针侧轻靠 / 随波
        if (_rockFlash is { } rock)
        {
            var t = rock.Progress(now);
            _rockAngle = rock.Name == "sweep"
                ? Piece(t, (0, 0.0), (0.35, 6 * rock.Arg), (0.70, -2 * rock.Arg), (1, 0.0))
                : Piece(t, (0, 0.0), (0.25, -4.0), (0.75, 4.0), (1, 0.0));
            if (rock.Done(now))
            {
                _rockFlash = null;
            }
        }
        else if (_dragging)
        {
            _dragTiltTarget *= Math.Exp(-dt / 0.14);
            _rockAngle += (_dragTiltTarget - _rockAngle) * smooth25;
        }
        else if (_buoy)
        {
            _dragTiltTarget = 0;
            _rockAngle = 4.5 * Math.Sin(2 * Math.PI * now / 7600);
        }
        else
        {
            _dragTiltTarget = 0;
            var lean = _hover
                ? Math.Clamp((_pointerX - (_petLeft + PetWidth / 2)) / 80, -1, 1) * 2.6
                : 0;
            _rockAngle += (_tilt * 7 + lean - _rockAngle) * smooth25;
            if (_tilt == 0 && !_hover && Math.Abs(_rockAngle) < 0.05)
            {
                _rockAngle = 0;
            }
        }

        RockRotate.Angle = _rockAngle;

        // 状态层：开心跳两下 > 落水跳一下 > 随波漂 > 告急轻颤 > 平时浮动
        double bodyX = 0, bodyY = 0;
        if (_bodyFlash is { } body)
        {
            if (body.Name == "hop")
            {
                bodyY = Piece(body.Progress(now), (0, 4.0), (0.40, -9.0), (1, 0.0));
            }
            else if (body.Name == "bounce")
            {
                bodyY = Piece(body.Progress(now), (0, 0.0), (0.35, -4.0), (0.70, 1.0), (1, 0.0));
            }
            else
            {
                var hopLength = Math.Min(800, body.Duration / 2);
                if (now - body.Start < hopLength * 2)
                {
                    bodyY = Piece((now - body.Start) % hopLength / hopLength, (0, 0.0), (0.35, -11.0), (0.70, 0.0), (1, 0.0));
                }
            }

            if (body.Done(now))
            {
                _bodyFlash = null;
            }
        }
        else if (_buoy)
        {
            var p = 0.5 - 0.5 * Math.Cos(2 * Math.PI * now / 15200);
            bodyX = -4 + 8 * p;
            bodyY = 3 * p;
        }
        else if (state == PetState.Alert)
        {
            var step = (now / 80) % 2;
            bodyX = step == 0 ? -0.9 : 0.9;
            bodyY = step == 0 ? 1 : 1.6;
        }
        else
        {
            var bobPeriod = _hover ? 1700.0 : state == PetState.Empty ? 5000.0 : 3200.0;
            bodyY = 2.6 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * now / bobPeriod));
        }

        BodyTranslate.X = bodyX;
        BodyTranslate.Y = bodyY;

        // 眼睛：悬停时跟着指针；闲着时偶尔瞄一眼旁边，眨眼时间随机（偶尔连眨两下）
        var eyeSmooth = 1 - Math.Exp(-dt / 0.03);
        if (!_hover && !_dragging && !_buoy)
        {
            if (now >= _nextGlanceAt)
            {
                _nextGlanceAt = now + _rng.Next(2600, 5200);
                if (state != PetState.Empty && _rng.NextDouble() < 0.65)
                {
                    _glanceX = _rng.Next(2) == 0 ? -1.4 : 1.4;
                    _glanceUntil = now + _rng.Next(650, 1100);
                }
            }

            _eyeTargetX = now < _glanceUntil ? _glanceX : 0;
            _eyeTargetY = 0;
        }

        _eyeX += (_eyeTargetX - _eyeX) * eyeSmooth;
        _eyeY += (_eyeTargetY - _eyeY) * eyeSmooth;
        EyeShiftTransform.X = _eyeX;
        EyeShiftTransform.Y = _eyeY;
        if (now >= _nextBlinkAt)
        {
            _blinkStart = now;
            _nextBlinkAt = long.MaxValue;
        }

        if (_blinkStart == 0)
        {
            BlinkScale.ScaleY = 1;
        }
        else
        {
            var blinkElapsed = now - _blinkStart;
            if (blinkElapsed < 120)
            {
                BlinkScale.ScaleY = Lerp(1, 0.1, Math.Clamp(blinkElapsed / 120.0, 0, 1));
            }
            else if (blinkElapsed < 240)
            {
                BlinkScale.ScaleY = 0.1;
            }
            else if (blinkElapsed < 432)
            {
                BlinkScale.ScaleY = Lerp(0.1, 1, (blinkElapsed - 240) / 192.0);
            }
            else
            {
                BlinkScale.ScaleY = 1;
                _blinkStart = 0;
                if (_doubleBlink)
                {
                    _doubleBlink = false;
                    _nextBlinkAt = now + 110;
                }
                else
                {
                    _doubleBlink = _rng.NextDouble() < 0.22;
                    _nextBlinkAt = now + _rng.Next(3800, 5800);
                }
            }
        }

        // 干活：锤子一下一下敲、天线左右晃、灯呼吸
        HammerSwing.Angle = -16 + 30 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * now / 920));
        var workingAnim = state == PetState.Working && !happy;
        var antennaFast = state != PetState.Empty && (state == PetState.Working || happy || _hover || greet);
        AntennaSway.Angle = antennaFast
            ? -5 + 10 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * now / (greet ? 900.0 : 1600.0)))
            : state == PetState.Calm && !_buoy
                ? 2.4 * Math.Sin(2 * Math.PI * now / 6400)
                : 0;
        if (workingAnim)
        {
            var pulse = 0.5 - 0.5 * Math.Cos(2 * Math.PI * now / 8000);
            HaloScale.ScaleX = 0.8 + 0.45 * pulse;
            HaloScale.ScaleY = HaloScale.ScaleX;
            LampHalo.Opacity = 0.25 + 0.3 * pulse;
        }
        else if (state is PetState.Calm or PetState.Working)
        {
            var breath = 0.5 - 0.5 * Math.Cos(2 * Math.PI * now / 3400);
            HaloScale.ScaleX = 0.85 + 0.3 * breath;
            HaloScale.ScaleY = HaloScale.ScaleX;
            LampHalo.Opacity = (0.10 + 0.14 * breath) * (_hover ? 1.45 : 1.0);
        }
        else
        {
            HaloScale.ScaleX = 1;
            HaloScale.ScaleY = 1;
            LampHalo.Opacity = 0.3;
        }

        // 手臂：打招呼/摸头时挥一挥（干活时左手挥，右手拿锤子）；拖动时两只手举起来
        double armLTarget = 0, armRTarget = 0;
        if (_dragging)
        {
            armLTarget = -14;
            armRTarget = 14;
        }
        else if (greet && !happy)
        {
            var wave = 14 + 12 * Math.Cos(2 * Math.PI * (now - greetStart) / 600);
            if (workingAnim)
            {
                armLTarget = -wave;
            }
            else
            {
                armRTarget = wave;
            }
        }

        var armSmooth = 1 - Math.Exp(-dt / 0.035);
        _armLAngle += (armLTarget - _armLAngle) * armSmooth;
        _armRAngle += (armRTarget - _armRAngle) * armSmooth;
        ArmLUpAngle.Angle = _armLAngle;
        ArmRUpAngle.Angle = _armRAngle;

        // 脸颊：悬停时红晕更深一点，被摸头时最明显
        var cheekTarget = petted ? 1.18 : _hover ? 1.12 : 1.0;
        var cheekOpacityTarget = petted ? 1.0 : _hover ? 0.95 : 0.82;
        _cheekScale += (cheekTarget - _cheekScale) * smooth25;
        _cheekOpacity += (cheekOpacityTarget - _cheekOpacity) * smooth25;
        CheekLScale.ScaleX = _cheekScale;
        CheekLScale.ScaleY = _cheekScale;
        CheekRScale.ScaleX = _cheekScale;
        CheekRScale.ScaleY = _cheekScale;
        CheekL.Opacity = _cheekOpacity;
        CheekR.Opacity = _cheekOpacity;

        // 冒汗、星星
        if (Sweat.Visibility == Visibility.Visible)
        {
            var t = now % 1600 / 1600.0;
            SweatDrip.Y = -2 + 9 * t * t;
            Sweat.Opacity = Piece(t, (0, 0.0), (0.25, 0.95), (1, 0.0));
        }

        if (Sparkles.Visibility == Visibility.Visible)
        {
            var twinkle = 0.5 - 0.5 * Math.Cos(2 * Math.PI * now / 1000);
            SparkleScale.ScaleX = 0.55 + 0.55 * twinkle;
            SparkleScale.ScaleY = SparkleScale.ScaleX;
            Sparkles.Opacity = 0.5 + 0.5 * twinkle;
        }

        if (_zzzHost.Visibility == Visibility.Visible)
        {
            foreach (var z in _zs)
            {
                var t = ((now % 2400) + 2400 - z.Index * 800) % 2400 / 2400.0;
                z.Move!.Y = 3 - 10 * t;
                z.Element.Opacity = Piece(t, (0, 0.0), (0.25, 1.0), (0.8, 0.9), (1, 0.0));
            }
        }

        if (_heartsHost.Visibility == Visibility.Visible)
        {
            foreach (var heart in _hearts)
            {
                var t = Math.Clamp((now - _pettedAt - heart.Index * 250) / 1100.0, 0, 1);
                heart.Move!.X = 3 * t;
                heart.Move.Y = 4 - 20 * t;
                heart.Scale!.ScaleX = 0.5 + 0.5 * t;
                heart.Scale.ScaleY = heart.Scale.ScaleX;
                heart.Element.Opacity = Piece(t, (0, 0.0), (0.25, 1.0), (1, 0.0));
            }
        }

        if (_yawnFlash is { } yawnFlash)
        {
            if (yawnFlash.Done(now))
            {
                _yawnFlash = null;
            }
            else
            {
                YawnScale.ScaleY = Piece(yawnFlash.Progress(now), (0, 0.25), (0.4, 1.0), (0.7, 1.0), (1, 0.25));
            }
        }

        if (Beacon.Visibility == Visibility.Visible)
        {
            var t = now % 4000 / 4000.0;
            var fading = t < 0.22;
            BeaconScale.ScaleX = fading ? 0.8 + 2.2 * (t / 0.22) : 3;
            BeaconScale.ScaleY = BeaconScale.ScaleX;
            Beacon.Opacity = fading ? 0.8 * (1 - t / 0.22) : 0;
        }

        // 水：平时慢慢漂；随波漂流时浪更高、更快；被拎出水面时淡出
        _waveBackPhase = (_waveBackPhase + dt / (_buoy ? 2.6 : 4.0)) % 1;
        _waveFrontPhase = (_waveFrontPhase + dt / (_buoy ? 3.4 : 5.2)) % 1;
        WaveBackDrift.X = 30 * _waveBackPhase;
        WaveFrontDrift.X = 30 * (1 - _waveFrontPhase);
        _waveScale += ((_buoy ? 1.6 : 1) - _waveScale) * (1 - Math.Exp(-dt / 0.15));
        WavesBackScale.ScaleY = _waveScale;
        WavesFrontScale.ScaleY = _waveScale;
        _waveAlpha += ((_dragging ? 0 : 1) - _waveAlpha) * (1 - Math.Exp(-dt / 0.07));
        WavesBack.Opacity = 0.12 * _waveAlpha;
        WavesFront.Opacity = 0.28 * _waveAlpha;

        // 水花与涟漪：落水、潜水时来一次；漂流时一圈圈往外推
        var ripplesOn = _buoy || _fxFlash is not null;
        SetVisible(Ripples, ripplesOn);
        SetVisible(Droplets, _fxFlash is { Name: "splash" });
        if (ripplesOn)
        {
            var loop = _buoy && _fxFlash is null;
            var period = loop ? 3600.0 : 1000.0;
            foreach (var ripple in _ripples)
            {
                var delay = ripple.Index * (loop ? 1200.0 : 150.0);
                var t = ((now % (long)period) + period - delay) % period / period;
                ripple.Scale!.ScaleX = 0.5 + 1.5 * t;
                ripple.Scale.ScaleY = ripple.Scale.ScaleX;
                ripple.Element.Opacity = Piece(t, (0, 0.0), (0.2, 0.5), (1, 0.0));
            }
        }

        if (_fxFlash is { } fx)
        {
            if (fx.Name == "splash")
            {
                foreach (var drop in _drops)
                {
                    var t = Math.Clamp((now - fx.Start - drop.Index * 50) / 600.0, 0, 1);
                    drop.Move!.X = drop.Dx * Piece(t, (0, 0.0), (0.45, 1.0), (1, 1.6));
                    drop.Move.Y = Piece(t, (0, 0.0), (0.45, -9.0), (1, 9.0));
                    drop.Element.Opacity = Piece(t, (0, 0.0), (0.2, 0.9), (0.45, 0.9), (1, 0.0));
                }
            }

            if (fx.Done(now))
            {
                _fxFlash = null;
            }
        }
    }

    private void ApplyExpression(PetState state, bool happy, bool petted, bool yawn, bool dragging, bool buoyCalm, bool greet, bool poke)
    {
        var working = state == PetState.Working && !happy;
        var alert = state == PetState.Alert && !happy;
        var empty = state == PetState.Empty && !happy;
        var workingNow = working && !dragging;
        var pokeNow = poke && !petted && !happy;
        var resting = !petted && !happy && !pokeNow && (yawn || empty);

        SetVisible(EyeHappy, petted || happy);
        SetVisible(EyePoke, pokeNow);
        SetVisible(EyeSleep, !pokeNow && resting);
        SetVisible(EyeFocus, !petted && !happy && !pokeNow && !resting && (working || buoyCalm));
        SetVisible(EyeOpen, !petted && !happy && !pokeNow && !resting && !(working || buoyCalm));
        SetVisible(BrowsWorry, alert);
        SetVisible(BrowsFocus, working);

        var plain = !dragging && !petted && !happy && !yawn;
        SetVisible(MouthO, pokeNow || dragging || (plain && !alert && !empty && working));
        SetVisible(MouthGrin, !dragging && (petted || happy));
        SetVisible(MouthYawn, plain && !pokeNow && yawn);
        SetVisible(MouthWorry, plain && !pokeNow && alert);
        SetVisible(MouthFlat, plain && !pokeNow && !alert && empty);
        SetVisible(MouthSmile, plain && !pokeNow && !alert && !empty && !working);

        var leftUp = happy || dragging || (workingNow && greet);
        var rightUp = happy || dragging || workingNow || greet;
        SetVisible(ArmLUp, leftUp);
        SetVisible(ArmRUp, rightUp);
        SetVisible(ArmL, !leftUp);
        SetVisible(ArmR, !rightUp);
        SetVisible(Hammer, workingNow);
        SetVisible(_zzzHost, empty);
        SetVisible(Sweat, alert);
        SetVisible(Sparkles, happy);
        SetVisible(_heartsHost, petted);
        SetVisible(Beacon, _buoy && state != PetState.Empty);

        if (alert)
        {
            LampDot.Fill = LampRed;
            LampDot.Stroke = Brushes.White;
            LampHalo.Fill = LampRed;
            SetVisible(LampHalo, true);
        }
        else if (empty)
        {
            LampDot.Fill = LampOff;
            LampDot.Stroke = LampOffRing;
            SetVisible(LampHalo, false);
        }
        else if (happy)
        {
            LampDot.Fill = LampYellow;
            LampDot.Stroke = Brushes.White;
            LampHalo.Fill = HaloYellow;
            SetVisible(LampHalo, true);
        }
        else
        {
            LampDot.Fill = Brushes.White;
            LampDot.Stroke = LampBlueRing;
            LampHalo.Fill = LampBlueRing;
            SetVisible(LampHalo, true);
            LampHalo.Opacity = working ? 0.3 : 0.16;
        }
    }

    // ---------------- 悬停胶囊 / 气泡 ----------------

    private void ShowCapsule(long now)
    {
        if (_diving || _dragging || _hiddenByFullscreen)
        {
            return;
        }

        _capsuleShown = true;
        _capsuleHideAt = 0;
        if (!_capsuleVisible)
        {
            // 窗口一直给胶囊留着位置，这里只做显隐和淡入，不动窗口 —— 移动/改尺寸后分层窗口的命中区域要晚一拍才刷新，
            // 悬停正好是「要点击/拖动桌宠」的时刻，动窗口会让这一下点击或拖动落到桌面或丢掉
            _capsuleVisible = true;
            _capsuleAlpha = 0;
            CapsuleHost.Opacity = 0;
            CapsuleHost.Visibility = Visibility.Visible;
        }
    }

    private void FadeCapsule(long now, double dt)
    {
        if (!_capsuleVisible)
        {
            return;
        }

        // 离开桌宠和胶囊 0.24 秒后才收，给指针从桌宠走到胶囊留余地；插件浮层开着时不收
        if (_capsuleShown && _capsuleHideAt > 0 && now >= _capsuleHideAt && !PluginFlyout.IsOpen)
        {
            _capsuleShown = false;
        }

        var target = _capsuleShown ? 1 : 0;
        _capsuleAlpha = Math.Abs(_capsuleAlpha - target) < 0.02
            ? target
            : _capsuleAlpha + (target - _capsuleAlpha) * (1 - Math.Exp(-dt / 0.05));
        CapsuleHost.Opacity = _capsuleAlpha;
        var slide = (1 - _capsuleAlpha) * 8;
        _capsuleSlide.X = _capsuleSide switch
        {
            PetCapsuleTail.Right => -slide,
            PetCapsuleTail.Left => slide,
            _ => 0
        };
        _capsuleSlide.Y = _capsuleSide switch
        {
            PetCapsuleTail.Down => -slide,
            PetCapsuleTail.Up => slide,
            _ => 0
        };
        _capsuleScale.ScaleX = _capsuleScale.ScaleY = 0.9 + 0.1 * _capsuleAlpha;
        if (_capsuleAlpha == 0)
        {
            _capsuleVisible = false;
            CapsuleHost.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowBubble(string kind, string text, string? taskId, long now, double ms)
    {
        _bubbleKind = kind;
        _bubbleTaskId = taskId;
        BubbleText.Text = text;
        BubbleGo.Visibility = kind == "alert" ? Visibility.Visible : Visibility.Collapsed;
        BubbleBar.Background = kind == "alert"
            ? (Brush)FindResource("DangerBrush")
            : (Brush)FindResource("AccentBrush");
        _bubbleShown = true;
        _bubbleVisible = true;
        _bubbleUntil = now + (long)ms;
        _bubbleAlpha = 0;
        Bubble.Opacity = 0;
        Bubble.Visibility = Visibility.Visible;
        ApplyBounds();
    }

    private void HideBubble() => _bubbleShown = false;

    private void FadeBubble(long now, double dt)
    {
        if (!_bubbleVisible)
        {
            return;
        }

        // 指针停在气泡上时先不收，方便点「去看」
        if (_bubbleHover)
        {
            _bubbleUntil = Math.Max(_bubbleUntil, now + 300);
        }

        if (now >= _bubbleUntil)
        {
            _bubbleShown = false;
        }

        var target = _bubbleShown ? 1 : 0;
        _bubbleAlpha = Math.Abs(_bubbleAlpha - target) < 0.02
            ? target
            : _bubbleAlpha + (target - _bubbleAlpha) * (1 - Math.Exp(-dt / 0.06));
        Bubble.Opacity = _bubbleAlpha;
        _bubbleSlide.Y = (1 - _bubbleAlpha) * 6;
        if (_bubbleAlpha == 0)
        {
            _bubbleVisible = false;
            _bubbleKind = null;
            Bubble.Visibility = Visibility.Collapsed;
            ApplyBounds();
        }
    }

    private void BubbleGo_Click(object sender, MouseButtonEventArgs e)
    {
        if (_bubbleTaskId is { } id)
        {
            TaskOpenRequested?.Invoke(id);
        }

        HideBubble();
    }

    // ---------------- 布局：窗口 = 桌宠 + 悬停胶囊预留位 + 此刻在屏幕上的气泡 ----------------

    private void ApplyBounds()
    {
        var work = SystemParameters.WorkArea;
        // 不吸附屏幕边，只夹在工作区内（左边允许探出一点，手才不会被切掉）
        _petLeft = Math.Clamp(_petLeft, work.Left - 16, work.Right - 144);
        _petTop = Math.Clamp(_petTop, work.Top, work.Bottom - PetHeight);

        var left = _petLeft;
        var top = _petTop - HintHeadroom;
        var right = _petLeft + PetWidth;
        var bottom = _petTop + PetHeight;

        // 悬停胶囊：按桌宠在屏幕上的位置找空位，尾巴始终指向桌宠的脸。
        // 先试左右（两边都放得下时选朝屏幕中线的一侧）；左右挤不下就放头顶/脚下；都不行再夹回工作区。
        // 胶囊没显示时也照它的位置占着窗口（透明处点击穿透），悬停只淡入淡出，窗口不动。
        if (_capsuleHeightDirty)
        {
            _capsuleHeight = Math.Ceiling(Capsule.MeasureHeight(Math.Max(160, work.Height - 2 * CapsuleMargin)));
            _capsuleHeightDirty = false;
        }

        var workL = work.Left + CapsuleMargin;
        var workT = work.Top + CapsuleMargin;
        var workR = work.Right - CapsuleMargin;
        var workB = work.Bottom - CapsuleMargin;
        var cardW = PetCapsuleView.CardWidth;
        var ch = _capsuleHeight;
        var svgLeft = _petLeft + PetCanvasLeft;
        var svgRight = svgLeft + 120;
        var faceY = _petTop + PetCanvasTop + 62;
        var headX = _petLeft + PetWidth / 2;
        var fitsLeft = svgLeft - CapsuleGap - cardW >= workL;
        var fitsRight = svgRight + CapsuleGap + cardW <= workR;
        var capsuleLeft = 0.0;
        var capsuleTop = 0.0;
        if (fitsLeft || fitsRight)
        {
            var goLeft = fitsLeft && fitsRight ? headX >= (workL + workR) / 2 : fitsLeft;
            _capsuleSide = goLeft ? PetCapsuleTail.Right : PetCapsuleTail.Left;
            capsuleLeft = goLeft ? svgLeft - CapsuleGap - cardW : svgRight + CapsuleGap;
            capsuleTop = Math.Clamp(faceY - ch / 2, workT, Math.Max(workT, workB - ch));
            _capsuleTailOffset = Math.Clamp(faceY - capsuleTop, CapsuleTailEdge, Math.Max(CapsuleTailEdge, ch - CapsuleTailEdge));
        }
        else
        {
            var fitsAbove = _petTop + 2 - ch >= workT;
            var fitsBelow = _petTop + 148 + ch <= workB;
            if (fitsAbove || fitsBelow)
            {
                _capsuleSide = fitsAbove ? PetCapsuleTail.Down : PetCapsuleTail.Up;
                capsuleTop = fitsAbove ? _petTop + 2 - ch : _petTop + 148;
                capsuleLeft = Math.Clamp(headX - cardW / 2, workL, Math.Max(workL, workR - cardW));
                _capsuleTailOffset = Math.Clamp(headX - capsuleLeft, CapsuleTailEdge, Math.Max(CapsuleTailEdge, cardW - CapsuleTailEdge));
            }
            else
            {
                var goLeft = headX >= (workL + workR) / 2;
                _capsuleSide = goLeft ? PetCapsuleTail.Right : PetCapsuleTail.Left;
                capsuleLeft = goLeft
                    ? Math.Clamp(svgLeft - CapsuleGap - cardW, workL, Math.Max(workL, workR - cardW))
                    : Math.Clamp(svgRight + CapsuleGap, workL, Math.Max(workL, workR - cardW));
                capsuleTop = Math.Clamp(faceY - ch / 2, workT, Math.Max(workT, workB - ch));
                _capsuleTailOffset = Math.Clamp(faceY - capsuleTop, CapsuleTailEdge, Math.Max(CapsuleTailEdge, ch - CapsuleTailEdge));
            }
        }

        left = Math.Min(left, capsuleLeft - CapsulePad);
        right = Math.Max(right, capsuleLeft + cardW + CapsulePad);
        top = Math.Min(top, capsuleTop - CapsulePad);
        bottom = Math.Max(bottom, capsuleTop + ch + CapsulePad);

        // 气泡：架在头顶，箭头指着脑袋；太靠上就往下压
        var bubbleRect = Rect.Empty;
        if (_bubbleVisible)
        {
            BubbleCard.Measure(new Size(250, double.PositiveInfinity));
            var width = Math.Ceiling(BubbleCard.DesiredSize.Width);
            var height = Math.Ceiling(BubbleCard.DesiredSize.Height);
            var centerX = _petLeft + PetWidth / 2;
            var bubbleLeft = Math.Clamp(centerX - width / 2, work.Left + 8, Math.Max(work.Left + 8, work.Right - width - 8));
            var bubbleTop = Math.Max(_petTop + 1 - height, work.Top + 4);
            bubbleRect = new Rect(bubbleLeft, bubbleTop, width, height + 4);
            Bubble.Width = width;
            Bubble.Height = height + 4;
            Canvas.SetTop(BubbleArrow, height - 1);
            Canvas.SetLeft(BubbleArrow, Math.Clamp(centerX - bubbleLeft, 16, Math.Max(16, width - 16)) - 5);
            left = Math.Min(left, bubbleRect.Left);
            right = Math.Max(right, bubbleRect.Right);
            top = Math.Min(top, bubbleRect.Top);
            bottom = Math.Max(bottom, bubbleRect.Bottom);
        }

        left = Math.Floor(left);
        top = Math.Floor(top);
        Width = Math.Ceiling(right - left);
        Height = Math.Ceiling(bottom - top);
        Left = left;
        Top = top;
        Canvas.SetLeft(PetStage, _petLeft - left);
        Canvas.SetTop(PetStage, _petTop - top);
        DropHint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(DropHint, _petLeft + PetWidth / 2 - DropHint.DesiredSize.Width / 2);
        Canvas.SetTop(DropHint, _petTop - 30 - top);
        Canvas.SetLeft(CapsuleHost, capsuleLeft - CapsulePad - left);
        Canvas.SetTop(CapsuleHost, capsuleTop - CapsulePad - top);
        Capsule.SetTail(_capsuleSide, _capsuleTailOffset);
        // 缩放原点放在尾巴根部：淡入时像从桌宠身边冒出来
        switch (_capsuleSide)
        {
            case PetCapsuleTail.Right:
                _capsuleScale.CenterX = CapsulePad + cardW - 2;
                _capsuleScale.CenterY = CapsulePad + _capsuleTailOffset;
                break;
            case PetCapsuleTail.Left:
                _capsuleScale.CenterX = CapsulePad + 2;
                _capsuleScale.CenterY = CapsulePad + _capsuleTailOffset;
                break;
            case PetCapsuleTail.Down:
                _capsuleScale.CenterX = CapsulePad + _capsuleTailOffset;
                _capsuleScale.CenterY = CapsulePad + ch - 2;
                break;
            default:
                _capsuleScale.CenterX = CapsulePad + _capsuleTailOffset;
                _capsuleScale.CenterY = CapsulePad + 2;
                break;
        }

        if (!bubbleRect.IsEmpty)
        {
            Canvas.SetLeft(Bubble, bubbleRect.Left - left);
            Canvas.SetTop(Bubble, bubbleRect.Top - top);
        }

    }

    // ---------------- 指针 ----------------

    private bool IsInPet(DependencyObject? source)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, HitShape))
            {
                return true;
            }

            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private bool IsPointerOver(FrameworkElement element)
    {
        if (!element.IsVisible)
        {
            return false;
        }

        if (!NativeMethods.GetCursorPos(out var raw))
        {
            return element.IsMouseOver;
        }

        var local = element.PointFromScreen(new Point(raw.X, raw.Y));
        return local.X >= 0 && local.Y >= 0 && local.X <= element.ActualWidth && local.Y <= element.ActualHeight;
    }

    // 用真实光标坐标：窗口自己会在拖动时移动，消息里的客户区坐标不可靠
    private Point CursorPosition(MouseEventArgs? e = null)
    {
        if (NativeMethods.GetCursorPos(out var raw)
            && PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            return target.TransformFromDevice.Transform(new Point(raw.X, raw.Y));
        }

        var local = e?.GetPosition(this) ?? new Point(Width / 2, Height / 2);
        return new Point(Left + local.X, Top + local.Y);
    }

    private void HitShape_MouseEnter(object sender, MouseEventArgs e)
    {
        var now = Environment.TickCount64;
        var cursor = CursorPosition(e);
        _hover = true;
        _pointerX = cursor.X;
        _lastMoveAt = now;
        _lastMoveX = cursor.X;
        _stillSince = now;
        ShowCapsule(now);
        Greet(now);
        Touch(now);
        UpdateTimerRate();
    }

    private void HitShape_MouseLeave(object sender, MouseEventArgs e)
    {
        var now = Environment.TickCount64;
        _hover = false;
        _tilt = 0;
        _eyeTargetX = 0;
        _eyeTargetY = 0;
        if (!_capsuleHover)
        {
            _capsuleHideAt = now + 240;
        }

        if (PluginFlyout.IsOpen)
        {
            _flyoutCloseAt = now + 180;
        }

        UpdateTimerRate();
    }

    private void CapsuleHost_MouseEnter(object sender, MouseEventArgs e)
    {
        _capsuleHover = true;
        _capsuleHideAt = 0;
        _flyoutCloseAt = 0;
        Touch(Environment.TickCount64);
    }

    private void CapsuleHost_MouseLeave(object sender, MouseEventArgs e)
    {
        var now = Environment.TickCount64;
        _capsuleHover = false;
        if (!_hover)
        {
            _capsuleHideAt = now + 240;
        }

        if (PluginFlyout.IsOpen)
        {
            _flyoutCloseAt = now + 180;
        }
    }

    private void Bubble_MouseEnter(object sender, MouseEventArgs e) => _bubbleHover = true;

    private void Bubble_MouseLeave(object sender, MouseEventArgs e) => _bubbleHover = false;

    private void PluginFlyout_MouseEnter(object sender, MouseEventArgs e) => _flyoutCloseAt = 0;

    private void PluginFlyout_MouseLeave(object sender, MouseEventArgs e) =>
        _flyoutCloseAt = Environment.TickCount64 + 180;

    private void Capsule_PluginMenuRequested(object? sender, EventArgs e)
    {
        if (_plugins.Count == 0)
        {
            return;
        }

        if (PluginFlyout.IsOpen)
        {
            PluginFlyout.IsOpen = false;
            return;
        }

        PluginFlyout.PlacementTarget = sender as UIElement ?? Capsule;
        PluginFlyout.Placement = _capsuleSide switch
        {
            PetCapsuleTail.Right => PlacementMode.Left,
            PetCapsuleTail.Left => PlacementMode.Right,
            PetCapsuleTail.Down => PlacementMode.Bottom,
            _ => PlacementMode.Top
        };
        PluginFlyout.IsOpen = true;
        Dispatcher.BeginInvoke(new Action(() => PluginBrowser.FocusSearch()), DispatcherPriority.Input);
    }

    // 停在桌宠身上时：眼睛看指针；识别快速划过和来回蹭（摸头）
    private void PointerMoved(long now, double x, double y)
    {
        var centerX = _petLeft + PetWidth / 2;
        var centerY = _petTop + PetCanvasTop + 60;
        _eyeTargetX = Math.Clamp((x - centerX) / 60, -1, 1) * 1.6;
        _eyeTargetY = Math.Clamp((y - centerY) / 60, -1, 1) * 1.3;
        _stillSince = now;
        _pointerX = x;
        _tilt = 0;

        // 快速划过：被带得往划过的方向歪一下。dt 很小且横向速度够快才算
        var since = now - _lastMoveAt;
        if (since > 0 && since < 160 && now > _sweepCool && _rubTimes.Count < 2)
        {
            var velocity = (x - _lastMoveX) / since;
            if (Math.Abs(velocity) > 0.9)
            {
                _rockFlash = new Flash("sweep", now, 600, velocity < 0 ? -1 : 1);
                _sweepCool = now + 1200;
            }
        }

        // 摸头：在角色上半部，1.5 秒内横向换向满 5 次
        _rubTimes.RemoveAll(time => now - time >= 1500);
        if (y < _petTop + PetCanvasTop + 120 * 0.62 && Math.Abs(x - _lastMoveX) >= 3)
        {
            var direction = x > _lastMoveX ? 1 : -1;
            if (direction != _rubDir)
            {
                _rubDir = direction;
                _rubTimes.Add(now);
            }

            if (_rubTimes.Count >= 5 && now > _rubCool)
            {
                _rubTimes.Clear();
                _rubCool = now + 6000;
                Petted(now);
            }
        }

        _lastMoveAt = now;
        _lastMoveX = x;
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        var cursor = CursorPosition(e);
        if (_dragPressed)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                DragTo(cursor);
            }

            return;
        }

        if (_hover)
        {
            PointerMoved(Environment.TickCount64, cursor.X, cursor.Y);
        }
    }

    // ---------------- 按下：单击打开主界面，按住拖动超过 12px 就是拖动 ----------------

    private void Window_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsInPet(e.OriginalSource as DependencyObject) && !IsPointerOver(HitShape))
        {
            return;
        }

        var now = Environment.TickCount64;
        _capsuleShown = false;
        _bubbleShown = false;
        _squashFlash = new Flash("poke", now, 420);
        _pokeUntil = now + 430;
        _dragPressed = true;
        _dragging = false;
        _dragStartCursor = CursorPosition(e);
        _dragStartLeft = _petLeft;
        _dragStartTop = _petTop;
        Touch(now);
        UpdateTimerRate();
    }

    private void DragTo(Point cursor)
    {
        var dx = cursor.X - _dragStartCursor.X;
        var dy = cursor.Y - _dragStartCursor.Y;
        if (!_dragging)
        {
            if (Math.Sqrt(dx * dx + dy * dy) < DragThreshold)
            {
                return;
            }

            var now = Environment.TickCount64;
            _dragging = true;
            HitShape.Cursor = Cursors.SizeAll;
            CaptureMouse();
            _capsuleShown = false;
            _bubbleShown = false;
            PluginFlyout.IsOpen = false;
            ExitBuoy();
            _greetFlash = null;
            _pokeUntil = 0;
            _squashFlash = null;
            _dragTiltTarget = 0;
            _eyeTargetX = 0;
            _eyeTargetY = 0;
            _dragLastX = cursor.X;
            _dragLastAt = now;
        }

        // 横向拖得越快，身体往运动方向倾得越多；停下后慢慢回正
        var dragNow = Environment.TickCount64;
        var elapsed = Math.Clamp(dragNow - _dragLastAt, 1, 120);
        var vx = (cursor.X - _dragLastX) / elapsed;
        _dragTiltTarget = Math.Clamp(_dragTiltTarget * 0.6 + (-vx * 9) * 0.4, -14, 14);
        _dragLastX = cursor.X;
        _dragLastAt = dragNow;

        _petLeft = _dragStartLeft + dx;
        _petTop = _dragStartTop + dy;
        ApplyBounds();
    }

    private void EndDrag()
    {
        if (_dragging)
        {
            _dragging = false;
            _dragTiltTarget = 0;
            HitShape.Cursor = Cursors.Hand;
            ReleaseMouseCapture();
        }
    }

    private void Window_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragPressed)
        {
            return;
        }

        var wasDragging = _dragging;
        var now = Environment.TickCount64;
        _dragPressed = false;
        EndDrag();
        UpdateTimerRate();
        if (!wasDragging)
        {
            // 单击：被戳得压扁一下，然后直接打开主界面，和点边条上的应用图标是同一个动作
            BoardRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        // 扑通落水，位置被记住
        _viewModel.SetPetPosition(_petLeft, _petTop);
        Splash(now);
    }

    private void Window_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this) || !_dragPressed)
        {
            return;
        }

        var wasDragging = _dragging;
        _dragPressed = false;
        EndDrag();
        UpdateTimerRate();
        if (wasDragging)
        {
            _viewModel.SetPetPosition(_petLeft, _petTop);
            Splash(Environment.TickCount64);
        }
    }

    private void Window_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!IsInPet(e.OriginalSource as DependencyObject) && !IsPointerOver(HitShape))
        {
            return;
        }

        OpenMenu();
        e.Handled = true;
    }

    // 右键菜单：只放现有动作撑得起的条目
    private void OpenMenu()
    {
        var menu = new ContextMenu
        {
            PlacementTarget = HitShape,
            Placement = PlacementMode.MousePoint,
            StaysOpen = false
        };
        menu.Items.Add(MakeMenuItem("添加任务", () => NewTaskRequested?.Invoke(this, EventArgs.Empty)));
        menu.Items.Add(MakeMenuItem("打开完整看板", () => BoardRequested?.Invoke(this, EventArgs.Empty)));
        if (_plugins.Count > 0)
        {
            // 插件子菜单与边条插件浮层同源
            var plugins = new MenuItem { Header = "插件" };
            foreach (var plugin in _plugins)
            {
                var id = plugin.Id;
                plugins.Items.Add(MakeMenuItem(plugin.Title, () => PluginRequested?.Invoke(id)));
            }

            menu.Items.Add(plugins);
        }

        menu.Items.Add(MakeMenuItem("切换为边条", () => FormSwitchRequested?.Invoke(this, EventArgs.Empty)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeMenuItem("退出小浮标", () => ExitRequested?.Invoke(this, EventArgs.Empty)));
        menu.Closed += (_, _) => PetStage.ContextMenu = null;
        PetStage.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private static MenuItem MakeMenuItem(string header, Action onClick)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => onClick();
        return item;
    }

    // ---------------- 任务卡拖到身上：盯住 ----------------

    private void SetDropTarget(bool on)
    {
        if (_dropTarget == on)
        {
            return;
        }

        _dropTarget = on;
        DropHint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Character.Effect = on ? DropGlow : null;
        if (on)
        {
            _capsuleShown = false;
            _bubbleShown = false;
        }

        ApplyBounds();
        UpdateTimerRate();
    }

    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(TaskCardViewModel)))
        {
            return;
        }

        e.Effects = DragDropEffects.Link;
        e.Handled = true;
        SetDropTarget(true);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(TaskCardViewModel)))
        {
            return;
        }

        e.Effects = DragDropEffects.Link;
        e.Handled = true;
        SetDropTarget(true);
    }

    private void Window_DragLeave(object sender, DragEventArgs e) => SetDropTarget(false);

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(TaskCardViewModel)))
        {
            return;
        }

        SetDropTarget(false);
        if (e.Data.GetData(typeof(TaskCardViewModel)) is TaskCardViewModel task)
        {
            // 不改任务的任何字段，只是记住要盯着它
            _viewModel.SetFocusTask(task.Id);
            Celebrate(Environment.TickCount64, 1500);
        }

        e.Handled = true;
    }

    // ---------------- 全屏避让 ----------------

    // 前台窗口正好铺满它所在的显示器 = 全屏应用（视频播放器、游戏）。自己的窗口和桌面不算
    private bool IsFullscreenAppForeground()
    {
        if (_handle == IntPtr.Zero)
        {
            return false;
        }

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == _handle)
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(foreground, out var processId);
        if (processId == (uint)Environment.ProcessId)
        {
            return false;
        }

        var className = new StringBuilder(64);
        NativeMethods.GetClassName(foreground, className, className.Capacity);
        if (className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd")
        {
            return false;
        }

        var monitor = NativeMethods.MonitorFromWindow(foreground, NativeMethods.MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero
            || monitor != NativeMethods.MonitorFromWindow(_handle, NativeMethods.MonitorDefaultToNearest))
        {
            return false;
        }

        var info = new NativeMethods.MonitorInfo { Size = Marshal.SizeOf<NativeMethods.MonitorInfo>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info)
            || !NativeMethods.GetWindowRect(foreground, out var rect))
        {
            return false;
        }

        return Near(rect.Left, info.Monitor.Left)
               && Near(rect.Top, info.Monitor.Top)
               && Near(rect.Right, info.Monitor.Right)
               && Near(rect.Bottom, info.Monitor.Bottom);
    }

    private static bool Near(int a, int b) => Math.Abs(a - b) <= 2;
}
