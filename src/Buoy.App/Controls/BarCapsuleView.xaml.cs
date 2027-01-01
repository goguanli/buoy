using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.App.Windows;

namespace Buoy.App.Controls;

/// <summary>
/// 边条折叠态那条胶囊：应用图标、指标卡、泳道小方块、图钉、插件、新建。
/// 边条窗口和桌宠窗口各放一个，样子和点下去的结果完全一致；图钉只属于边条。
/// </summary>
public partial class BarCapsuleView : UserControl
{
    public static readonly DependencyProperty ShowPinProperty = DependencyProperty.Register(
        nameof(ShowPin),
        typeof(bool),
        typeof(BarCapsuleView),
        new PropertyMetadata(true, (d, _) => ((BarCapsuleView)d).ApplyPin()));

    private string? _focusId;

    public BarCapsuleView()
    {
        InitializeComponent();
    }

    public event EventHandler? BoardRequested;
    public event Action<BoardPreset>? BoardPresetRequested;
    public event EventHandler? NewTaskRequested;

    /// <summary>点了「盯住」小方块，打开这个任务的详情。</summary>
    public event Action<string>? TaskOpenRequested;

    /// <summary>点了插件按钮；sender 是按钮本身，宿主拿它给插件浮层定位。</summary>
    public event EventHandler? PluginMenuRequested;

    public event Action<bool>? PinChanged;
    public event Action<long>? StageUnpinRequested;

    /// <summary>图钉是「常驻不自动隐藏」，只对边条有意义；桌宠的胶囊只在悬停时出现。</summary>
    public bool ShowPin
    {
        get => (bool)GetValue(ShowPinProperty);
        set => SetValue(ShowPinProperty, value);
    }

    public IEnumerable? Stages
    {
        get => StageList.ItemsSource;
        set => StageList.ItemsSource = value;
    }

    public void SetState(int total, int open, int overdue, int urgent)
    {
        CountText.Text = total.ToString();
        OpenText.Text = open.ToString();
        OverdueText.Text = overdue.ToString();
        UrgentText.Text = urgent.ToString();
        OverdueGroup.Visibility = overdue > 0 ? Visibility.Visible : Visibility.Collapsed;
        UrgentGroup.Visibility = urgent > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetPinned(bool pinned, string toolTip)
    {
        PinToggle.IsChecked = pinned;
        PinToggle.ToolTip = toolTip;
    }

    public void ShowPlugins(bool show) =>
        PluginGroup.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

    public void ShowDropOverlay(bool show) =>
        DropOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>盯住了任务就多一块小方块（色条用任务卡颜色）；传 null 收起。</summary>
    public void SetFocus(PetFocusInfo? focus)
    {
        if (focus is null)
        {
            _focusId = null;
            FocusTile.Visibility = Visibility.Collapsed;
            return;
        }

        _focusId = focus.Id;
        FocusTile.DataContext = new CapsuleTileInfo("盯住", focus.ProgressText, focus.CardColor ?? "#2F6FEB");
        FocusTile.ToolTip = $"盯住：{focus.Title} · {focus.ProgressText}";
        FocusTile.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// 胶囊的期望高度，整体不超过 <paramref name="maxHeight"/>：泳道太多时收起泳道区来凑。
    /// 宿主每次改完内容后调一次，再按返回值安排窗口。
    /// </summary>
    public double MeasureHeight(double maxHeight)
    {
        StageScroller.MaxHeight = double.PositiveInfinity;
        Card.InvalidateMeasure();
        Card.Measure(new Size(58, double.PositiveInfinity));
        var desired = Card.DesiredSize.Height;
        if (desired > maxHeight)
        {
            var margin = StageScroller.Margin.Top + StageScroller.Margin.Bottom;
            var available = StageScroller.DesiredSize.Height - (desired - maxHeight) - margin;
            StageScroller.MaxHeight = Math.Max(0, available);
            Card.InvalidateMeasure();
            Card.Measure(new Size(58, double.PositiveInfinity));
            desired = Card.DesiredSize.Height;
        }

        return desired;
    }

    private void ApplyPin()
    {
        if (PinToggle is not null)
        {
            PinToggle.Visibility = ShowPin ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void BrandButton_Click(object sender, RoutedEventArgs e) => BoardRequested?.Invoke(this, EventArgs.Empty);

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

    private void RequestBoardPreset(BoardPreset preset) => BoardPresetRequested?.Invoke(preset);

    private void UnpinBarStage_Click(object sender, RoutedEventArgs e)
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

    private void PinToggle_Click(object sender, RoutedEventArgs e) =>
        PinChanged?.Invoke(sender is ToggleButton { IsChecked: true });

    private void PluginButton_Click(object sender, RoutedEventArgs e) =>
        PluginMenuRequested?.Invoke(PluginButton, EventArgs.Empty);

    private void AddButton_Click(object sender, RoutedEventArgs e) => NewTaskRequested?.Invoke(this, EventArgs.Empty);
}

/// <summary>胶囊小方块显示的内容，属性名和泳道方块一致，所以能共用同一个按钮模板。</summary>
public sealed class CapsuleTileInfo
{
    public CapsuleTileInfo(string name, string countText, string colorHex)
    {
        Name = name;
        CountText = countText;
        ColorBrush = UiPalette.Get(colorHex);
        SoftBrush = UiPalette.Soft(colorHex, 0x14);
        LineBrush = UiPalette.Soft(colorHex, 0x52);
    }

    public string Name { get; }
    public string CountText { get; }
    public Brush ColorBrush { get; }
    public Brush SoftBrush { get; }
    public Brush LineBrush { get; }
}
