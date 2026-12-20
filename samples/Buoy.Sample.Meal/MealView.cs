using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Buoy.Plugins;

namespace Buoy.Sample.Meal;

internal sealed class MealView : UserControl
{
    private const string DefaultHint = "按回车也能添加，最多 16 个词条";
    private const double LargeWheelSize = 348;
    private const double SmallWheelSize = 316;
    private const double MixMilliseconds = 2300;
    private const double DrawMilliseconds = 1050;
    private const double ApproachMilliseconds = 360;
    private const double PopMilliseconds = 240;
    private const double FallMilliseconds = 450;
    private const double GlowRampMilliseconds = 260;
    private const double ReturnMilliseconds = 420;
    private const double ReturnAllMilliseconds = 480;
    private const double ReturnAllStaggerMilliseconds = 45;
    private const double ReturnAllGateEnd = 0.7;
    private const double TrayWidth = 328;
    private const double TrayHeight = 56;
    private const double TrayInnerWidth = 326;
    private const double TrayInnerHeight = 54;
    private const double FlightBadgeBox = 160;
    private const double DrawerWidth = 264;
    private const double DrawerGap = 20;
    private static readonly string[] Weekdays = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];

    private enum DrawerMode
    {
        None,
        Entries,
        History
    }

    private readonly IPluginContext _context;
    private readonly MealStore _store;
    private readonly List<string> _entries;
    private readonly List<MealRecord> _history;

    private readonly Brush _accent;
    private readonly Brush _accentText;
    private readonly Brush _muted;
    private readonly Brush _faint;
    private readonly Brush _text;
    private readonly Brush _danger;
    private readonly Brush _hover;
    private readonly Brush _accentSoft;
    private readonly Brush _accentLine;
    private readonly Brush _accentChip;
    private readonly Brush _accentHover;
    private readonly Brush _accentPressed;
    private readonly Brush _disabledAccent;
    private readonly Brush _card;
    private readonly Brush _border;
    private readonly Brush _window;
    private readonly Brush _surface;
    private readonly Brush _surfaceAlt;
    private readonly Brush _track;
    private readonly Brush _hairline;
    private readonly Brush _chip;
    private readonly Brush _dangerSoft;
    private readonly Brush _dangerLine;
    private readonly DropShadowEffect _resultShadow;

    private readonly Style _headerSoftStyle;
    private readonly Style _headerActiveStyle;
    private readonly Style _linkButtonStyle;
    private readonly Style _smallButtonStyle;
    private readonly Style _dangerButtonStyle;
    private readonly Style _modeOptionOnStyle;
    private readonly Style _modeOptionOffStyle;

    private readonly Button _editButton;
    private readonly Button _historyButton;

    private readonly BallDrumControl _drum;
    private readonly Grid _drumHost;
    private readonly Canvas _backdropLayer;
    private readonly Ellipse _drumShadow;
    private readonly Ellipse _halo;
    private readonly Button _spinButton;
    private readonly Canvas _particleLayer;
    private readonly Canvas _trayCanvas;
    private readonly TextBlock _trayHint;
    private readonly Border _trayCard;
    private readonly Border _modeHost;
    private readonly Button _modeReplaceButton;
    private readonly Button _modeContinuousButton;
    private readonly Canvas _flightLayer;
    private readonly List<string> _drawn = new();
    private readonly List<BallFlight> _flights = new();
    private readonly Stopwatch _flightClock = new();
    private readonly DispatcherTimer _flightTimer;

    private readonly Border _resultCard;
    private readonly TextBlock _result;
    private readonly TextBlock _resultSub;
    private readonly Ellipse _resultSwatch;

    private readonly TextBox _input;
    private readonly TextBlock _placeholder;
    private readonly Button _addButton;
    private readonly TextBlock _hint;
    private readonly TextBlock _countText;
    private readonly StackPanel _entryList;
    private readonly ScrollViewer _listScroll;
    private readonly List<Button> _deleteButtons = new();
    private readonly Grid _entriesPanel;

    private readonly Grid _historyPanel;
    private readonly Grid _historySummary;
    private readonly TextBlock _historyTotalMain;
    private readonly TextBlock _historyTotalUnit;
    private readonly TextBlock _historyTopMain;
    private readonly TextBlock _historyTopUnit;
    private readonly ScrollViewer _historyScroll;
    private readonly StackPanel _historyList;
    private readonly StackPanel _historyEmpty;
    private readonly Border _historyFooter;
    private readonly Button _historyClearButton;
    private readonly Border _historyConfirm;
    private readonly TextBlock _historyConfirmText;
    private readonly Button _historyConfirmCancel;
    private readonly Button _historyConfirmOk;
    private readonly List<Button> _historyDeleteButtons = new();

    private readonly Border _panelCard;
    private readonly TranslateTransform _panelSlide;
    private readonly ColumnDefinition _gapColumn;
    private readonly ColumnDefinition _panelColumn;

    private DrawerMode _drawerMode = DrawerMode.None;
    private int _drawerGeneration;
    private bool _spinning;
    private bool _continuous;
    private int _pendingWinner = -1;
    private int _returnAllRemaining;
    private DispatcherTimer? _mixTimer;
    private DispatcherTimer? _particleTimer;

    public static readonly DependencyProperty WheelSizeProperty = DependencyProperty.Register(
        nameof(WheelSize),
        typeof(double),
        typeof(MealView),
        new PropertyMetadata(LargeWheelSize, (d, _) => ((MealView)d).ApplyWheelSize()));

    private double WheelSize
    {
        get => (double)GetValue(WheelSizeProperty);
        set => SetValue(WheelSizeProperty, value);
    }

    public static readonly DependencyProperty DrawerProgressProperty = DependencyProperty.Register(
        nameof(DrawerProgress),
        typeof(double),
        typeof(MealView),
        new PropertyMetadata(0d, (d, e) => ((MealView)d).ApplyDrawerProgress((double)e.NewValue)));

    private double DrawerProgress
    {
        get => (double)GetValue(DrawerProgressProperty);
        set => SetValue(DrawerProgressProperty, value);
    }

    public MealView(IPluginContext context)
    {
        // 让视图本身可拿键盘焦点，这样空格键在任意非输入状态下都能开转
        Focusable = true;
        FocusVisualStyle = null;
        _context = context;
        _store = new MealStore(context.StorageDirectory);
        _entries = _store.Load();
        _history = _store.LoadHistory();
        _continuous = _store.LoadContinuous();

        _accent = Brush("AccentBrush", Brushes.RoyalBlue);
        _accentText = Brush("AccentTextBrush", Brushes.RoyalBlue);
        _muted = Brush("MutedBrush", Brushes.Gray);
        _faint = Brush("FaintTextBrush", Brushes.Gray);
        _text = Brush("TextBrush", Brushes.Black);
        _danger = Brush("DangerBrush", Brushes.IndianRed);
        _hover = Brush("HoverBrush", Brushes.WhiteSmoke);
        _accentSoft = Brush("AccentSoftBrush", Brushes.AliceBlue);
        _accentLine = Brush("AccentLineBrush", Brushes.LightBlue);
        _accentChip = Brush("AccentChipBrush", Brushes.LightBlue);
        _accentHover = Brush("AccentHoverBrush", Brushes.RoyalBlue);
        _accentPressed = Brush("AccentPressedBrush", Brushes.RoyalBlue);
        _card = Brush("CardBrush", Brushes.White);
        _border = Brush("BorderSoftBrush", Brushes.Gainsboro);
        _window = Brush("WindowBrush", Brushes.White);
        _surface = Brush("SurfaceBrush", Brushes.White);
        _surfaceAlt = Brush("SurfaceAltBrush", Brushes.WhiteSmoke);
        _track = Brush("TrackBrush", Brushes.Gainsboro);
        _hairline = Brush("HairlineBrush", Brushes.Gainsboro);
        _chip = Brush("ChipBrush", Brushes.WhiteSmoke);
        _dangerSoft = Brush("DangerSoftBrush", Brushes.MistyRose);
        _dangerLine = Brush("DangerLineBrush", Brushes.IndianRed);
        _disabledAccent = Blend(_accent, _surface, 0.42);
        _resultShadow = new DropShadowEffect
        {
            BlurRadius = 10,
            ShadowDepth = 2,
            Direction = 270,
            Opacity = 0.08,
            Color = Color.FromRgb(0x10, 0x18, 0x28),
            RenderingBias = RenderingBias.Performance
        };

        _headerSoftStyle = BuildHeaderButtonStyle(active: false);
        _headerActiveStyle = BuildHeaderButtonStyle(active: true);
        _linkButtonStyle = BuildLinkButtonStyle();
        _smallButtonStyle = BuildSmallButtonStyle(danger: false);
        _dangerButtonStyle = BuildSmallButtonStyle(danger: true);
        _modeOptionOnStyle = BuildModeOptionStyle(selected: true);
        _modeOptionOffStyle = BuildModeOptionStyle(selected: false);
        _flightTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _flightTimer.Tick += (_, _) => OnFlightTick();

        // ---- 顶部：品牌徽标 + 标题 + 词条/历史两个抽屉入口 ----
        var brandTile = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(11),
            Background = _accentSoft,
            BorderBrush = _accentLine,
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = "餐",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = _accentText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var titleBlock = new StackPanel();
        titleBlock.Children.Add(new TextBlock
        {
            Text = "牛马选餐",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Foreground = _text
        });
        titleBlock.Children.Add(new TextBlock
        {
            Text = "把常吃的写进来，拿不定主意就转一下",
            FontSize = 11.5,
            Foreground = _muted,
            Margin = new Thickness(0, 3, 0, 0)
        });
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        brand.Children.Add(brandTile);
        titleBlock.Margin = new Thickness(10, 0, 0, 0);
        brand.Children.Add(titleBlock);

        _editButton = new Button();
        _editButton.Click += (_, _) => ToggleDrawer(DrawerMode.Entries);
        AutomationProperties.SetAutomationId(_editButton, "MealEdit");

        _historyButton = new Button();
        _historyButton.Click += (_, _) => ToggleDrawer(DrawerMode.History);
        AutomationProperties.SetAutomationId(_historyButton, "MealHistory");

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        actions.Children.Add(_editButton);
        _historyButton.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(_historyButton);

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(brand, 0);
        Grid.SetColumn(actions, 1);
        headerGrid.Children.Add(brand);
        headerGrid.Children.Add(actions);

        // ---- 左侧：摇奖筒 + 开转按钮 + 结果 ----
        _drum = new BallDrumControl
        {
            Width = LargeWheelSize,
            Height = LargeWheelSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AccentBrush = _accent,
            EmptyTextBrush = _faint,
            TrackBrush = _track
        };

        // 光晕与筒体投影比宿主大，必须放进 Canvas（Grid 子元素会被裁剪到自身格子，露出方角）
        _drumShadow = new Ellipse
        {
            IsHitTestVisible = false,
            Fill = BuildDrumShadowBrush()
        };
        _halo = new Ellipse
        {
            IsHitTestVisible = false,
            Fill = BuildHaloBrush()
        };
        _backdropLayer = new Canvas { IsHitTestVisible = false };
        _backdropLayer.Children.Add(_halo);
        _backdropLayer.Children.Add(_drumShadow);

        _particleLayer = new Canvas { IsHitTestVisible = false };
        Panel.SetZIndex(_particleLayer, 5);

        _drumHost = new Grid
        {
            Width = LargeWheelSize + 4,
            Height = LargeWheelSize + 4,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _drumHost.Children.Add(_backdropLayer);
        _drumHost.Children.Add(_drum);
        _drumHost.Children.Add(_particleLayer);

        // 出球台：抽中的球停在筒外的托盘里，空时给一句玩法提示
        _trayCanvas = new Canvas
        {
            Width = TrayInnerWidth,
            Height = TrayInnerHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        _trayHint = new TextBlock
        {
            FontSize = 11,
            Foreground = _faint,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false
        };
        AutomationProperties.SetAutomationId(_trayHint, "MealTray");
        var trayGrid = new Grid();
        trayGrid.Children.Add(_trayCanvas);
        trayGrid.Children.Add(_trayHint);
        _trayCard = new Border
        {
            Width = TrayWidth,
            Height = TrayHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0),
            Background = _surfaceAlt,
            BorderBrush = _hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            ClipToBounds = true,
            Child = trayGrid
        };

        _spinButton = new Button
        {
            Content = "开转",
            Width = 148,
            Height = 42,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            Cursor = Cursors.Hand,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center,
            Style = BuildSpinStyle()
        };
        _spinButton.Click += (_, _) => PrimaryAction();
        AutomationProperties.SetAutomationId(_spinButton, "MealSpin");
        AutomationProperties.SetName(_spinButton, "开转");

        _modeReplaceButton = new Button
        {
            Content = "每次重摇",
            Style = _modeOptionOffStyle,
            ToolTip = "每次重摇：每次开转都把上次的球放回筒里，重新摇一个"
        };
        _modeReplaceButton.Click += (_, _) => SetContinuous(false);
        AutomationProperties.SetAutomationId(_modeReplaceButton, "MealModeReplace");
        AutomationProperties.SetName(_modeReplaceButton, "每次重摇");

        _modeContinuousButton = new Button
        {
            Content = "连续抽取",
            Style = _modeOptionOnStyle,
            ToolTip = "连续抽取：抽中的球留在出球台，再从剩下的球里接着抽"
        };
        _modeContinuousButton.Click += (_, _) => SetContinuous(true);
        AutomationProperties.SetAutomationId(_modeContinuousButton, "MealModeContinuous");
        AutomationProperties.SetName(_modeContinuousButton, "连续抽取");

        var modeStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        modeStack.Children.Add(_modeReplaceButton);
        modeStack.Children.Add(_modeContinuousButton);
        _modeHost = new Border
        {
            Height = 34,
            Padding = new Thickness(3, 0, 3, 0),
            CornerRadius = new CornerRadius(17),
            Background = _track,
            BorderBrush = _hairline,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            Child = modeStack
        };

        var spinRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Height = 42,
            Margin = new Thickness(0, 5, 0, 0)
        };
        spinRow.Children.Add(_spinButton);
        spinRow.Children.Add(_modeHost);

        _resultSwatch = new Ellipse
        {
            Width = 10,
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            Visibility = Visibility.Collapsed
        };
        _result = new TextBlock
        {
            Text = "点下面的开转按钮",
            FontSize = 13,
            Foreground = _faint,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(_result, "MealResult");
        var resultMain = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        resultMain.Children.Add(_resultSwatch);
        resultMain.Children.Add(_result);

        _resultSub = new TextBlock
        {
            Text = "已记入历史",
            FontSize = 10.5,
            Foreground = _muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0),
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(_resultSub, "MealResultSub");
        var resultStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        resultStack.Children.Add(resultMain);
        resultStack.Children.Add(_resultSub);

        _resultCard = new Border
        {
            Background = _accentSoft,
            BorderBrush = _accentLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 7, 18, 7),
            MinWidth = 240,
            MaxWidth = 340,
            MinHeight = 52,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 5, 0, 0),
            RenderTransformOrigin = new Point(0.5, 0.5),
            Child = resultStack
        };

        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_drumHost, 0);
        Grid.SetRow(_trayCard, 1);
        Grid.SetRow(spinRow, 2);
        Grid.SetRow(_resultCard, 3);
        left.Children.Add(_drumHost);
        left.Children.Add(_trayCard);
        left.Children.Add(spinRow);
        left.Children.Add(_resultCard);

        // 飞行中的球画在整列最上层，悬在筒、出球台与按钮之上
        _flightLayer = new Canvas { IsHitTestVisible = false };
        Panel.SetZIndex(_flightLayer, 20);
        Grid.SetRow(_flightLayer, 0);
        Grid.SetRowSpan(_flightLayer, 4);
        left.Children.Add(_flightLayer);

        // ---- 词条面板 ----
        _countText = new TextBlock
        {
            FontSize = 10.5,
            Foreground = _muted,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(_countText, "MealCount");
        var countPill = new Border
        {
            Background = _chip,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _countText
        };

        var entriesHeader = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 10) };
        var entriesTitle = new TextBlock
        {
            Text = "词条",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = _text,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(entriesTitle, Dock.Left);
        DockPanel.SetDock(countPill, Dock.Right);
        entriesHeader.Children.Add(entriesTitle);
        entriesHeader.Children.Add(countPill);

        _input = new TextBox
        {
            MinHeight = 34,
            Height = 34,
            Padding = new Thickness(10, 0, 10, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = 12.5
        };
        _input.KeyDown += Input_KeyDown;
        _input.TextChanged += Input_TextChanged;
        AutomationProperties.SetAutomationId(_input, "MealInput");
        AutomationProperties.SetName(_input, "词条输入");

        _placeholder = new TextBlock
        {
            Text = "比如：火锅",
            FontSize = 12.5,
            Foreground = Brush("HintTextBrush", Brushes.Gray),
            Margin = new Thickness(11, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        var inputHost = new Grid();
        inputHost.Children.Add(_input);
        inputHost.Children.Add(_placeholder);

        _addButton = new Button
        {
            Content = "添加",
            Margin = new Thickness(8, 0, 0, 0),
            Height = 34,
            MinWidth = 52,
            FontSize = 11.5,
            Padding = new Thickness(12, 0, 12, 0),
            Focusable = false,
            Cursor = Cursors.Hand
        };
        if (Application.Current?.TryFindResource("AccentButton") is Style accentButton)
        {
            _addButton.Style = accentButton;
        }

        _addButton.Click += (_, _) => AddEntry();
        AutomationProperties.SetAutomationId(_addButton, "MealAdd");

        var addRow = new Grid();
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(inputHost, 0);
        Grid.SetColumn(_addButton, 1);
        addRow.Children.Add(inputHost);
        addRow.Children.Add(_addButton);

        _hint = new TextBlock
        {
            Text = DefaultHint,
            FontSize = 10.5,
            Foreground = _faint,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 7, 0, 8)
        };

        _entryList = new StackPanel();
        _listScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = _entryList
        };

        _entriesPanel = new Grid();
        _entriesPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _entriesPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _entriesPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _entriesPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(entriesHeader, 0);
        Grid.SetRow(addRow, 1);
        Grid.SetRow(_hint, 2);
        Grid.SetRow(_listScroll, 3);
        _entriesPanel.Children.Add(entriesHeader);
        _entriesPanel.Children.Add(addRow);
        _entriesPanel.Children.Add(_hint);
        _entriesPanel.Children.Add(_listScroll);

        // ---- 历史面板 ----
        var historyTitle = new TextBlock
        {
            Text = "历史记录",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = _text,
            Margin = new Thickness(0, 0, 0, 10)
        };

        _historySummary = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        _historySummary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _historySummary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var totalTile = BuildStatTile("累计开转", out _historyTotalMain, out _historyTotalUnit);
        AutomationProperties.SetAutomationId(_historyTotalMain, "MealHistoryTotal");
        var topTile = BuildStatTile("最常吃", out _historyTopMain, out _historyTopUnit);
        AutomationProperties.SetAutomationId(_historyTopMain, "MealHistoryTop");
        topTile.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(totalTile, 0);
        Grid.SetColumn(topTile, 1);
        _historySummary.Children.Add(totalTile);
        _historySummary.Children.Add(topTile);

        _historyList = new StackPanel();
        _historyScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = _historyList
        };

        _historyEmpty = BuildHistoryEmpty();

        _historyClearButton = BuildLinkButton("\uE74D", "清空历史", "MealHistoryClear", (_, _) => BeginClearConfirm());
        var clearRow = new Grid();
        clearRow.Children.Add(_historyClearButton);
        _historyFooter = new Border
        {
            BorderBrush = _hairline,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(0, 8, 0, 0),
            Child = clearRow,
            Visibility = Visibility.Collapsed
        };

        _historyConfirmText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = _text,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(_historyConfirmText, "MealHistoryConfirmText");
        _historyConfirmCancel = BuildSmallButton("取消", danger: false, "MealHistoryClearCancel", (_, _) => EndClearConfirm());
        _historyConfirmOk = BuildSmallButton("清空", danger: true, "MealHistoryClearOk", (_, _) => ClearHistory());
        _historyConfirmOk.Margin = new Thickness(6, 0, 0, 0);
        var confirmButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0)
        };
        confirmButtons.Children.Add(_historyConfirmCancel);
        confirmButtons.Children.Add(_historyConfirmOk);
        var confirmStack = new StackPanel();
        confirmStack.Children.Add(_historyConfirmText);
        confirmStack.Children.Add(confirmButtons);
        _historyConfirm = new Border
        {
            Background = _dangerSoft,
            BorderBrush = _dangerLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 8, 0, 0),
            Child = confirmStack,
            Visibility = Visibility.Collapsed
        };

        _historyPanel = new Grid();
        _historyPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _historyPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _historyPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _historyPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _historyPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var historyBody = new Grid();
        historyBody.Children.Add(_historyScroll);
        historyBody.Children.Add(_historyEmpty);
        Grid.SetRow(historyTitle, 0);
        Grid.SetRow(_historySummary, 1);
        Grid.SetRow(historyBody, 2);
        Grid.SetRow(_historyFooter, 3);
        Grid.SetRow(_historyConfirm, 4);
        _historyPanel.Children.Add(historyTitle);
        _historyPanel.Children.Add(_historySummary);
        _historyPanel.Children.Add(historyBody);
        _historyPanel.Children.Add(_historyFooter);
        _historyPanel.Children.Add(_historyConfirm);
        _historyPanel.Visibility = Visibility.Collapsed;

        var panelHost = new Grid();
        panelHost.Children.Add(_entriesPanel);
        panelHost.Children.Add(_historyPanel);

        _panelSlide = new TranslateTransform(0, 0);
        _panelCard = new Border
        {
            Background = _card,
            BorderBrush = _border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 14, 14, 10),
            Child = panelHost,
            RenderTransform = _panelSlide,
            Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.05,
                Color = Color.FromRgb(0x10, 0x18, 0x28),
                RenderingBias = RenderingBias.Performance
            }
        };

        _gapColumn = new ColumnDefinition { Width = new GridLength(0) };
        _panelColumn = new ColumnDefinition { Width = new GridLength(0) };
        var body = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(_gapColumn);
        body.ColumnDefinitions.Add(_panelColumn);
        Grid.SetColumn(left, 0);
        Grid.SetColumn(_panelCard, 2);
        body.Children.Add(left);
        body.Children.Add(_panelCard);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(headerGrid, 0);
        Grid.SetRow(body, 1);
        root.Children.Add(headerGrid);
        root.Children.Add(body);

        var rootBorder = new Border
        {
            Background = _window,
            Padding = new Thickness(24, 18, 24, 16),
            Child = root
        };
        System.Windows.Documents.TextElement.SetFontFamily(rootBorder, new FontFamily("Microsoft YaHei UI"));
        Content = rootBorder;

        PreviewKeyDown += View_PreviewKeyDown;
        Loaded += (_, _) => Focus();

        UpdateModeSwitch();
        ApplyWheelSize();
        Rebuild();
        UpdateTray();
        UpdateEmptyText();
        ResetResult();
        SetDrawer(DrawerMode.None, animate: false);
    }

    // ---------- 抽屉 ----------

    private void ToggleDrawer(DrawerMode mode)
    {
        SetDrawer(_drawerMode == mode ? DrawerMode.None : mode, animate: IsLoaded);
    }

    private void SetDrawer(DrawerMode mode, bool animate)
    {
        var previous = _drawerMode;
        _drawerMode = mode;
        var generation = ++_drawerGeneration;
        var open = mode != DrawerMode.None;

        EndClearConfirm();
        UpdateHeaderButtons();
        _entriesPanel.Visibility = mode == DrawerMode.Entries ? Visibility.Visible : Visibility.Collapsed;
        _historyPanel.Visibility = mode == DrawerMode.History ? Visibility.Visible : Visibility.Collapsed;
        if (mode == DrawerMode.History)
        {
            RebuildHistory();
        }

        var duration = animate ? TimeSpan.FromMilliseconds(open ? 220 : 160) : TimeSpan.Zero;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        AnimateValue(this, DrawerProgressProperty, open ? 1d : 0d, duration, ease);
        AnimateValue(this, WheelSizeProperty, open ? SmallWheelSize : LargeWheelSize, duration, ease);

        if (open)
        {
            _panelCard.Visibility = Visibility.Visible;
            if (animate && previous == DrawerMode.None)
            {
                _panelCard.Opacity = 0;
                _panelSlide.X = 16;
                _panelCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
                _panelSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(16, 0, duration) { EasingFunction = ease });
            }
            else
            {
                _panelCard.BeginAnimation(OpacityProperty, null);
                _panelSlide.BeginAnimation(TranslateTransform.XProperty, null);
                _panelCard.Opacity = 1;
                _panelSlide.X = 0;
            }

            if (mode == DrawerMode.Entries)
            {
                _input.Focus();
            }
            else if (Keyboard.FocusedElement is TextBox)
            {
                Focus();
            }
        }
        else
        {
            _panelCard.BeginAnimation(OpacityProperty, null);
            _panelSlide.BeginAnimation(TranslateTransform.XProperty, null);
            if (animate && previous != DrawerMode.None)
            {
                var fade = new DoubleAnimation(_panelCard.Opacity, 0, duration) { EasingFunction = ease };
                fade.Completed += (_, _) =>
                {
                    if (_drawerGeneration != generation)
                    {
                        return;
                    }

                    _panelCard.BeginAnimation(OpacityProperty, null);
                    _panelSlide.BeginAnimation(TranslateTransform.XProperty, null);
                    _panelCard.Visibility = Visibility.Collapsed;
                    _panelCard.Opacity = 1;
                    _panelSlide.X = 0;
                };
                _panelCard.BeginAnimation(OpacityProperty, fade);
                _panelSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_panelSlide.X, 16, duration) { EasingFunction = ease });
            }
            else
            {
                _panelCard.Visibility = Visibility.Collapsed;
                _panelCard.Opacity = 1;
                _panelSlide.X = 0;
            }

            if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is Button)
            {
                Focus();
            }
        }
    }

    private void ApplyDrawerProgress(double progress)
    {
        _gapColumn.Width = new GridLength(DrawerGap * progress);
        _panelColumn.Width = new GridLength(DrawerWidth * progress);
    }

    private void ApplyWheelSize()
    {
        var size = WheelSize;
        var hostWidth = size + 4;
        var hostHeight = size + 4;
        var centerX = hostWidth / 2;
        var centerY = hostHeight / 2;
        _drum.Width = size;
        _drum.Height = size;
        _drumHost.Width = hostWidth;
        _drumHost.Height = hostHeight;
        var haloSize = size + 200;
        _halo.Width = haloSize;
        _halo.Height = haloSize;
        Canvas.SetLeft(_halo, centerX - haloSize / 2);
        Canvas.SetTop(_halo, centerY - haloSize / 2);
        var shadowSize = size + 48;
        _drumShadow.Width = shadowSize;
        _drumShadow.Height = shadowSize;
        Canvas.SetLeft(_drumShadow, centerX - shadowSize / 2);
        Canvas.SetTop(_drumShadow, centerY - shadowSize / 2 + 12);
    }

    private void UpdateHeaderButtons()
    {
        var entriesActive = _drawerMode == DrawerMode.Entries;
        var historyActive = _drawerMode == DrawerMode.History;
        ApplyHeaderButton(
            _editButton,
            entriesActive,
            entriesActive ? "完成" : "编辑词条 · " + _entries.Count,
            entriesActive ? "\uE73E" : "\uE70F",
            entriesActive ? "收起词条面板" : "展开右侧词条面板");
        ApplyHeaderButton(
            _historyButton,
            historyActive,
            historyActive ? "完成" : "历史记录 · " + _history.Count,
            historyActive ? "\uE73E" : "\uE81C",
            historyActive ? "收起历史记录" : "查看开转历史");
    }

    private void ApplyHeaderButton(Button button, bool active, string text, string glyph, string toolTip)
    {
        button.Style = active ? _headerActiveStyle : _headerSoftStyle;
        button.ToolTip = toolTip;
        var foreground = active ? Brushes.White : _accentText;
        var stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        stack.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 11.5,
            Foreground = foreground,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        });
        stack.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = foreground,
            VerticalAlignment = VerticalAlignment.Center
        });
        button.Content = stack;
        AutomationProperties.SetName(button, text);
    }

    private void AnimateValue(UIElement target, DependencyProperty property, double to, TimeSpan duration, IEasingFunction easing)
    {
        if (duration <= TimeSpan.Zero)
        {
            target.BeginAnimation(property, null);
            target.SetValue(property, to);
            return;
        }

        var current = (double)target.GetValue(property);
        target.BeginAnimation(property, new DoubleAnimation(current, to, duration) { EasingFunction = easing });
    }

    // ---------- 词条 ----------

    private void Input_TextChanged(object sender, TextChangedEventArgs e)
    {
        _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateInputValidation();
    }

    private void Input_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (_addButton.IsEnabled)
        {
            AddEntry();
        }

        e.Handled = true;
    }

    private void View_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.FocusedElement is not TextBox)
        {
            PrimaryAction();
            e.Handled = true;
        }
    }

    private void UpdateInputValidation()
    {
        var text = _input.Text.Trim();
        string? error = null;
        if (!_spinning && text.Length > 0)
        {
            if (text.Length > MealStore.MaxEntryLength)
            {
                error = "最多 12 个字，短一点更好选";
            }
            else if (_entries.Any(x => string.Equals(x, text, StringComparison.OrdinalIgnoreCase)))
            {
                error = "已经加过这个词条了";
            }
            else if (_entries.Count >= MealStore.MaxEntries)
            {
                error = "最多放 16 个词条，先删掉一个吧";
            }
        }

        if (error is not null)
        {
            ShowError(error);
        }
        else
        {
            ShowDefaultHint();
        }

        _addButton.IsEnabled = !_spinning && text.Length > 0 && error is null;
    }

    private void AddEntry()
    {
        if (_spinning)
        {
            return;
        }

        var text = _input.Text.Trim();
        if (!_addButton.IsEnabled)
        {
            UpdateInputValidation();
            return;
        }

        _entries.Add(text);
        _store.Save(_entries);
        _input.Clear();
        ResetSession(animateLast: true);
        _input.Focus();
        _listScroll.ScrollToEnd();
    }

    private void DeleteEntry(int index)
    {
        if (_spinning || index < 0 || index >= _entries.Count)
        {
            return;
        }

        _entries.RemoveAt(index);
        _store.Save(_entries);
        ResetSession();
    }

    private void Rebuild(bool animateLast = false)
    {
        _drum.SetEntries(_entries);
        _countText.Text = _entries.Count + " / " + MealStore.MaxEntries;
        _deleteButtons.Clear();
        _entryList.Children.Clear();

        if (_entries.Count == 0)
        {
            _entryList.Children.Add(new TextBlock
            {
                Text = "还没有词条，先加一个吧",
                FontSize = 11.5,
                Foreground = _faint,
                Margin = new Thickness(2, 10, 0, 0)
            });
        }
        else
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                var row = BuildEntryRow(i, _entries[i]);
                if (animateLast && i == _entries.Count - 1)
                {
                    AnimateRowIn(row);
                }

                _entryList.Children.Add(row);
            }
        }

        UpdateHeaderButtons();
        UpdateInputValidation();
        UpdateSpinAvailability();
    }

    private Border BuildEntryRow(int index, string name)
    {
        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = BallDrumControl.BrushFor(name),
            VerticalAlignment = VerticalAlignment.Center
        };

        var label = new TextBlock
        {
            Text = name,
            FontSize = 12.5,
            Foreground = _text,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(9, 0, 6, 0)
        };

        var remove = new Button
        {
            Content = "\uE711",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 10,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            ToolTip = "删除 " + name,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
            Cursor = Cursors.Hand
        };
        if (Application.Current?.TryFindResource("GhostButton") is Style ghost)
        {
            remove.Style = ghost;
        }

        remove.Foreground = _faint;
        remove.IsEnabled = !_spinning;
        if (_spinning)
        {
            remove.Opacity = 0.45;
        }

        remove.Click += (_, _) => DeleteEntry(index);
        AutomationProperties.SetAutomationId(remove, "MealDelete" + index);
        AutomationProperties.SetName(remove, "删除 " + name);
        _deleteButtons.Add(remove);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(dot, 0);
        Grid.SetColumn(label, 1);
        Grid.SetColumn(remove, 2);
        row.Children.Add(dot);
        row.Children.Add(label);
        row.Children.Add(remove);

        return new Border
        {
            Style = BuildRowStyle(),
            Padding = new Thickness(8, 4, 4, 4),
            Margin = new Thickness(0, 0, 0, 2),
            Child = row
        };
    }

    // ---------- 历史 ----------

    private Border BuildStatTile(string label, out TextBlock main, out TextBlock unit)
    {
        var labelText = new TextBlock { Text = label, FontSize = 10, Foreground = _muted };
        main = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = _text,
            VerticalAlignment = VerticalAlignment.Bottom,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        unit = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = _muted,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(3, 0, 0, 2)
        };
        var valueRow = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        valueRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        valueRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(main, 0);
        Grid.SetColumn(unit, 1);
        valueRow.Children.Add(main);
        valueRow.Children.Add(unit);
        var stack = new StackPanel();
        stack.Children.Add(labelText);
        stack.Children.Add(valueRow);
        return new Border
        {
            Background = _surfaceAlt,
            BorderBrush = _hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            Child = stack
        };
    }

    private StackPanel BuildHistoryEmpty()
    {
        var icon = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(22),
            Background = _chip,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "\uE81C",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 18,
                Foreground = _faint,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var empty = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 34)
        };
        empty.Children.Add(icon);
        empty.Children.Add(new TextBlock
        {
            Text = "还没有历史记录",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0)
        });
        empty.Children.Add(new TextBlock
        {
            Text = "转一次，结果会自动记在这里",
            FontSize = 10.5,
            Foreground = _faint,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        });
        AutomationProperties.SetAutomationId(empty, "MealHistoryEmpty");
        return empty;
    }

    private void RebuildHistory(bool animateNewest = false)
    {
        _historyDeleteButtons.Clear();
        _historyList.Children.Clear();
        var count = _history.Count;
        var empty = count == 0;
        _historySummary.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        _historyScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        _historyEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        _historyFooter.Visibility = empty || _historyConfirm.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (empty)
        {
            return;
        }

        _historyTotalMain.Text = count.ToString(CultureInfo.InvariantCulture);
        _historyTotalUnit.Text = "次";
        var top = _history
            .GroupBy(record => record.Name, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .First();
        _historyTopMain.Text = top.Key;
        _historyTopUnit.Text = "×" + top.Count().ToString(CultureInfo.InvariantCulture);

        var lastGroupLabel = string.Empty;
        for (var i = 0; i < count; i++)
        {
            var record = _history[i];
            var label = GroupLabel(record.At.Date);
            if (!string.Equals(label, lastGroupLabel, StringComparison.Ordinal))
            {
                lastGroupLabel = label;
                _historyList.Children.Add(BuildHistoryGroupHeader(label, first: i == 0));
            }

            var row = BuildHistoryRow(i, record);
            if (animateNewest && i == 0)
            {
                AnimateRowIn(row);
            }

            _historyList.Children.Add(row);
        }
    }

    private static string GroupLabel(DateTime date)
    {
        var today = DateTime.Today;
        if (date == today)
        {
            return "今天";
        }

        if (date == today.AddDays(-1))
        {
            return "昨天";
        }

        return date.Month + "月" + date.Day + "日 " + Weekdays[(int)date.DayOfWeek];
    }

    private UIElement BuildHistoryGroupHeader(string label, bool first)
    {
        var grid = new Grid { Margin = new Thickness(2, first ? 0 : 9, 2, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var text = new TextBlock { Text = label, FontSize = 10.5, Foreground = _faint };
        var line = new Rectangle
        {
            Height = 1,
            Fill = _hairline,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        Grid.SetColumn(text, 0);
        Grid.SetColumn(line, 1);
        grid.Children.Add(text);
        grid.Children.Add(line);
        return grid;
    }

    private Border BuildHistoryRow(int index, MealRecord record)
    {
        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = BallDrumControl.BrushFor(record.Name),
            VerticalAlignment = VerticalAlignment.Center
        };
        var name = new TextBlock
        {
            Text = record.Name,
            FontSize = 12.5,
            Foreground = _text,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(9, 0, 6, 0)
        };
        var time = new TextBlock
        {
            Text = record.At.ToString("HH:mm", CultureInfo.InvariantCulture),
            FontSize = 10.5,
            Foreground = _faint,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0)
        };
        var remove = BuildDeleteButton("MealHistoryDelete" + index, "删除记录 " + record.Name, (_, _) => DeleteHistoryRecord(index));
        _historyDeleteButtons.Add(remove);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(dot, 0);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(time, 2);
        Grid.SetColumn(remove, 3);
        row.Children.Add(dot);
        row.Children.Add(name);
        row.Children.Add(time);
        row.Children.Add(remove);

        return new Border
        {
            Style = BuildRowStyle(),
            Height = 32,
            Padding = new Thickness(4, 0, 4, 0),
            Margin = new Thickness(0, 0, 0, 2),
            Child = row
        };
    }

    private Button BuildDeleteButton(string automationId, string automationName, RoutedEventHandler onClick)
    {
        var remove = new Button
        {
            Content = "\uE711",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 10,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            ToolTip = automationName,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
            Cursor = Cursors.Hand
        };
        if (Application.Current?.TryFindResource("GhostButton") is Style ghost)
        {
            remove.Style = ghost;
        }

        remove.Foreground = _faint;
        remove.Click += onClick;
        AutomationProperties.SetAutomationId(remove, automationId);
        AutomationProperties.SetName(remove, automationName);
        return remove;
    }

    private void DeleteHistoryRecord(int index)
    {
        if (index < 0 || index >= _history.Count)
        {
            return;
        }

        _history.RemoveAt(index);
        _store.SaveHistory(_history);
        EndClearConfirm();
        RebuildHistory();
        UpdateHeaderButtons();
    }

    private void BeginClearConfirm()
    {
        if (_history.Count == 0)
        {
            return;
        }

        _historyConfirmText.Text = "清空全部 " + _history.Count + " 条历史？";
        _historyFooter.Visibility = Visibility.Collapsed;
        _historyConfirm.Visibility = Visibility.Visible;
        _historyConfirm.Opacity = 0;
        _historyConfirm.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void EndClearConfirm()
    {
        _historyConfirm.BeginAnimation(OpacityProperty, null);
        _historyConfirm.Visibility = Visibility.Collapsed;
        _historyConfirm.Opacity = 1;
        if (_history.Count > 0)
        {
            _historyFooter.Visibility = Visibility.Visible;
        }
    }

    private void ClearHistory()
    {
        _history.Clear();
        _store.SaveHistory(_history);
        EndClearConfirm();
        RebuildHistory();
        UpdateHeaderButtons();
    }

    // ---------- 开转 ----------

    private void PrimaryAction()
    {
        if (_spinning)
        {
            return;
        }

        if (_continuous && _drawn.Count > 0 && RemainingEntries().Count == 0)
        {
            ReturnAllBalls();
            return;
        }

        Spin();
    }

    private List<string> RemainingEntries()
    {
        var remaining = new List<string>(_entries.Count);
        foreach (var entry in _entries)
        {
            if (!_drawn.Contains(entry))
            {
                remaining.Add(entry);
            }
        }

        return remaining;
    }

    private void Spin()
    {
        if (_spinning || _entries.Count < 2)
        {
            return;
        }

        var pool = _continuous ? RemainingEntries() : _entries;
        if (pool.Count == 0)
        {
            return;
        }

        _spinning = true;
        _pendingWinner = Random.Shared.Next(pool.Count);
        SetBusy(true);
        ShowBusyResult("正在摇奖…");

        if (!_continuous && _drawn.Count > 0)
        {
            // 每次重摇：先把上次的球沿原路飞回筒里，再开始混摇
            var returning = _drawn[0];
            _drawn.Clear();
            UpdateTray();
            LaunchReturnFlight(returning, StartMix);
        }
        else
        {
            StartMix();
        }
    }

    private void StartMix()
    {
        _drum.IsBusy = true;
        _drum.BeginAnimation(BallDrumControl.BusyAngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1100))
        {
            RepeatBehavior = RepeatBehavior.Forever
        });
        _drum.BeginMix();

        _mixTimer?.Stop();
        _mixTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MixMilliseconds) };
        _mixTimer.Tick += (_, _) =>
        {
            _mixTimer?.Stop();
            BeginDrawFlight();
        };
        _mixTimer.Start();
    }

    private void BeginDrawFlight()
    {
        var pool = _continuous ? RemainingEntries() : _entries;
        if (_pendingWinner < 0 || _pendingWinner >= pool.Count || _pendingWinner >= _drum.BallCount)
        {
            FinishSpin();
            return;
        }

        var drumCount = _drum.BallCount;
        var center = DrumCenterInFlight();
        var radius = DrumRadiusPx();
        if (!_drum.TryGetBallPose(_pendingWinner, out var nx, out var ny, out var angle, out _))
        {
            _drum.PlayDraw(_pendingWinner, DrawMilliseconds, null);
            FinishSpin();
            return;
        }

        var name = pool[_pendingWinner];
        var start = new Point(center.X + nx * radius, center.Y + ny * radius);
        var path = BuildDrawPath(start, angle, drumCount, _drawn.Count + 1);
        var badge = CreateFlightBadge(name);
        _drum.PlayDraw(_pendingWinner, DrawMilliseconds, null);
        LaunchFlight(
            badge,
            0,
            DrawMilliseconds,
            path.PointAt,
            path.DiameterAt,
            path.FontAt,
            path.AngleAt,
            p => Smooth(p * DrawMilliseconds / GlowRampMilliseconds),
            FinishSpin);
    }

    private void LaunchReturnFlight(string name, Action? completed)
    {
        var badge = CreateFlightBadge(name);
        var start = _trayCanvas.TranslatePoint(TrayLayout(1).Centers[0], _flightLayer);
        var path = BuildDrawPath(start, 0, Math.Max(1, _drum.BallCount), 1);
        var approachFraction = ApproachMilliseconds / DrawMilliseconds;
        LaunchFlight(
            badge,
            0,
            ReturnMilliseconds,
            p => path.PointAt(1 - (1 - approachFraction) * p),
            p => path.TrayDiameter + (path.DrumDiameter - path.TrayDiameter) * Smooth(p),
            p => path.TrayFont + (path.DrumFont - path.TrayFont) * Smooth(p),
            p => 360 * Smooth(p),
            p => 1 - Smooth((p - 0.7) / 0.3),
            completed);
    }

    private void FinishSpin()
    {
        _drum.IsBusy = false;
        _drum.BeginAnimation(BallDrumControl.BusyAngleProperty, null);
        if (!_continuous)
        {
            // 出球口停靠由筒自己落定，不依赖筒与飞行两个计时器的先后
            _drum.ParkWinner();
        }

        _spinning = false;
        SetBusy(false);

        var pool = _continuous ? RemainingEntries() : _entries;
        var winnerIndex = _pendingWinner;
        _pendingWinner = -1;
        if (winnerIndex < 0 || winnerIndex >= pool.Count)
        {
            UpdateEmptyText();
            ResetResult();
            return;
        }

        var winner = pool[winnerIndex];
        _drawn.Add(winner);
        if (_continuous)
        {
            _drum.RemoveWinner();
        }

        _history.Insert(0, new MealRecord(winner, DateTime.Now));
        if (_history.Count > MealStore.MaxHistory)
        {
            _history.RemoveRange(MealStore.MaxHistory, _history.Count - MealStore.MaxHistory);
        }

        _store.SaveHistory(_history);
        if (_drawerMode == DrawerMode.History)
        {
            RebuildHistory(animateNewest: true);
        }

        UpdateEmptyText();
        UpdateTray(glowNewest: true);

        _resultCard.BeginAnimation(OpacityProperty, null);
        _resultCard.Opacity = 1;
        _resultCard.Background = _surface;
        _resultCard.BorderBrush = _accentLine;
        _resultCard.Effect = _resultShadow;
        _resultSwatch.Fill = BallDrumControl.BallBrush(BallDrumControl.ColorFor(winner));
        _resultSwatch.Visibility = Visibility.Visible;
        if (_continuous)
        {
            var total = _entries.Count;
            var drawnCount = _drawn.Count;
            SetResultText("抽到「" + winner + "」", 17, _accentText, bold: true);
            _resultSub.Text = drawnCount >= total
                ? "全部抽完 · 已记入历史"
                : "已抽出 " + drawnCount.ToString(CultureInfo.InvariantCulture) + " / " + total.ToString(CultureInfo.InvariantCulture) + " · 已记入历史";
        }
        else
        {
            SetResultText("就吃「" + winner + "」", 17, _accentText, bold: true);
            _resultSub.Text = "已记入历史";
        }

        _resultSub.Visibility = Visibility.Visible;

        PlayResultReveal();
        SpawnConfetti();
        UpdateHeaderButtons();
        UpdateSpinAvailability();
    }

    private void ReturnAllBalls()
    {
        if (_spinning || !_continuous || _drawn.Count == 0)
        {
            return;
        }

        var returning = new List<string>(_drawn);
        _spinning = true;
        SetBusy(true);
        ShowBusyResult("正在放回…");

        var (trayDiameter, trayFont, centers) = TrayLayout(returning.Count);
        var slots = new Point[returning.Count];
        for (var i = 0; i < returning.Count; i++)
        {
            slots[i] = _trayCanvas.TranslatePoint(centers[i], _flightLayer);
        }

        _drawn.Clear();
        _trayCanvas.Children.Clear();
        _trayHint.Visibility = Visibility.Collapsed;
        _drum.EmptyText = string.Empty;

        var count = _entries.Count;
        var center = DrumCenterInFlight();
        var radius = DrumRadiusPx();
        var scale = radius / BallDrumControl.BaseRadius;
        var rActual = BallDrumControl.DesignRadius(count) * scale;
        var drumDiameter = rActual * 2;
        var drumFont = BallDrumControl.DesignFontSize(count) * scale;
        var ux = BallDrumControl.GateDirX;
        var uy = BallDrumControl.GateDirY;
        var gateIn = new Point(center.X + ux * (radius - rActual - 2), center.Y + uy * (radius - rActual - 2));
        var approachFraction = ApproachMilliseconds / DrawMilliseconds;

        _returnAllRemaining = returning.Count;
        for (var i = 0; i < returning.Count; i++)
        {
            var index = _entries.IndexOf(returning[i]);
            var homeNorm = BallDrumControl.IdlePosition(index, count);
            var home = new Point(center.X + homeNorm.X * radius, center.Y + homeNorm.Y * radius);
            var drawPath = BuildDrawPath(slots[i], 0, count, i + 1);
            drawPath.Slot = slots[i];
            drawPath.TrayDiameter = trayDiameter;
            drawPath.TrayFont = trayFont;
            var badge = CreateFlightBadge(returning[i]);

            Point ReturnPath(double p)
            {
                if (p < ReturnAllGateEnd)
                {
                    // 先沿出球轨迹倒放回筒口，再从筒口滑到自己待机时该在的位置
                    return drawPath.PointAt(1 - (1 - approachFraction) * (p / ReturnAllGateEnd));
                }

                return Lerp(gateIn, home, Smooth((p - ReturnAllGateEnd) / (1 - ReturnAllGateEnd)));
            }

            LaunchFlight(
                badge,
                i * ReturnAllStaggerMilliseconds,
                ReturnAllMilliseconds,
                ReturnPath,
                p => trayDiameter + (drumDiameter - trayDiameter) * Smooth(p),
                p => trayFont + (drumFont - trayFont) * Smooth(p),
                p => 360 * Smooth(p),
                p => 1 - Smooth((p - 0.6) / 0.4),
                OnReturnAllBallLanded,
                keepOnLand: true);
        }
    }

    private void OnReturnAllBallLanded()
    {
        _returnAllRemaining--;
        if (_returnAllRemaining > 0)
        {
            return;
        }

        _flightLayer.Children.Clear();
        _drum.EmptyText = BallDrumControl.DefaultEmptyText;
        _drum.SetEntries(_entries);
        _spinning = false;
        SetBusy(false);
        UpdateTray();
        UpdateEmptyText();
        ResetResult();
    }

    private BallBadge CreateFlightBadge(string name)
    {
        var accentColor = (_accent as SolidColorBrush)?.Color ?? Color.FromRgb(0x2F, 0x6F, 0xEB);
        var badge = new BallBadge(name, accentColor)
        {
            Width = FlightBadgeBox,
            Height = FlightBadgeBox,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(0),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        _flightLayer.Children.Add(badge);
        return badge;
    }

    private void LaunchFlight(BallBadge badge, double delay, double duration, Func<double, Point> path, Func<double, double> diameter, Func<double, double> fontSize, Func<double, double> angle, Func<double, double> glow, Action? completed, bool keepOnLand = false)
    {
        var flight = new BallFlight(badge, delay, duration, path, diameter, fontSize, angle, glow, completed, keepOnLand);
        // 带延迟的球先亮在起点（托盘里的原地），到点再起飞，避免托盘清空后逐颗闪现
        ApplyFlight(flight, 0);
        badge.Visibility = Visibility.Visible;

        var idle = _flights.Count == 0;
        _flights.Add(flight);
        if (idle)
        {
            _flightClock.Restart();
            _flightTimer.Start();
        }
    }

    private static void ApplyFlight(BallFlight flight, double progress)
    {
        var point = flight.Path(progress);
        Canvas.SetLeft(flight.Badge, point.X - FlightBadgeBox / 2);
        Canvas.SetTop(flight.Badge, point.Y - FlightBadgeBox / 2);
        flight.Badge.Diameter = flight.Diameter(progress);
        flight.Badge.LabelFontSize = flight.FontSize(progress);
        flight.Badge.Glow = flight.Glow(progress);
        if (flight.Badge.RenderTransform is RotateTransform rotate)
        {
            rotate.Angle = flight.Angle(progress);
        }
    }

    private void OnFlightTick()
    {
        var elapsed = _flightClock.Elapsed.TotalMilliseconds;
        for (var i = _flights.Count - 1; i >= 0; i--)
        {
            var flight = _flights[i];
            var local = elapsed - flight.Delay;
            if (local < 0)
            {
                continue;
            }

            if (flight.Badge.Visibility != Visibility.Visible)
            {
                flight.Badge.Visibility = Visibility.Visible;
            }

            var progress = flight.Duration <= 0 ? 1 : Math.Min(1, local / flight.Duration);
            ApplyFlight(flight, progress);
            if (progress < 1)
            {
                continue;
            }

            if (!flight.KeepOnLand)
            {
                _flightLayer.Children.Remove(flight.Badge);
            }

            _flights.RemoveAt(i);
            flight.Completed?.Invoke();
        }

        if (_flights.Count == 0)
        {
            _flightTimer.Stop();
        }
    }

    private void SetContinuous(bool continuous)
    {
        if (_spinning || _continuous == continuous)
        {
            return;
        }

        _continuous = continuous;
        _store.SaveContinuous(continuous);
        UpdateModeSwitch();
        ResetSession();
    }

    private void UpdateModeSwitch()
    {
        _modeReplaceButton.Style = _continuous ? _modeOptionOffStyle : _modeOptionOnStyle;
        _modeContinuousButton.Style = _continuous ? _modeOptionOnStyle : _modeOptionOffStyle;
    }

    private void ResetSession(bool animateLast = false)
    {
        _pendingWinner = -1;
        _drawn.Clear();
        UpdateTray();
        Rebuild(animateLast);
        UpdateEmptyText();
        ResetResult();
    }

    private void UpdateTray(bool glowNewest = false)
    {
        _trayCanvas.Children.Clear();
        var count = _drawn.Count;
        _trayHint.Text = _continuous ? "抽中的球会留在台面，剩下的接着抽" : "抽中的球会停在这里，再转时放回筒里";
        _trayHint.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count == 0)
        {
            return;
        }

        var accentColor = (_accent as SolidColorBrush)?.Color ?? Color.FromRgb(0x2F, 0x6F, 0xEB);
        var (diameter, fontSize, centers) = TrayLayout(count);
        for (var i = 0; i < count; i++)
        {
            var newest = i == count - 1;
            var badge = new BallBadge(_drawn[i], accentColor)
            {
                Width = diameter,
                Height = diameter,
                Diameter = diameter,
                LabelFontSize = fontSize,
                Glow = glowNewest && newest ? 1.0 : 0.0
            };
            Canvas.SetLeft(badge, centers[i].X - diameter / 2);
            Canvas.SetTop(badge, centers[i].Y - diameter / 2);
            _trayCanvas.Children.Add(badge);
            if (glowNewest && newest)
            {
                badge.BeginAnimation(BallBadge.GlowProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                });
            }
        }
    }

    private void UpdateEmptyText()
    {
        var text = BallDrumControl.DefaultEmptyText;
        if (_continuous && _entries.Count > 0 && !_spinning && RemainingEntries().Count == 0)
        {
            text = "球都抽完了";
        }

        _drum.EmptyText = text;
    }

    private void ShowBusyResult(string message)
    {
        _resultCard.BeginAnimation(OpacityProperty, null);
        _resultCard.Opacity = 1;
        _resultCard.Background = _surface;
        _resultCard.BorderBrush = _hairline;
        _resultCard.Effect = null;
        _resultCard.RenderTransform = Transform.Identity;
        _resultSwatch.Visibility = Visibility.Collapsed;
        _resultSub.Visibility = Visibility.Collapsed;
        SetResultText(message, 13, _muted);
        _resultCard.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.55, TimeSpan.FromMilliseconds(650))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    private void SetBusy(bool busy)
    {
        _input.IsEnabled = !busy;
        _editButton.IsEnabled = !busy;
        _historyButton.IsEnabled = !busy;
        _modeReplaceButton.IsEnabled = !busy;
        _modeContinuousButton.IsEnabled = !busy;
        _modeHost.Opacity = busy ? 0.5 : 1.0;
        foreach (var button in _deleteButtons)
        {
            button.IsEnabled = !busy;
            button.Opacity = busy ? 0.45 : 1.0;
        }

        UpdateSpinAvailability();
        UpdateInputValidation();
    }

    private void UpdateSpinAvailability()
    {
        string label;
        bool enabled;
        if (_spinning)
        {
            label = "转…";
            enabled = false;
        }
        else if (_continuous)
        {
            if (_entries.Count < 2)
            {
                label = "开转";
                enabled = false;
            }
            else if (_drawn.Count > 0 && RemainingEntries().Count == 0)
            {
                label = "全部放回";
                enabled = true;
            }
            else if (_drawn.Count > 0)
            {
                label = "再抽一个";
                enabled = true;
            }
            else
            {
                label = "开转";
                enabled = true;
            }
        }
        else
        {
            label = _drawn.Count > 0 ? "再转" : "开转";
            enabled = _entries.Count >= 2;
        }

        _spinButton.IsEnabled = enabled;
        _spinButton.Content = label;
        AutomationProperties.SetName(_spinButton, label);
    }

    private void ResetResult()
    {
        if (_spinning)
        {
            return;
        }

        _resultCard.BeginAnimation(OpacityProperty, null);
        _resultCard.Opacity = 1;
        _resultCard.Background = _accentSoft;
        _resultCard.BorderBrush = _accentLine;
        _resultCard.Effect = null;
        _resultCard.RenderTransform = Transform.Identity;
        _resultSwatch.Visibility = Visibility.Collapsed;
        if (_entries.Count < 2)
        {
            _resultSub.Visibility = Visibility.Collapsed;
            SetResultText("先加两个词条才能转", 13, _faint);
        }
        else
        {
            _resultSub.Text = "空格键也能开转";
            _resultSub.Visibility = Visibility.Visible;
            SetResultText("点下面的开转按钮", 13, _faint);
        }

        UpdateSpinAvailability();
    }

    private void SetResultText(string text, double fontSize, Brush foreground, bool bold = false)
    {
        _result.Text = text;
        _result.FontSize = fontSize;
        _result.Foreground = foreground;
        _result.FontWeight = bold ? FontWeights.Bold : FontWeights.Normal;
    }

    private void PlayResultReveal()
    {
        _resultCard.BeginAnimation(OpacityProperty, null);
        _resultCard.Opacity = 1;
        var scale = new ScaleTransform(1, 1);
        var translate = new TranslateTransform(0, 0);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);
        _resultCard.RenderTransform = group;

        var duration = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration) { EasingFunction = ease });
        _resultCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    private void SpawnConfetti()
    {
        _particleTimer?.Stop();
        _particleLayer.Children.Clear();

        var size = _drum.Width;
        var centerX = _drumHost.Width / 2;
        var centerY = _drumHost.Height / 2;
        var random = Random.Shared;
        for (var i = 0; i < 20; i++)
        {
            var angle = random.NextDouble() * Math.PI * 2;
            var startRadius = size * 0.34 + random.NextDouble() * size * 0.05;
            var travel = 36 + random.NextDouble() * 80;
            var dx = Math.Cos(angle) * travel;
            var dy = Math.Sin(angle) * travel;
            var color = BallDrumControl.SectorBrush(random.Next(12));
            Shape shape;
            if (random.NextDouble() < 0.55)
            {
                var diameter = 5 + random.NextDouble() * 3.5;
                shape = new Ellipse { Width = diameter, Height = diameter, Fill = color };
            }
            else
            {
                var width = 4.5 + random.NextDouble() * 2;
                var height = 8 + random.NextDouble() * 3.5;
                shape = new Rectangle { Width = width, Height = height, RadiusX = 2, RadiusY = 2, Fill = color };
            }

            var x = centerX + Math.Cos(angle) * startRadius - shape.Width / 2;
            var y = centerY + Math.Sin(angle) * startRadius - shape.Height / 2;
            var translate = new TranslateTransform(x, y);
            var rotate = new RotateTransform(0, shape.Width / 2, shape.Height / 2);
            var group = new TransformGroup();
            group.Children.Add(rotate);
            group.Children.Add(translate);
            shape.RenderTransform = group;
            shape.Opacity = 0;
            _particleLayer.Children.Add(shape);

            var duration = TimeSpan.FromMilliseconds(750 + random.NextDouble() * 380);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, x + dx, duration) { EasingFunction = ease });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, y + dy, duration) { EasingFunction = ease });
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, random.NextDouble() * 520 - 260, duration) { EasingFunction = ease });
            var opacity = new DoubleAnimationUsingKeyFrames { Duration = duration };
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.62)));
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));
            shape.BeginAnimation(OpacityProperty, opacity);
        }

        _particleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1150) };
        _particleTimer.Tick += (_, _) =>
        {
            _particleTimer?.Stop();
            _particleLayer.Children.Clear();
        };
        _particleTimer.Start();
    }

    // ---------- 出球几何 ----------

    private Point DrumCenterInFlight() => _drum.TranslatePoint(new Point(_drum.ActualWidth / 2, _drum.ActualHeight / 2), _flightLayer);

    private double DrumRadiusPx() => Math.Max(8, Math.Min(_drum.ActualWidth, _drum.ActualHeight) / 2 - 12);

    private DrawPath BuildDrawPath(Point start, double startAngle, int drumCount, int trayCount)
    {
        var center = DrumCenterInFlight();
        var radius = DrumRadiusPx();
        var scale = radius / BallDrumControl.BaseRadius;
        var rActual = BallDrumControl.DesignRadius(drumCount) * scale;
        var ux = BallDrumControl.GateDirX;
        var uy = BallDrumControl.GateDirY;
        var gateIn = new Point(center.X + ux * (radius - rActual - 2), center.Y + uy * (radius - rActual - 2));
        var gateOut = new Point(center.X + ux * (radius + 8 + rActual + 3), center.Y + uy * (radius + 8 + rActual + 3));
        var (trayDiameter, trayFont, centers) = TrayLayout(trayCount);
        var slot = centers.Length > 0
            ? _trayCanvas.TranslatePoint(centers[trayCount - 1], _flightLayer)
            : start;
        return new DrawPath
        {
            Start = start,
            GateIn = gateIn,
            GateOut = gateOut,
            Slot = slot,
            ApproachC1 = new Point(start.X + (gateIn.X - start.X) * 0.35 + ux * radius * 0.12, start.Y + (gateIn.Y - start.Y) * 0.35 + uy * radius * 0.12),
            ApproachC2 = new Point(gateIn.X - ux * radius * 0.16, gateIn.Y - uy * radius * 0.16),
            FallCtrl = new Point(gateOut.X + ux * radius * 0.55, gateOut.Y + uy * radius * 0.55),
            DrumDiameter = rActual * 2,
            DrumFont = BallDrumControl.DesignFontSize(drumCount) * scale,
            TrayDiameter = trayDiameter,
            TrayFont = trayFont,
            StartAngle = startAngle
        };
    }

    private static (double Diameter, double FontSize, Point[] Centers) TrayLayout(int count)
    {
        if (count <= 0)
        {
            return (0, 0, Array.Empty<Point>());
        }

        if (count <= 10)
        {
            var (d, font, gap) = count switch
            {
                1 => (48d, 10.5, 0d),
                2 => (48d, 10.5, 10d),
                3 => (44d, 10d, 10d),
                4 => (42d, 10d, 8d),
                5 => (40d, 9.5, 7d),
                6 => (38d, 9.5, 6d),
                7 => (36d, 9d, 6d),
                8 => (34d, 8.5, 4d),
                9 => (30d, 8d, 4d),
                _ => (27d, 7.5, 4d)
            };
            var total = count * d + (count - 1) * gap;
            var x0 = (TrayInnerWidth - total) / 2 + d / 2;
            var row = new Point[count];
            for (var i = 0; i < count; i++)
            {
                row[i] = new Point(x0 + i * (d + gap), TrayInnerHeight / 2);
            }

            return (d, font, row);
        }

        const double smallDiameter = 22;
        const double smallFont = 7;
        const double gapSmall = 4;
        const double rowGap = 4;
        var top = (TrayInnerHeight - (2 * smallDiameter + rowGap)) / 2;
        var centers = new Point[count];
        var index = 0;
        for (var r = 0; r < 2; r++)
        {
            var rowCount = r == 0 ? (count + 1) / 2 : count / 2;
            var total = rowCount * smallDiameter + (rowCount - 1) * gapSmall;
            var x0 = (TrayInnerWidth - total) / 2 + smallDiameter / 2;
            var cy = top + smallDiameter / 2 + r * (smallDiameter + rowGap);
            for (var i = 0; i < rowCount; i++)
            {
                centers[index++] = new Point(x0 + i * (smallDiameter + gapSmall), cy);
            }
        }

        return (smallDiameter, smallFont, centers);
    }

    private static Point Lerp(Point a, Point b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    private static Point CubicPoint(Point p0, Point c1, Point c2, Point p3, double t)
    {
        var mt = 1 - t;
        var a = mt * mt * mt;
        var b = 3 * mt * mt * t;
        var c = 3 * mt * t * t;
        var d = t * t * t;
        return new Point(a * p0.X + b * c1.X + c * c2.X + d * p3.X, a * p0.Y + b * c1.Y + c * c2.Y + d * p3.Y);
    }

    private static Point QuadPoint(Point p0, Point ctrl, Point p1, double t)
    {
        var mt = 1 - t;
        return new Point(mt * mt * p0.X + 2 * mt * t * ctrl.X + t * t * p1.X, mt * mt * p0.Y + 2 * mt * t * ctrl.Y + t * t * p1.Y);
    }

    private static double Smooth(double s)
    {
        var c = Math.Max(0, Math.Min(1, s));
        return c * c * (3 - 2 * c);
    }

    private static double EaseOutCubic(double s)
    {
        var c = Math.Max(0, Math.Min(1, s));
        var inv = 1 - c;
        return 1 - inv * inv * inv;
    }

    private sealed class DrawPath
    {
        public Point Start;
        public Point GateIn;
        public Point GateOut;
        public Point Slot;
        public Point ApproachC1;
        public Point ApproachC2;
        public Point FallCtrl;
        public double DrumDiameter;
        public double DrumFont;
        public double TrayDiameter;
        public double TrayFont;
        public double StartAngle;

        public Point PointAt(double p)
        {
            var t = p * DrawMilliseconds;
            if (t < ApproachMilliseconds)
            {
                return CubicPoint(Start, ApproachC1, ApproachC2, GateIn, Smooth(t / ApproachMilliseconds));
            }

            if (t < ApproachMilliseconds + PopMilliseconds)
            {
                return Lerp(GateIn, GateOut, EaseOutCubic((t - ApproachMilliseconds) / PopMilliseconds));
            }

            return QuadPoint(GateOut, FallCtrl, Slot, Smooth((t - ApproachMilliseconds - PopMilliseconds) / FallMilliseconds));
        }

        public double DiameterAt(double p)
        {
            var t = p * DrawMilliseconds;
            if (t < ApproachMilliseconds)
            {
                return DrumDiameter * (1 + 0.10 * Smooth(t / ApproachMilliseconds));
            }

            if (t < ApproachMilliseconds + PopMilliseconds)
            {
                return DrumDiameter * (1.10 - 0.02 * EaseOutCubic((t - ApproachMilliseconds) / PopMilliseconds));
            }

            var e = Smooth((t - ApproachMilliseconds - PopMilliseconds) / FallMilliseconds);
            return DrumDiameter * 1.08 + (TrayDiameter - DrumDiameter * 1.08) * e;
        }

        public double FontAt(double p)
        {
            var t = p * DrawMilliseconds;
            if (t < ApproachMilliseconds + PopMilliseconds)
            {
                return DrumFont * DiameterAt(p) / DrumDiameter;
            }

            var e = Smooth((t - ApproachMilliseconds - PopMilliseconds) / FallMilliseconds);
            return DrumFont * 1.08 + (TrayFont - DrumFont * 1.08) * e;
        }

        public double AngleAt(double p) => StartAngle + (360 - StartAngle) * Smooth(p);
    }

    private sealed class BallFlight
    {
        public BallFlight(BallBadge badge, double delay, double duration, Func<double, Point> path, Func<double, double> diameter, Func<double, double> fontSize, Func<double, double> angle, Func<double, double> glow, Action? completed, bool keepOnLand)
        {
            Badge = badge;
            Delay = delay;
            Duration = duration;
            Path = path;
            Diameter = diameter;
            FontSize = fontSize;
            Angle = angle;
            Glow = glow;
            Completed = completed;
            KeepOnLand = keepOnLand;
        }

        public BallBadge Badge { get; }
        public double Delay { get; }
        public double Duration { get; }
        public Func<double, Point> Path { get; }
        public Func<double, double> Diameter { get; }
        public Func<double, double> FontSize { get; }
        public Func<double, double> Angle { get; }
        public Func<double, double> Glow { get; }
        public Action? Completed { get; }
        public bool KeepOnLand { get; }
    }

    private static void AnimateRowIn(UIElement element)
    {
        var translate = new TranslateTransform(0, -6);
        element.RenderTransform = translate;
        element.Opacity = 0;
        var duration = TimeSpan.FromMilliseconds(180);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6, 0, duration) { EasingFunction = ease });
    }

    // ---------- 小提示 ----------

    private void ShowError(string message)
    {
        _hint.Text = message;
        _hint.Foreground = _danger;
    }

    private void ShowDefaultHint()
    {
        _hint.Text = DefaultHint;
        _hint.Foreground = _faint;
    }

    // ---------- 样式 ----------

    private Style BuildRowStyle()
    {
        var style = new Style(typeof(Border));
        style.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Border.CornerRadiusProperty, new CornerRadius(8)));
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, _hover));
        style.Triggers.Add(hover);
        return style;
    }

    private Style BuildHeaderButtonStyle(bool active)
    {
        var background = active ? _accent : _accentSoft;
        var border = active ? _accent : _accentLine;
        var hoverBackground = active ? _accentHover : _accentChip;
        var hoverBorder = active ? _accentHover : _accent;
        var pressedBackground = active ? _accentPressed : _accentLine;

        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(ForegroundProperty, active ? Brushes.White : _accentText));
        style.Setters.Add(new Setter(BackgroundProperty, background));
        style.Setters.Add(new Setter(BorderBrushProperty, border));
        style.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(PaddingProperty, new Thickness(12, 0, 12, 0)));
        style.Setters.Add(new Setter(HeightProperty, 32d));
        style.Setters.Add(new Setter(FocusableProperty, false));
        style.Setters.Add(new Setter(FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
        if (active && _accent is SolidColorBrush accentBrush)
        {
            style.Setters.Add(new Setter(EffectProperty, new DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 3,
                Direction = 270,
                Opacity = 0.28,
                Color = accentBrush.Color,
                RenderingBias = RenderingBias.Performance
            }));
        }

        var template = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(PaddingProperty));
        bd.AppendChild(presenter);
        template.VisualTree = bd;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBackground, "Bd"));
        hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, hoverBorder, "Bd"));
        template.Triggers.Add(hoverTrigger);

        var pressedTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, pressedBackground, "Bd"));
        template.Triggers.Add(pressedTrigger);

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(OpacityProperty, 0.5));
        template.Triggers.Add(disabledTrigger);

        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private Style BuildSpinStyle()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(ForegroundProperty, Brushes.White));
        style.Setters.Add(new Setter(BackgroundProperty, _accent));
        style.Setters.Add(new Setter(FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        style.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(FocusableProperty, false));

        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(21));
        border.SetValue(UIElement.RenderTransformOriginProperty, new Point(0.5, 0.5));
        border.SetValue(UIElement.RenderTransformProperty, new ScaleTransform(1, 1));
        var accentColor = (_accent as SolidColorBrush)?.Color ?? Color.FromRgb(0x2F, 0x6F, 0xEB);
        border.SetValue(UIElement.EffectProperty, new DropShadowEffect
        {
            BlurRadius = 16,
            ShadowDepth = 5,
            Direction = 270,
            Opacity = 0.30,
            Color = accentColor,
            RenderingBias = RenderingBias.Performance
        });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;

        var hover = new MultiTrigger
        {
            Conditions =
            {
                new System.Windows.Condition(UIElement.IsMouseOverProperty, true),
                new System.Windows.Condition(UIElement.IsEnabledProperty, true)
            }
        };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, _accentHover, "Bd"));
        hover.EnterActions.Add(ScaleAction("Bd", 1.04, 180));
        hover.ExitActions.Add(ScaleAction("Bd", 1.0, 160));
        template.Triggers.Add(hover);

        var pressed = new MultiTrigger
        {
            Conditions =
            {
                new System.Windows.Condition(ButtonBase.IsPressedProperty, true),
                new System.Windows.Condition(UIElement.IsEnabledProperty, true)
            }
        };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, _accentPressed, "Bd"));
        pressed.EnterActions.Add(ScaleAction("Bd", 0.96, 70));
        pressed.ExitActions.Add(ScaleAction("Bd", 1.0, 140));
        template.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Border.BackgroundProperty, _disabledAccent, "Bd"));
        disabled.Setters.Add(new Setter(UIElement.EffectProperty, null, "Bd"));
        disabled.Setters.Add(new Setter(CursorProperty, Cursors.Arrow));
        template.Triggers.Add(disabled);

        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private Style BuildModeOptionStyle(bool selected)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(ForegroundProperty, selected ? _accentText : _muted));
        style.Setters.Add(new Setter(BackgroundProperty, selected ? _surface : Brushes.Transparent));
        style.Setters.Add(new Setter(FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        style.Setters.Add(new Setter(FontSizeProperty, 11.5));
        style.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(HeightProperty, 28d));
        style.Setters.Add(new Setter(PaddingProperty, new Thickness(11, 0, 11, 0)));
        style.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(FocusableProperty, false));

        var template = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        if (selected)
        {
            bd.SetValue(UIElement.EffectProperty, new DropShadowEffect
            {
                BlurRadius = 4,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.18,
                Color = Color.FromRgb(0x10, 0x18, 0x28),
                RenderingBias = RenderingBias.Performance
            });
        }

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(PaddingProperty));
        bd.AppendChild(presenter);
        template.VisualTree = bd;

        if (!selected)
        {
            var hover = new MultiTrigger
            {
                Conditions =
                {
                    new System.Windows.Condition(UIElement.IsMouseOverProperty, true),
                    new System.Windows.Condition(UIElement.IsEnabledProperty, true)
                }
            };
            hover.Setters.Add(new Setter(ForegroundProperty, _text));
            template.Triggers.Add(hover);
        }

        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private static BeginStoryboard ScaleAction(string targetName, double to, int milliseconds)
    {
        var storyboard = new Storyboard();
        foreach (var path in new[] { "(UIElement.RenderTransform).(ScaleTransform.ScaleX)", "(UIElement.RenderTransform).(ScaleTransform.ScaleY)" })
        {
            var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTargetName(animation, targetName);
            Storyboard.SetTargetProperty(animation, new PropertyPath(path));
            storyboard.Children.Add(animation);
        }

        return new BeginStoryboard { Storyboard = storyboard };
    }

    private Style BuildLinkButtonStyle()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(ForegroundProperty, _muted));
        style.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 0, 8, 0)));
        style.Setters.Add(new Setter(HeightProperty, 28d));
        style.Setters.Add(new Setter(FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(FocusableProperty, false));

        var template = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(PaddingProperty));
        bd.AppendChild(presenter);
        template.VisualTree = bd;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, _dangerSoft, "Bd"));
        hover.Setters.Add(new Setter(ForegroundProperty, _danger));
        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, _dangerLine, "Bd"));
        template.Triggers.Add(pressed);

        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private Button BuildLinkButton(string glyph, string text, string automationId, RoutedEventHandler onClick)
    {
        var button = new Button { Style = _linkButtonStyle };
        var stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        var glyphBlock = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        var label = new TextBlock
        {
            Text = text,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        BindForeground(glyphBlock);
        BindForeground(label);
        stack.Children.Add(glyphBlock);
        stack.Children.Add(label);
        button.Content = stack;
        button.Click += onClick;
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, text);
        return button;
    }

    private static void BindForeground(TextBlock block)
    {
        block.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
        });
    }

    private Style BuildSmallButtonStyle(bool danger)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(ForegroundProperty, danger ? Brushes.White : _muted));
        style.Setters.Add(new Setter(BackgroundProperty, danger ? _danger : _surface));
        style.Setters.Add(new Setter(BorderBrushProperty, danger ? _danger : _dangerLine));
        style.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(PaddingProperty, new Thickness(10, 0, 10, 0)));
        style.Setters.Add(new Setter(HeightProperty, 26d));
        style.Setters.Add(new Setter(FontSizeProperty, 11d));
        style.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(FocusableProperty, false));

        var template = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(PaddingProperty));
        bd.AppendChild(presenter);
        template.VisualTree = bd;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        if (danger)
        {
            hover.Setters.Add(new Setter(OpacityProperty, 0.88));
        }
        else
        {
            hover.Setters.Add(new Setter(Border.BackgroundProperty, _hover, "Bd"));
        }

        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        if (danger)
        {
            pressed.Setters.Add(new Setter(OpacityProperty, 0.78));
        }
        else
        {
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, _chip, "Bd"));
        }

        template.Triggers.Add(pressed);

        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private Button BuildSmallButton(string text, bool danger, string automationId, RoutedEventHandler onClick)
    {
        var button = new Button
        {
            Content = text,
            Style = danger ? _dangerButtonStyle : _smallButtonStyle
        };
        button.Click += onClick;
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, text);
        return button;
    }

    private static Brush BuildDrumShadowBrush()
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        var ink = Color.FromRgb(0x10, 0x18, 0x28);
        brush.GradientStops.Add(new GradientStop(WithAlpha(ink, 0x24), 0.0));
        brush.GradientStops.Add(new GradientStop(WithAlpha(ink, 0x24), 0.78));
        brush.GradientStops.Add(new GradientStop(WithAlpha(ink, 0x18), 0.86));
        brush.GradientStops.Add(new GradientStop(WithAlpha(ink, 0x0A), 0.94));
        brush.GradientStops.Add(new GradientStop(WithAlpha(ink, 0x00), 1.0));
        brush.Freeze();
        return brush;
    }

    private Brush BuildHaloBrush()
    {
        var accent = (_accent as SolidColorBrush)?.Color ?? Color.FromRgb(0x2F, 0x6F, 0xEB);
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        brush.GradientStops.Add(new GradientStop(WithAlpha(accent, 0x33), 0.0));
        brush.GradientStops.Add(new GradientStop(WithAlpha(accent, 0x21), 0.48));
        brush.GradientStops.Add(new GradientStop(WithAlpha(accent, 0x0F), 0.68));
        brush.GradientStops.Add(new GradientStop(WithAlpha(accent, 0x00), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Brush Blend(Brush foreground, Brush background, double amount)
    {
        var fg = (foreground as SolidColorBrush)?.Color ?? Brushes.RoyalBlue.Color;
        var bg = (background as SolidColorBrush)?.Color ?? Colors.White;
        byte Mix(byte a, byte b) => (byte)Math.Round(a * amount + b * (1 - amount));
        var brush = new SolidColorBrush(Color.FromArgb(255, Mix(fg.R, bg.R), Mix(fg.G, bg.G), Mix(fg.B, bg.B)));
        brush.Freeze();
        return brush;
    }

    private Brush Brush(string key, Brush fallback) => _context.Theme[key] as Brush ?? fallback;
}
