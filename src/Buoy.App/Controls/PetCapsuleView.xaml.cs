using System;
using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.App.Windows;

namespace Buoy.App.Controls;

/// <summary>气泡胶囊尾巴的朝向：指向桌宠所在的方向。</summary>
public enum PetCapsuleTail
{
    Right,
    Left,
    Down,
    Up,
}

/// <summary>
/// 桌宠专属的卡通气泡胶囊：没有品牌 Logo 和图钉，指标 2×2，尾巴指着桌宠的脸。
/// 边条折叠态仍用 BarCapsuleView，两者互不影响。
/// </summary>
public partial class PetCapsuleView : UserControl
{
    public const double CardWidth = 92;
    public const double Pad = 20;
    public const double TailEdge = 38;

    private const double TailLen = 16;
    private const double TailHalf = 10;
    private const double TailLineHalf = 9.2;

    private static readonly Brush TailFillBrush = Brushes.White;
    private static readonly Brush TailLineBrush = UiPalette.Get("#8AB6FF");

    private readonly Path _tailFill;
    private readonly Path _tailLine;
    private readonly Rectangle _tailMask;
    private PetCapsuleTail _tailSide = PetCapsuleTail.Right;
    private double _tailOffset = 60;
    private double _cardHeight = 222;
    private string? _focusId;
    private INotifyCollectionChanged? _stagesNotify;

    public PetCapsuleView()
    {
        InitializeComponent();
        _tailFill = new Path { Fill = TailFillBrush };
        _tailLine = new Path
        {
            Stroke = TailLineBrush,
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        _tailMask = new Rectangle { Fill = TailFillBrush };
        TailLayer.Children.Add(_tailFill);
        TailLayer.Children.Add(_tailLine);
        TailLayer.Children.Add(_tailMask);
        UpdateSections();
    }

    public event Action<BoardPreset>? BoardPresetRequested;
    public event EventHandler? NewTaskRequested;

    /// <summary>点了「盯住」小横条，打开这个任务的详情。</summary>
    public event Action<string>? TaskOpenRequested;

    /// <summary>点了插件按钮；sender 是按钮本身，宿主拿它给插件浮层定位。</summary>
    public event EventHandler? PluginMenuRequested;

    public event Action<long>? StageUnpinRequested;

    public IEnumerable? Stages
    {
        get => StageList.ItemsSource;
        set
        {
            if (_stagesNotify is not null)
            {
                _stagesNotify.CollectionChanged -= Stages_CollectionChanged;
            }

            StageList.ItemsSource = value;
            _stagesNotify = value as INotifyCollectionChanged;
            if (_stagesNotify is not null)
            {
                _stagesNotify.CollectionChanged += Stages_CollectionChanged;
            }

            UpdateSections();
        }
    }

    public void SetState(int total, int open, int overdue, int urgent)
    {
        CountText.Text = total.ToString();
        OpenText.Text = open.ToString();
        OverdueText.Text = overdue.ToString();
        UrgentText.Text = urgent.ToString();
        OverdueStat.Visibility = overdue > 0 ? Visibility.Visible : Visibility.Collapsed;
        UrgentStat.Visibility = urgent > 0 ? Visibility.Visible : Visibility.Collapsed;
        var twoRows = overdue > 0 || urgent > 0;
        MetricSpacer.Height = new GridLength(twoRows ? 4 : 0);
        MetricRow2.Height = new GridLength(twoRows ? 34 : 0);
    }

    public void ShowPlugins(bool show) =>
        PluginButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>盯住了任务就多一块小横条（色条用任务卡颜色）；传 null 收起。</summary>
    public void SetFocus(PetFocusInfo? focus)
    {
        if (focus is null)
        {
            _focusId = null;
            FocusTile.Visibility = Visibility.Collapsed;
            UpdateSections();
            return;
        }

        _focusId = focus.Id;
        FocusTile.DataContext = new CapsuleTileInfo("盯住", focus.ProgressText, focus.CardColor ?? "#2F6FEB");
        FocusTile.ToolTip = $"盯住：{focus.Title} · {focus.ProgressText}";
        FocusTile.Visibility = Visibility.Visible;
        UpdateSections();
    }

    /// <summary>摆尾巴：side 是尾巴指向桌宠的方向，offset 是尾巴中线距卡片上/左边缘的距离。</summary>
    public void SetTail(PetCapsuleTail side, double offset)
    {
        _tailSide = side;
        _tailOffset = offset;
        UpdateTail();
    }

    /// <summary>
    /// 卡片（含边框）的期望高度，整体不超过 <paramref name="maxHeight"/>：泳道太多时收起泳道区来凑。
    /// 宿主每次改完内容后调一次，再按返回值安排窗口。
    /// </summary>
    public double MeasureHeight(double maxHeight)
    {
        StageScroller.MaxHeight = double.PositiveInfinity;
        Card.InvalidateMeasure();
        Card.Measure(new Size(CardWidth + 2 * Pad, double.PositiveInfinity));
        // DesiredSize 含 Card 的 Margin（左上各留 Pad），这里只要卡片本身的高度
        var desired = Card.DesiredSize.Height - Card.Margin.Top - Card.Margin.Bottom;
        if (desired > maxHeight && desired > 0)
        {
            var margin = StageScroller.Margin.Top + StageScroller.Margin.Bottom
                         + StageGroup.Margin.Top + StageGroup.Margin.Bottom;
            var available = StageScroller.DesiredSize.Height - (desired - maxHeight) - margin;
            StageScroller.MaxHeight = Math.Max(0, available);
            Card.InvalidateMeasure();
            Card.Measure(new Size(CardWidth + 2 * Pad, double.PositiveInfinity));
            desired = Card.DesiredSize.Height - Card.Margin.Top - Card.Margin.Bottom;
        }

        _cardHeight = Math.Max(1, Math.Ceiling(desired));
        Root.Height = _cardHeight + 2 * Pad;
        UpdateTail();
        return _cardHeight;
    }

    private void Stages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateSections();

    private void UpdateSections()
    {
        var hasStages = StageList.Items.Count > 0;
        StageGroup.Visibility = hasStages || _focusId is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateTail()
    {
        var h = Math.Max(1, _cardHeight);
        var span = _tailSide is PetCapsuleTail.Down or PetCapsuleTail.Up ? CardWidth : h;
        var t = Math.Clamp(_tailOffset, TailEdge, Math.Max(TailEdge, span - TailEdge));
        var l = Pad;
        var tp = Pad;
        var r = Pad + CardWidth;
        var b = Pad + h;
        Point a, tip, c, la, lt, lc;
        switch (_tailSide)
        {
            case PetCapsuleTail.Right:
            {
                var cy = tp + t;
                a = new Point(r - 1, cy - TailHalf);
                tip = new Point(r + TailLen, cy);
                c = new Point(r - 1, cy + TailHalf);
                la = new Point(r - 1, cy - TailLineHalf);
                lt = new Point(r + TailLen - 0.8, cy);
                lc = new Point(r - 1, cy + TailLineHalf);
                Canvas.SetLeft(_tailMask, r - 5);
                Canvas.SetTop(_tailMask, cy - 8.6);
                _tailMask.Width = 5.6;
                _tailMask.Height = 17.2;
                break;
            }

            case PetCapsuleTail.Left:
            {
                var cy = tp + t;
                a = new Point(l + 1, cy - TailHalf);
                tip = new Point(l - TailLen, cy);
                c = new Point(l + 1, cy + TailHalf);
                la = new Point(l + 1, cy - TailLineHalf);
                lt = new Point(l - TailLen + 0.8, cy);
                lc = new Point(l + 1, cy + TailLineHalf);
                Canvas.SetLeft(_tailMask, l - 0.6);
                Canvas.SetTop(_tailMask, cy - 8.6);
                _tailMask.Width = 5.6;
                _tailMask.Height = 17.2;
                break;
            }

            case PetCapsuleTail.Down:
            {
                var cx = l + t;
                a = new Point(cx - TailHalf, b - 1);
                tip = new Point(cx, b + TailLen);
                c = new Point(cx + TailHalf, b - 1);
                la = new Point(cx - TailLineHalf, b - 1);
                lt = new Point(cx, b + TailLen - 0.8);
                lc = new Point(cx + TailLineHalf, b - 1);
                Canvas.SetLeft(_tailMask, cx - 8.6);
                Canvas.SetTop(_tailMask, b - 5);
                _tailMask.Width = 17.2;
                _tailMask.Height = 5.6;
                break;
            }

            default:
            {
                var cx = l + t;
                a = new Point(cx - TailHalf, tp + 1);
                tip = new Point(cx, tp - TailLen);
                c = new Point(cx + TailHalf, tp + 1);
                la = new Point(cx - TailLineHalf, tp + 1);
                lt = new Point(cx, tp - TailLen + 0.8);
                lc = new Point(cx + TailLineHalf, tp + 1);
                Canvas.SetLeft(_tailMask, cx - 8.6);
                Canvas.SetTop(_tailMask, tp - 0.6);
                _tailMask.Width = 17.2;
                _tailMask.Height = 5.6;
                break;
            }
        }

        _tailFill.Data = MakeShape(true, a, tip, c);
        _tailLine.Data = MakeShape(false, la, lt, lc);
    }

    private static StreamGeometry MakeShape(bool filled, params Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(points[0], filled, filled);
            for (var i = 1; i < points.Length; i++)
            {
                ctx.LineTo(points[i], true, true);
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private void AllStat_Click(object sender, RoutedEventArgs e) =>
        RequestBoardPreset(new BoardPreset(BoardPresetKind.All));

    private void OpenStat_Click(object sender, RoutedEventArgs e) =>
        RequestBoardPreset(new BoardPreset(BoardPresetKind.Open));

    private void OverdueStat_Click(object sender, RoutedEventArgs e) =>
        RequestBoardPreset(new BoardPreset(BoardPresetKind.Overdue));

    private void UrgentStat_Click(object sender, RoutedEventArgs e) =>
        RequestBoardPreset(new BoardPreset(BoardPresetKind.Urgent));

    private void Stage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BarStageViewModel stage })
        {
            return;
        }

        RequestBoardPreset(new BoardPreset(BoardPresetKind.Stage, stage.Id));
    }

    private void RequestBoardPreset(BoardPreset preset) => BoardPresetRequested?.Invoke(preset);

    private void UnpinStage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BarStageViewModel stage })
        {
            return;
        }

        StageUnpinRequested?.Invoke(stage.Id);
    }

    private void FocusTile_Click(object sender, RoutedEventArgs e)
    {
        if (_focusId is not null)
        {
            TaskOpenRequested?.Invoke(_focusId);
        }
    }

    private void PluginButton_Click(object sender, RoutedEventArgs e) =>
        PluginMenuRequested?.Invoke(PluginButton, EventArgs.Empty);

    private void AddButton_Click(object sender, RoutedEventArgs e) => NewTaskRequested?.Invoke(this, EventArgs.Empty);
}
