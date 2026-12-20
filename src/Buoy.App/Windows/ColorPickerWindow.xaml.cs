using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.App.Services;
using Buoy.App.ViewModels;

namespace Buoy.App.Windows;

/// <summary>
/// 统一取色窗：色盘 + HEX 输入，供卡片、人物、文件柜、泳道、主题色与富文本共用。
/// </summary>
public partial class ColorPickerWindow : Window
{
    private const string FallbackColor = "#4C8DFF";

    // 12 个色相 × 4 档浓度：浓 / 亮 / 柔 / 灰
    private static readonly string[][] HueRows =
    [
        ["#D11F1F", "#D1781F", "#D1D11F", "#78D11F", "#1FD11F", "#1FD178", "#1FD1D1", "#1F78D1", "#1F1FD1", "#781FD1", "#D11FD1", "#D11F78"],
        ["#F24949", "#F29D49", "#F2F249", "#9DF249", "#49F249", "#49F29D", "#49F2F2", "#499DF2", "#4949F2", "#9D49F2", "#F249F2", "#F2499D"],
        ["#FF8080", "#FFBF80", "#FFFF80", "#BFFF80", "#80FF80", "#80FFBF", "#80FFFF", "#80BFFF", "#8080FF", "#BF80FF", "#FF80FF", "#FF80BF"],
        ["#DB9E9E", "#DBBD9E", "#DBDB9E", "#BDDB9E", "#9EDB9E", "#9EDBBD", "#9EDBDB", "#9EBDDB", "#9E9EDB", "#BD9EDB", "#DB9EDB", "#DB9EBD"]
    ];

    private static readonly string[] NeutralColors =
    [
        "#334155", "#64748B", "#7F8EA6", "#94A3B8", "#B9C4D2", "#D5DDE7", "#8A6A5C", "#5B7C74"
    ];

    private static readonly SolidColorBrush SelectedRing = MakeBrush("#FF3B7BEA");
    private static readonly SolidColorBrush DefaultRing = MakeBrush("#331B2430");

    private readonly ColorPickerOptions _options;
    private readonly List<(Border Swatch, string Hex)> _swatches = [];
    private string _selected;
    private bool _ready;
    private bool _syncing;

    public ColorPickerWindow(string? initial, ColorPickerOptions? options = null)
    {
        InitializeComponent();
        _options = options ?? new ColorPickerOptions();
        _selected = ThemeColor.TryParseHex(initial, out var color)
            ? ThemeColor.Normalize(color)
            : FallbackColor;

        Title = _options.Title;
        HeaderTitle.Text = _options.Title;
        HeaderSubtitle.Text = _options.Subtitle;
        PreviewTitle.Text = _options.PreviewTitle;
        PreviewSubtitle.Text = _options.PreviewSubtitle;
        PreviewAvatarText.Text = _options.PreviewGlyph;
        ResetButton.Visibility = _options.ShowReset ? Visibility.Visible : Visibility.Collapsed;
        ResetButton.Content = _options.ResetLabel;
        if (_options.SolidPreview)
        {
            ConfigureSolidPreview();
        }

        BuildPalette();
        HexBox.Text = _selected;
        _ready = true;
        UpdatePreview(notify: false);
        UpdateSelection();
    }

    public string? SelectedColor { get; private set; }

    private static SolidColorBrush MakeBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void ConfigureSolidPreview()
    {
        PreviewCard.BorderThickness = new Thickness(0);
        PreviewAvatar.Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        PreviewAvatarText.Foreground = Brushes.White;
        PreviewTitle.Foreground = Brushes.White;
        PreviewSubtitle.Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
        PreviewHex.Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
    }

    private void BuildPalette()
    {
        var ghost = TryFindResource("GhostButton") as Style;
        foreach (var row in HueRows)
        {
            foreach (var hex in row)
            {
                HuePanel.Children.Add(CreateSwatch(ghost, hex));
            }
        }

        foreach (var hex in NeutralColors)
        {
            NeutralPanel.Children.Add(CreateSwatch(ghost, hex));
        }
    }

    private Button CreateSwatch(Style? ghost, string hex)
    {
        var swatch = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(5),
            Background = UiPalette.Get(hex),
            BorderBrush = DefaultRing,
            BorderThickness = new Thickness(1)
        };
        var button = new Button
        {
            Style = ghost,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(1),
            Focusable = false,
            ToolTip = hex,
            Tag = hex,
            Content = swatch
        };
        button.Click += Swatch_Click;
        _swatches.Add((swatch, hex));
        return button;
    }

    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string hex })
        {
            return;
        }

        _selected = hex;
        _syncing = true;
        HexBox.Text = hex;
        _syncing = false;
        ApplySelection();
    }

    private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _syncing)
        {
            return;
        }

        var text = HexBox.Text.Trim();
        if (ThemeColor.TryParseHex(text, out var color))
        {
            _selected = ThemeColor.Normalize(color);
            ApplySelection();
            return;
        }

        DoneButton.IsEnabled = false;
        TransformHint.Visibility = Visibility.Collapsed;
        if (text.Length >= 6)
        {
            ShowHexError();
        }
        else
        {
            ClearHexError();
        }
    }

    private void ApplySelection()
    {
        ClearHexError();
        DoneButton.IsEnabled = true;
        UpdatePreview(notify: true);
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        foreach (var (swatch, hex) in _swatches)
        {
            var selected = string.Equals(hex, _selected, StringComparison.OrdinalIgnoreCase);
            swatch.BorderBrush = selected ? SelectedRing : DefaultRing;
            swatch.BorderThickness = new Thickness(selected ? 2 : 1);
        }
    }

    private void UpdatePreview(bool notify)
    {
        if (!ThemeColor.TryParseHex(_selected, out var color))
        {
            return;
        }

        var hex = ThemeColor.Normalize(color);
        var effective = _options.Transform?.Invoke(color) ?? color;
        var effectiveHex = ThemeColor.Normalize(effective);

        if (_options.SolidPreview)
        {
            PreviewCard.Background = UiPalette.Get(effectiveHex);
        }
        else
        {
            var surface = (FindResource("SurfaceBrush") as SolidColorBrush)?.Color ?? Colors.White;
            PreviewCard.Background = UiPalette.TintOn(effectiveHex, 0x1F, surface);
            PreviewCard.BorderBrush = UiPalette.TintOn(effectiveHex, 0x8C, surface);
            PreviewAvatar.Background = UiPalette.TintOn(effectiveHex, 0x38, surface);
            PreviewAvatarText.Foreground = UiPalette.Get(ThemeColor.Normalize(ThemeColor.Darken(effective, 0.72)));
        }

        PreviewHex.Text = hex;

        if (_options.ShowReadabilityHint && !string.Equals(hex, effectiveHex, StringComparison.OrdinalIgnoreCase))
        {
            TransformHint.Text = $"浅色会压暗以保证白字可读，实际使用 {effectiveHex}";
            TransformHint.Visibility = Visibility.Visible;
        }
        else
        {
            TransformHint.Visibility = Visibility.Collapsed;
        }

        if (notify)
        {
            _options.Preview?.Invoke(hex);
        }
    }

    private void ShowHexError()
    {
        HexHint.Visibility = Visibility.Visible;
        HexBox.BorderBrush = (Brush)FindResource("DangerBrush");
    }

    private void ClearHexError()
    {
        HexHint.Visibility = Visibility.Collapsed;
        HexBox.ClearValue(Control.BorderBrushProperty);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _selected = ThemeColor.NormalizeOrDefault(_options.ResetColor);
        _syncing = true;
        HexBox.Text = _selected;
        _syncing = false;
        ApplySelection();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        if (!DoneButton.IsEnabled)
        {
            return;
        }

        SelectedColor = _selected;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
        }
        else if (e.Key == Key.Enter && DoneButton.IsEnabled)
        {
            Done_Click(sender, e);
        }
    }
}

/// <summary>
/// 取色窗的文案与行为配置；默认值即卡片颜色场景。
/// </summary>
public sealed class ColorPickerOptions
{
    public string Title { get; init; } = "选择颜色";

    public string Subtitle { get; init; } = "在色盘里点选，或直接输入 #RRGGBB";

    public string PreviewTitle { get; init; } = "颜色预览";

    public string PreviewSubtitle { get; init; } = "";

    public string PreviewGlyph { get; init; } = "浮";

    /// <summary>纯色预览（主题色按钮），默认是同色浅底的卡片预览。</summary>
    public bool SolidPreview { get; init; }

    public bool ShowReset { get; init; }

    public string ResetLabel { get; init; } = "恢复默认";

    public string ResetColor { get; init; } = "";

    /// <summary>颜色过亮时提示会被压暗（主题色用）。</summary>
    public bool ShowReadabilityHint { get; init; }

    /// <summary>预览与实际生效颜色的换算，例如 ThemeColor.EnsureReadable。</summary>
    public Func<Color, Color>? Transform { get; init; }

    /// <summary>每次选色变化时回调（HEX），用于实时预览；取消或关闭不额外回调。</summary>
    public Action<string>? Preview { get; init; }
}
