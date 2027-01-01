using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Buoy.App.Controls;
using Buoy.App.Platform;
using Buoy.App.Plugins;
using Buoy.App.ViewModels;

namespace Buoy.App.Windows;

public partial class EdgeBarWindow : Window, IResidentHost
{
    private const double BarThickness = 58;
    private const double BarRadius = 20;
    private const double ExpandedWidth = 434;
    private const double HorizontalExpandedMinWidth = 520;
    private const double VerticalHeight = 620;
    private const double ExpandedHeight = 668;
    private const double SnapDistance = 48;
    private const double PillMinLength = 168;
    // 按钮上的按下要容忍手抖：系统默认 4px 很容易把“点击”误判成“拖动边条”
    private const double ButtonDragThreshold = 12;

    private readonly BoardViewModel _viewModel;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly DispatcherTimer _hoverCloseTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private IReadOnlyList<PluginBarItem> _plugins = [];
    private DateTime _lastInside = DateTime.UtcNow;
    private bool _shown;
    private bool _expanded;
    private bool _horizontal;
    private bool _floating;
    private string _edge = "right";
    private double _floatLeft;
    private double _floatTop;
    private double _pillLength = 220;
    private double _horizontalLength = HorizontalExpandedMinWidth;
    private bool _pillUpdateQueued;

    private bool _dragPressed;
    private bool _dragging;
    private bool _dragFromButton;
    private Point _dragStartCursor;
    private double _dragStartLeft;
    private double _dragStartTop;

    public EdgeBarWindow(BoardViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        VerticalPanel.DataContext = viewModel;
        HorizontalPanel.DataContext = viewModel;
        HBarStages.ItemsSource = viewModel.BarStages;
        VCapsule.Stages = viewModel.BarStages;
        VCapsule.BoardRequested += (_, _) => OpenBoardFromBar();
        VCapsule.BoardPresetRequested += RequestBoardPreset;
        VCapsule.NewTaskRequested += (_, _) => OpenNewTaskFromBar();
        VCapsule.PluginMenuRequested += Capsule_PluginMenuRequested;
        VCapsule.PinChanged += SetBarPinned;
        VCapsule.StageUnpinRequested += id => _viewModel.UnpinBarStage(id);
        viewModel.BarStages.CollectionChanged += OnBarStagesChanged;
        SyncBarPins();
        foreach (var panel in new[] { VerticalPanel, HorizontalPanel })
        {
            panel.BoardRequested += (_, _) =>
            {
                Collapse();
                BoardRequested?.Invoke(this, EventArgs.Empty);
            };
            panel.CollapseRequested += (_, _) => Collapse();
            panel.TaskOpenRequested += id =>
            {
                Collapse();
                TaskOpenRequested?.Invoke(id);
            };
            panel.ProgressSetRequested += (id, value) => _viewModel.SetProgress(id, value);
            panel.CompleteRequested += id => _viewModel.CompleteTask(id);
            panel.AddRequested += (title, priority) => _viewModel.AddTask(title, priority);
        }

        _timer.Tick += OnTimerTick;
        _hoverCloseTimer.Tick += OnHoverCloseTick;
        PluginBrowser.Attach(viewModel);
        PluginBrowser.OpenRequested += id =>
        {
            PluginFlyout.IsOpen = false;
            Collapse();
            PluginRequested?.Invoke(id);
        };
        PluginBrowser.ManageRequested += (_, _) =>
        {
            PluginFlyout.IsOpen = false;
            Collapse();
            ManagePluginsRequested?.Invoke(this, EventArgs.Empty);
        };
        Loaded += OnLoaded;
        ApplyLayout();
        UpdatePillLength();
        ShowBar();
    }

    public event EventHandler? BoardRequested;
    public event Action<BoardPreset>? BoardPresetRequested;
    public event EventHandler? ManagePluginsRequested;
    public event EventHandler? NewTaskRequested;
    public event Action<string>? TaskOpenRequested;
    public event Action<BarPlacement>? PlacementChanged;
    public event Action<string>? PluginRequested;

    public bool KeepVisible { get; set; }

    private bool IsPinned => _viewModel.PanelPinned;

    private void BarPin_Click(object sender, RoutedEventArgs e) =>
        SetBarPinned(sender is ToggleButton { IsChecked: true });

    private void SetBarPinned(bool pinned)
    {
        _viewModel.BarPinned = pinned;
        SyncBarPins();
        if (_viewModel.BarPinned)
        {
            ShowBar();
        }
    }

    private void SyncBarPins()
    {
        var pinned = _viewModel.BarPinned;
        var tip = pinned ? "取消固定" : "固定面板";
        VCapsule.SetPinned(pinned, tip);
        HBarPin.IsChecked = pinned;
        HBarPin.ToolTip = tip;
    }

    private EdgePanelView ActivePanel => _horizontal ? HorizontalPanel : VerticalPanel;

    private double PillLength => _pillLength;

    private double HorizontalLength => _horizontalLength;

    public void SetPlacement(string? edge, bool floating, double left, double top, bool horizontal)
    {
        var work = SystemParameters.WorkArea;
        if (floating)
        {
            _floating = true;
            _horizontal = horizontal;
            _edge = horizontal
                ? (edge == "bottom" ? "bottom" : "top")
                : (edge == "left" ? "left" : "right");
            _floatLeft = double.IsNaN(left)
                ? work.Left + Math.Max(0, (work.Width - BarThickness) / 2)
                : left;
            _floatTop = double.IsNaN(top)
                ? work.Top + Math.Max(0, (work.Height - PillLength) / 2)
                : top;
            _expanded = false;
            HideFlyouts();
            SetNoActivate(true);
            ResetHoverState();
            ApplyLayout();
            ApplyBounds();

            return;
        }

        ApplyDock(NormalizeEdge(edge), force: _floating);
    }

    private void ApplyDock(string edge, bool force)
    {
        _floating = false;
        if (edge == _edge && !force)
        {
            ApplyBounds();
            return;
        }

        _edge = edge;
        _horizontal = edge is "top" or "bottom";
        _expanded = false;
        HideFlyouts();
        SetNoActivate(true);
        ResetHoverState();
        ApplyLayout();
        ApplyBounds();

    }

    public void SetState(int total, int open, int overdue, int urgent)
    {
        VCapsule.SetState(total, open, overdue, urgent);
        HCountText.Text = total.ToString();
        HOpenText.Text = open.ToString();
        HOverdueText.Text = overdue.ToString();
        HUrgentText.Text = urgent.ToString();

        var hasOverdue = overdue > 0;
        var hasUrgent = urgent > 0;
        HOverdueGroup.Visibility = hasOverdue ? Visibility.Visible : Visibility.Collapsed;
        HUrgentGroup.Visibility = hasUrgent ? Visibility.Visible : Visibility.Collapsed;

        SchedulePillLengthUpdate();
    }

    public void ShowBar()
    {
        _shown = true;
        if (_expanded)
        {
            _expanded = false;
            HideFlyouts();
            SetNoActivate(true);
            ResetHoverState();
        }

        EnsureTopMost();
        ApplyBounds();
        _lastInside = DateTime.UtcNow;
    }

    public void HideBar()
    {
        _expanded = false;
        HideFlyouts();
        SetNoActivate(true);
        ResetHoverState();
        _shown = false;
        ApplyBounds();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLong(
            handle,
            NativeMethods.GwlExStyle,
            style | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate);

        // 边条优先于普通窗口，鼠标靠近时始终浮在最上面
        EnsureTopMost();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _lastInside = DateTime.UtcNow;
        UpdatePillLength();
        EnsureTopMost();

        _timer.Start();
    }

    // 换成桌宠形态后这个窗口会被关掉：别让看板 VM 一直攥着它
    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _hoverCloseTimer.Stop();
        _viewModel.BarStages.CollectionChanged -= OnBarStagesChanged;
        base.OnClosed(e);
    }

    private void OnBarStagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateStageViews();
        SchedulePillLengthUpdate();
    }

    private void UpdateStageViews()
    {
        HBarStageScroller.Visibility = _viewModel.BarStages.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SchedulePillLengthUpdate()
    {
        if (_pillUpdateQueued)
        {
            return;
        }

        _pillUpdateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _pillUpdateQueued = false;
            UpdatePillLength();
        }));
    }

    private void UpdatePillLength()
    {
        var work = SystemParameters.WorkArea;
        var vertical = MeasureVerticalLength(work);
        var horizontal = MeasureHorizontalLength(work);
        HorizontalBar.Width = horizontal;
        if (Math.Abs(vertical - _pillLength) < 0.5 && Math.Abs(horizontal - _horizontalLength) < 0.5)
        {
            return;
        }

        _pillLength = vertical;
        _horizontalLength = horizontal;
        if (!_expanded || _horizontal)
        {
            ApplyBounds();
        }
    }

    private double MeasureVerticalLength(Rect work)
    {
        var max = Math.Max(PillMinLength, work.Height - 24);
        var desired = VCapsule.MeasureHeight(max);
        if (double.IsNaN(desired) || desired <= 0)
        {
            desired = PillMinLength;
        }

        return Math.Clamp(Math.Ceiling(desired), PillMinLength, max);
    }

    private double MeasureHorizontalLength(Rect work)
    {
        var max = Math.Max(PillMinLength, work.Width - 24);
        HBarStageScroller.MaxWidth = double.PositiveInfinity;
        HorizontalBar.Width = double.NaN;
        HorizontalBar.InvalidateMeasure();
        HorizontalBar.Measure(new Size(double.PositiveInfinity, BarThickness));
        var desired = HorizontalBar.DesiredSize.Width;
        if (double.IsNaN(desired) || desired <= 0)
        {
            desired = PillMinLength;
        }

        if (desired > max)
        {
            var margin = HBarStageScroller.Margin.Left + HBarStageScroller.Margin.Right;
            var available = HBarStageScroller.DesiredSize.Width - (desired - max) - margin;
            HBarStageScroller.MaxWidth = Math.Max(0, available);
            HorizontalBar.InvalidateMeasure();
            HorizontalBar.Measure(new Size(double.PositiveInfinity, BarThickness));
            desired = HorizontalBar.DesiredSize.Width;
        }

        return Math.Clamp(Math.Ceiling(desired), PillMinLength, max);
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        _hoverCloseTimer.Stop();
        if (!_shown)
        {
            ShowBar();
        }
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        _lastInside = DateTime.UtcNow;
        if (PluginFlyout.IsOpen && !_dragPressed)
        {
            // 插件浮层离开边条即收起（留一点容错给指针跨过间隙）
            _hoverCloseTimer.Stop();
            _hoverCloseTimer.Start();
        }
    }

    private void PluginFlyout_MouseEnter(object sender, MouseEventArgs e) => _hoverCloseTimer.Stop();

    private void PluginFlyout_MouseLeave(object sender, MouseEventArgs e)
    {
        if (PluginFlyout.IsOpen && !_dragPressed)
        {
            _hoverCloseTimer.Stop();
            _hoverCloseTimer.Start();
        }
    }

    private void Expand()
    {
        ResetHoverState();
        if (_expanded)
        {
            return;
        }

        _expanded = true;
        ApplyLayout();
        VerticalFlyout.Visibility = _horizontal ? Visibility.Collapsed : Visibility.Visible;
        HorizontalFlyout.Visibility = _horizontal ? Visibility.Visible : Visibility.Collapsed;
        ToolTip = null;
        SetNoActivate(false);
        ApplyBounds();
        Activate();
        EnsureTopMost();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ActivePanel.FocusInput()));
    }

    private void Collapse()
    {
        ResetHoverState();
        PluginFlyout.IsOpen = false;
        if (!_expanded)
        {
            return;
        }

        _expanded = false;
        HideFlyouts();
        SetNoActivate(true);
        ApplyBounds();
    }

    private void HideFlyouts()
    {
        PluginFlyout.IsOpen = false;
        VerticalFlyout.Visibility = Visibility.Collapsed;
        HorizontalFlyout.Visibility = Visibility.Collapsed;
    }

    private void AllStat_Click(object sender, RoutedEventArgs e) =>
        RequestBoardPreset(new BoardPreset(BoardPresetKind.All));

    private void OpenStat_Click(object sender, RoutedEventArgs e) =>
        RequestBoardPreset(new BoardPreset(BoardPresetKind.Open));

    private void OverdueStat_Click(object sender, RoutedEventArgs e) =>
        RequestBoardPreset(new BoardPreset(BoardPresetKind.Overdue));

    private void UrgentStat_Click(object sender, RoutedEventArgs e) =>
        RequestBoardPreset(new BoardPreset(BoardPresetKind.Urgent));

    private void BarStage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BarStageViewModel stage })
        {
            return;
        }

        RequestBoardPreset(new BoardPreset(BoardPresetKind.Stage, stage.Id));
    }

    private void RequestBoardPreset(BoardPreset preset)
    {
        Collapse();
        BoardPresetRequested?.Invoke(preset);
    }

    private void OnHoverCloseTick(object? sender, EventArgs e)
    {
        _hoverCloseTimer.Stop();
        if (_dragPressed || IsPointerOnHoverSurface())
        {
            return;
        }

        if (PluginFlyout.IsOpen)
        {
            PluginFlyout.IsOpen = false;
        }
    }

    private bool IsPointerOnHoverSurface() =>
        IsPointerOverBar() || IsPointerOverPluginFlyout();

    // 用真实光标坐标判断，避免 Popup 鼠标捕获导致 IsMouseOver 失真
    private bool IsPointerOverBar()
    {
        if (!_shown)
        {
            return false;
        }

        if (!NativeMethods.GetCursorPos(out var raw))
        {
            return IsMouseOver;
        }

        var local = PointFromScreen(new Point(raw.X, raw.Y));
        return local.X >= 0 && local.Y >= 0 && local.X <= ActualWidth && local.Y <= ActualHeight;
    }

    private bool IsPointerOverPluginFlyout()
    {
        if (!PluginFlyout.IsOpen || !PluginFlyoutCard.IsVisible)
        {
            return false;
        }

        if (!NativeMethods.GetCursorPos(out var raw))
        {
            return PluginFlyoutCard.IsMouseOver;
        }

        var local = PluginFlyoutCard.PointFromScreen(new Point(raw.X, raw.Y));
        return local.X >= 0 && local.Y >= 0
               && local.X <= PluginFlyoutCard.ActualWidth
               && local.Y <= PluginFlyoutCard.ActualHeight;
    }

    private void ResetHoverState()
    {
        _hoverCloseTimer.Stop();
    }

    private void UnpinBarStage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BarStageViewModel stage })
        {
            return;
        }

        _viewModel.UnpinBarStage(stage.Id);
    }

    private void Bar_DragOver(object sender, DragEventArgs e)
    {
        var accepts = e.Data.GetDataPresent(typeof(StageHeaderViewModel));
        e.Effects = accepts ? DragDropEffects.Move : DragDropEffects.None;
        if (accepts)
        {
            if (ReferenceEquals(sender, VerticalBar))
            {
                VCapsule.ShowDropOverlay(true);
            }
            else
            {
                HorizontalDropOverlay.Visibility = Visibility.Visible;
            }
        }

        e.Handled = true;
    }

    private void Bar_DragLeave(object sender, DragEventArgs e) => HideDropOverlays();

    private void Bar_Drop(object sender, DragEventArgs e)
    {
        HideDropOverlays();
        if (e.Data.GetData(typeof(StageHeaderViewModel)) is StageHeaderViewModel stage)
        {
            _viewModel.PinBarStage(stage.Id);
        }

        e.Handled = true;
    }

    private void HideDropOverlays()
    {
        VCapsule.ShowDropOverlay(false);
        HorizontalDropOverlay.Visibility = Visibility.Collapsed;
    }

    private void AddButton_Click(object sender, RoutedEventArgs e) => OpenNewTaskFromBar();

    // ＋ 按钮 = 直接打开空白新建任务窗口；原边条面板改由双击边条空白处展开
    private void OpenNewTaskFromBar()
    {
        Collapse();
        NewTaskRequested?.Invoke(this, EventArgs.Empty);
    }

    // 直接打开主界面（看板），不用先点统计胶囊再进“打开完整看板”
    private void BoardButton_Click(object sender, RoutedEventArgs e) => OpenBoardFromBar();

    private void OpenBoardFromBar()
    {
        Collapse();
        BoardRequested?.Invoke(this, EventArgs.Empty);
    }

    public void SetPlugins(IReadOnlyList<PluginBarItem> plugins)
    {
        _plugins = plugins;
        VCapsule.ShowPlugins(plugins.Count > 0);
        var visibility = plugins.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HPluginGroup.Visibility = visibility;
        SchedulePillLengthUpdate();
    }

    private void PluginMenuButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TogglePluginFlyout(sender as FrameworkElement);
    }

    private void Capsule_PluginMenuRequested(object? sender, EventArgs e) =>
        TogglePluginFlyout(sender as FrameworkElement);

    private void TogglePluginFlyout(FrameworkElement? anchor)
    {
        if (_plugins.Count == 0 || anchor is null)
        {
            return;
        }

        if (PluginFlyout.IsOpen)
        {
            PluginFlyout.IsOpen = false;
            return;
        }

        _hoverCloseTimer.Stop();
        PluginFlyout.PlacementTarget = anchor;
        PluginFlyout.Placement = PluginFlyoutPlacement();
        PluginFlyout.IsOpen = true;
        Dispatcher.BeginInvoke(new Action(() => PluginBrowser.FocusSearch()), DispatcherPriority.Input);
    }

    private PlacementMode PluginFlyoutPlacement() =>
        _horizontal ? (IsBottomEdge ? PlacementMode.Top : PlacementMode.Bottom)
            : (IsLeftEdge ? PlacementMode.Right : PlacementMode.Left);

    private bool IsBottomEdge => _horizontal
        && (_floating
            ? HorizontalFloatingStyle(SystemParameters.WorkArea, _floatTop) == "bottom"
            : _edge == "bottom");

    private bool IsLeftEdge => !_horizontal
        && (_floating
            ? VerticalFloatingStyle(SystemParameters.WorkArea, _floatLeft) == "left"
            : _edge == "left");

    private void SetNoActivate(bool noActivate)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        style = noActivate
            ? style | NativeMethods.WsExNoActivate
            : style & ~NativeMethods.WsExNoActivate;
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, style);
    }

    // 边条属于最高优先级：每次显隐都重新声明置顶，防止被其他工具或脚本改乱
    private void EnsureTopMost()
    {
        var handle = new WindowInteropHelper(this).Handle;
        NativeMethods.SetTopMost(handle, true);
    }

    // 全屏应用（尤其是自身置顶或反复置顶的）可能把边条压在下面，
    // 此时鼠标落在边条区域也收不到 MouseEnter，需要按光标命中判断并重新置顶
    private bool IsCoveredByForegroundWindow()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !NativeMethods.GetCursorPos(out var raw))
        {
            return false;
        }

        var hit = NativeMethods.WindowFromPoint(raw);
        if (hit == IntPtr.Zero)
        {
            return false;
        }

        var root = NativeMethods.GetAncestor(hit, NativeMethods.GaRoot);
        if (root == IntPtr.Zero)
        {
            root = hit;
        }

        return root != handle && root == NativeMethods.GetForegroundWindow();
    }

    private void ApplyLayout()
    {
        var work = SystemParameters.WorkArea;
        var style = _floating
            ? (_horizontal ? HorizontalFloatingStyle(work, _floatTop) : VerticalFloatingStyle(work, _floatLeft))
            : _edge;
        var left = style == "left";
        var bottom = style == "bottom";
        VerticalLayout.Visibility = _horizontal ? Visibility.Collapsed : Visibility.Visible;
        HorizontalLayout.Visibility = _horizontal ? Visibility.Visible : Visibility.Collapsed;

        if (!_horizontal)
        {
            VColLeft.Width = left ? new GridLength(BarThickness) : new GridLength(1, GridUnitType.Star);
            VColRight.Width = left ? new GridLength(1, GridUnitType.Star) : new GridLength(BarThickness);
            Grid.SetColumn(VerticalBar, left ? 0 : 1);
            Grid.SetColumn(VerticalFlyout, left ? 1 : 0);
            VerticalFlyout.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            VerticalFlyout.Margin = left ? new Thickness(8, 0, 0, 0) : new Thickness(0, 0, 8, 0);
            VerticalBar.CornerRadius = _floating
                ? new CornerRadius(BarRadius)
                : left
                    ? new CornerRadius(0, BarRadius, BarRadius, 0)
                    : new CornerRadius(BarRadius, 0, 0, BarRadius);

            return;
        }

        HRowTop.Height = bottom ? new GridLength(1, GridUnitType.Star) : new GridLength(BarThickness);
        HRowBottom.Height = bottom ? new GridLength(BarThickness) : new GridLength(1, GridUnitType.Star);
        Grid.SetRow(HorizontalBar, bottom ? 1 : 0);
        Grid.SetRow(HorizontalFlyout, bottom ? 0 : 1);
        HorizontalFlyout.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        HorizontalFlyout.Margin = bottom ? new Thickness(0, 0, 0, 8) : new Thickness(0, 8, 0, 0);
        HorizontalBar.CornerRadius = _floating
            ? new CornerRadius(BarRadius)
            : bottom
                ? new CornerRadius(BarRadius, BarRadius, 0, 0)
                : new CornerRadius(0, 0, BarRadius, BarRadius);

    }

    private void ApplyBounds()
    {
        var work = SystemParameters.WorkArea;

        if (_horizontal)
        {
            var barLength = HorizontalLength;
            var windowWidth = _expanded ? Math.Max(barLength, HorizontalExpandedMinWidth) : barLength;
            var barInset = (windowWidth - barLength) / 2;
            HorizontalBar.Width = barLength;
            Width = windowWidth;
            Height = _expanded ? ExpandedHeight : BarThickness;

            if (_floating)
            {
                var pillTop = ClampAlong(_floatTop, work.Top, work.Bottom - BarThickness);
                var pillLeft = ClampAlong(_floatLeft, work.Left, work.Right - barLength);
                if (!_expanded)
                {
                    Left = pillLeft;
                    Top = pillTop;
                    return;
                }

                Left = ClampAlong(pillLeft - barInset, work.Left, work.Right - windowWidth);
                Top = HorizontalFloatingStyle(work, pillTop) == "bottom"
                    ? ClampAlong(pillTop - (ExpandedHeight - BarThickness), work.Top, work.Bottom - Height)
                    : ClampAlong(pillTop, work.Top, work.Bottom - Height);
                return;
            }

            var dockLeft = ClampAlong(ResolveOffset(work), work.Left, work.Right - barLength);
            Left = ClampAlong(dockLeft - barInset, work.Left, work.Right - windowWidth);
            Top = _edge == "bottom"
                ? (_shown ? work.Bottom - Height : work.Bottom - 12)
                : (_shown ? work.Top : work.Top - Height + 12);
            return;
        }

        var pillLength = PillLength;
        var expandedHeight = Math.Max(VerticalHeight, pillLength);
        Width = _expanded ? ExpandedWidth : BarThickness;
        Height = _expanded ? expandedHeight : pillLength;

        if (_floating)
        {
            var pillTop = ClampAlong(_floatTop, work.Top, work.Bottom - pillLength);
            var pillLeft = ClampAlong(_floatLeft, work.Left, work.Right - BarThickness);
            if (!_expanded)
            {
                Top = pillTop;
                Left = pillLeft;
                VerticalBar.Margin = new Thickness(0);
                return;
            }

            var style = VerticalFloatingStyle(work, pillLeft);
            Left = style == "left"
                ? ClampAlong(pillLeft, work.Left, work.Right - Width)
                : ClampAlong(pillLeft - (ExpandedWidth - BarThickness), work.Left, work.Right - Width);
            var windowTop = ClampAlong(pillTop - (expandedHeight - pillLength) / 2, work.Top, work.Bottom - expandedHeight);
            Top = windowTop;
            VerticalBar.Margin = new Thickness(0, pillTop - windowTop, 0, 0);
            return;
        }

        var dockTop = ClampAlong(ResolveOffset(work), work.Top, work.Bottom - pillLength);
        if (!_expanded)
        {
            Top = dockTop;
            Left = _edge == "left"
                ? (_shown ? work.Left : work.Left - Width + 12)
                : (_shown ? work.Right - Width : work.Right - 12);
            VerticalBar.Margin = new Thickness(0);
            return;
        }

        var top = ClampAlong(dockTop - (expandedHeight - pillLength) / 2, work.Top, work.Bottom - expandedHeight);
        Top = top;
        VerticalBar.Margin = new Thickness(0, dockTop - top, 0, 0);
        Left = _edge == "left" ? work.Left : work.Right - Width;
    }

    private string VerticalFloatingStyle(Rect work, double pillLeft)
    {
        var fitsLeft = pillLeft - (ExpandedWidth - BarThickness) >= work.Left;
        var fitsRight = pillLeft + ExpandedWidth <= work.Right;
        if (fitsLeft && fitsRight)
        {
            return pillLeft + BarThickness / 2 < work.Left + work.Width / 2 ? "left" : "right";
        }

        if (fitsLeft)
        {
            return "right";
        }

        if (fitsRight)
        {
            return "left";
        }

        return pillLeft + BarThickness / 2 < work.Left + work.Width / 2 ? "left" : "right";
    }

    private string HorizontalFloatingStyle(Rect work, double pillTop)
    {
        var fitsTop = pillTop + ExpandedHeight <= work.Bottom;
        var fitsBottom = pillTop - (ExpandedHeight - BarThickness) >= work.Top;
        if (fitsTop && fitsBottom)
        {
            return pillTop + BarThickness / 2 < work.Top + work.Height / 2 ? "top" : "bottom";
        }

        if (fitsTop)
        {
            return "top";
        }

        if (fitsBottom)
        {
            return "bottom";
        }

        return pillTop + BarThickness / 2 < work.Top + work.Height / 2 ? "top" : "bottom";
    }

    private double ResolveOffset(Rect work)
    {
        var stored = _viewModel.GetBarOffset(_edge);
        if (!double.IsNaN(stored))
        {
            return stored;
        }

        return _horizontal
            ? work.Left + Math.Max(0, (work.Width - HorizontalLength) / 2)
            : work.Top + Math.Max(0, (work.Height - PillLength) / 2);
    }

    private static double ClampAlong(double value, double min, double max) =>
        Math.Clamp(value, min, Math.Max(min, max));

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (!IsVisible || _dragPressed || !TryGetCursorPosition(out var cursor))
        {
            return;
        }

        var work = SystemParameters.WorkArea;
        const double reach = 24;
        var inEdgeStrip = !_floating && _edge switch
        {
            "left" => cursor.X <= work.Left + 3
                      && cursor.Y >= Top - reach
                      && cursor.Y <= Top + Height + reach,
            "top" => cursor.Y <= work.Top + 3
                     && cursor.X >= Left - reach
                     && cursor.X <= Left + Width + reach,
            "bottom" => cursor.Y >= work.Bottom - 3
                        && cursor.X >= Left - reach
                        && cursor.X <= Left + Width + reach,
            _ => cursor.X >= work.Right - 3
                 && cursor.Y >= Top - reach
                 && cursor.Y <= Top + Height + reach,
        };

        var insideWindow = IsMouseOver || new Rect(Left, Top, Width, Height).Contains(cursor)
                           || IsPointerOverPluginFlyout();
        var overBar = inEdgeStrip || insideWindow;
        var coveredByForeground = _shown && overBar && IsCoveredByForegroundWindow();

        if (KeepVisible)
        {
            if (!_shown)
            {
                ShowBar();
            }
            else if (coveredByForeground)
            {
                EnsureTopMost();
            }

            if (!insideWindow && !IsPinned)
            {
                Collapse();
            }

            _lastInside = DateTime.UtcNow;
            return;
        }

        if (overBar)
        {
            _lastInside = DateTime.UtcNow;
            if (!_shown)
            {
                ShowBar();
            }
            else if (coveredByForeground)
            {
                EnsureTopMost();
            }

            return;
        }

        if (!IsPinned)
        {
            Collapse();
        }

        if (_floating)
        {
            _lastInside = DateTime.UtcNow;
            if (!_shown)
            {
                ShowBar();
            }

            return;
        }

        if (_shown && !_viewModel.BarPinned && !(_expanded && IsPinned) && (DateTime.UtcNow - _lastInside).TotalMilliseconds > 1200)
        {
            HideBar();
        }
    }

    private bool TryGetCursorPosition(out Point position)
    {
        position = default;
        if (!NativeMethods.GetCursorPos(out var raw))
        {
            return false;
        }

        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
        {
            return false;
        }

        position = source.CompositionTarget.TransformFromDevice.Transform(new Point(raw.X, raw.Y));
        return true;
    }

    private void Window_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (!_shown || !IsInBar(source))
        {
            return;
        }

        if (_expanded)
        {
            return;
        }

        if (e.ClickCount == 2 && !IsPressOnButton(source))
        {
            Expand();
            e.Handled = true;
            return;
        }

        _dragPressed = true;
        _dragging = false;
        _dragFromButton = IsPressOnButton(source);
        // 刚收起时窗口外框从展开态收成胶囊，客户区原点已变；鼠标消息里的客户区坐标
        // 还按展开态计算，再换算成屏幕会整体偏移（右侧边条偏 300+px），导致手抖一下
        // 就被当成大位移拖动。这里改用真实屏幕光标，并以收起胶囊的原点作拖拽基线。
        _dragStartCursor = TryGetCursorPosition(out var startCursor)
            ? startCursor
            : ToScreenDip(e.GetPosition(this));
        GetCollapsedOrigin(out _dragStartLeft, out _dragStartTop);
    }

    // 收起态的窗口左上角：展开时胶囊本身不动，窗口外框向屏幕内侧扩展，
    // 所以拖拽基线应取胶囊（收起窗口）的位置，而不是可能尚未落到窗口上的 Left/Top。
    private void GetCollapsedOrigin(out double left, out double top)
    {
        var work = SystemParameters.WorkArea;
        if (_horizontal)
        {
            left = _floating
                ? ClampAlong(_floatLeft, work.Left, work.Right - HorizontalLength)
                : ClampAlong(ResolveOffset(work), work.Left, work.Right - HorizontalLength);
            top = _floating
                ? ClampAlong(_floatTop, work.Top, work.Bottom - BarThickness)
                : _edge == "bottom" ? work.Bottom - BarThickness : work.Top;
            return;
        }

        var pillLength = PillLength;
        left = _floating
            ? ClampAlong(_floatLeft, work.Left, work.Right - BarThickness)
            : _edge == "left" ? work.Left : work.Right - BarThickness;
        top = _floating
            ? ClampAlong(_floatTop, work.Top, work.Bottom - pillLength)
            : ClampAlong(ResolveOffset(work), work.Top, work.Bottom - pillLength);
    }

    // 统计、泳道、固定等按钮本身是点击操作；落在按钮上时提高拖动门槛，
    // 避免轻微手抖把点击变成移动边条。
    private bool IsPressOnButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase)
            {
                return true;
            }

            if (ReferenceEquals(source, VerticalBar) || ReferenceEquals(source, HorizontalBar))
            {
                return false;
            }

            source = ParentOf(source);
        }

        return false;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !_expanded)
        {
            return;
        }

        Collapse();
        e.Handled = true;
    }

    private bool IsInBar(DependencyObject? source)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, VerticalBar) || ReferenceEquals(source, HorizontalBar))
            {
                return true;
            }

            source = ParentOf(source);
        }

        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject source) =>
        source is Visual
            ? VisualTreeHelper.GetParent(source)
            : LogicalTreeHelper.GetParent(source);

    private Point ToScreenDip(Point clientPoint)
    {
        var devicePoint = PointToScreen(clientPoint);
        var source = PresentationSource.FromVisual(this);
        return source?.CompositionTarget is null
            ? devicePoint
            : source.CompositionTarget.TransformFromDevice.Transform(devicePoint);
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragPressed || e.LeftButton != MouseButtonState.Pressed || !TryGetCursorPosition(out var cursor))
        {
            return;
        }

        var dx = cursor.X - _dragStartCursor.X;
        var dy = cursor.Y - _dragStartCursor.Y;
        if (!_dragging)
        {
            var thresholdX = _dragFromButton
                ? ButtonDragThreshold
                : SystemParameters.MinimumHorizontalDragDistance;
            var thresholdY = _dragFromButton
                ? ButtonDragThreshold
                : SystemParameters.MinimumVerticalDragDistance;
            if (Math.Abs(dx) < thresholdX && Math.Abs(dy) < thresholdY)
            {
                return;
            }

            _dragging = true;
            ToolTip = null;
            Cursor = Cursors.SizeAll;
            CaptureMouse();
        }

        Left = _dragStartLeft + dx;
        Top = _dragStartTop + dy;
    }

    private void Window_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragPressed)
        {
            return;
        }

        var wasDragging = _dragging;
        _dragPressed = false;
        _dragging = false;
        _dragFromButton = false;
        if (!wasDragging)
        {
            // 单击空白不展开：避免拖动边条或误点时弹出面板；双击空白才展开面板。
            Cursor = null;
            ReleaseMouseCapture();
            return;
        }

        Cursor = null;
        ReleaseMouseCapture();
        SnapOrFloat();
        e.Handled = true;
    }

    private void Window_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this))
        {
            return;
        }

        if (!_dragPressed)
        {
            return;
        }

        var wasDragging = _dragging;
        _dragPressed = false;
        _dragging = false;
        _dragFromButton = false;
        Cursor = null;
        if (wasDragging)
        {
            SnapOrFloat();
        }
    }

    private void SnapOrFloat()
    {
        var work = SystemParameters.WorkArea;
        var pillWidth = _horizontal ? HorizontalLength : BarThickness;
        var pillLength = _horizontal ? BarThickness : PillLength;

        var distanceLeft = Math.Max(0, Left - work.Left);
        var distanceRight = Math.Max(0, work.Right - (Left + pillWidth));
        var distanceTop = Math.Max(0, Top - work.Top);
        var distanceBottom = Math.Max(0, work.Bottom - (Top + pillLength));

        var verticalDistance = Math.Min(distanceLeft, distanceRight);
        var horizontalDistance = Math.Min(distanceTop, distanceBottom);

        if (Math.Min(verticalDistance, horizontalDistance) > SnapDistance)
        {
            SetFloating(Left, Top);
            return;
        }

        var stayHorizontal = _horizontal
            ? horizontalDistance <= verticalDistance
            : horizontalDistance < verticalDistance;

        var edge = stayHorizontal
            ? (distanceTop <= distanceBottom ? "top" : "bottom")
            : (distanceLeft <= distanceRight ? "left" : "right");

        var offset = edge is "left" or "right"
            ? ClampAlong(Top, work.Top, work.Bottom - PillLength)
            : ClampAlong(Left, work.Left, work.Right - HorizontalLength);
        _viewModel.SetBarOffset(edge, offset);

        _shown = true;
        ApplyDock(edge, force: _floating);
        PlacementChanged?.Invoke(new BarPlacement(edge, false, 0, 0, _horizontal));
    }

    private void SetFloating(double left, double top)
    {
        var work = SystemParameters.WorkArea;
        var pillWidth = _horizontal ? HorizontalLength : BarThickness;
        var pillLength = _horizontal ? BarThickness : PillLength;

        _floating = true;
        _floatLeft = ClampAlong(left, work.Left, work.Right - pillWidth);
        _floatTop = ClampAlong(top, work.Top, work.Bottom - pillLength);
        _expanded = false;
        HideFlyouts();
        SetNoActivate(true);
        ResetHoverState();
        _shown = true;
        ApplyLayout();
        ApplyBounds();

        PlacementChanged?.Invoke(new BarPlacement("", true, _floatLeft, _floatTop, _horizontal));
    }

    private static string NormalizeEdge(string? edge) =>
        edge is "left" or "right" or "top" or "bottom" ? edge : "right";
}

public enum BoardPresetKind
{
    All,
    Open,
    Overdue,
    Urgent,
    Stage
}

public readonly record struct BoardPreset(BoardPresetKind Kind, long StageId = 0);

public readonly record struct BarPlacement(string Edge, bool Floating, double Left, double Top, bool Horizontal);
