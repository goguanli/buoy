using System;
using System.Windows;
using System.Windows.Media;
using Buoy.App.ViewModels;
using Buoy.Data;

namespace Buoy.App.Services;

/// <summary>
/// 主题色与液态玻璃：启动时应用，运行中原地替换共享画笔，所有窗口立即跟随。
/// </summary>
public static class ThemeService
{
    public const string AccentKey = "theme.accent";
    public const string GlassKey = "theme.glass";

    public static string AccentHex { get; private set; } = ThemeColor.DefaultAccent;

    public static bool IsGlass { get; private set; }

    public static void Initialize(SettingsRepository settings)
    {
        var stored = settings.Get(AccentKey);
        AccentHex = ThemeColor.TryParseHex(stored, out var color)
            ? ThemeColor.Normalize(color)
            : ThemeColor.DefaultAccent;
        IsGlass = settings.Get(GlassKey) == "1";
        ApplyVisuals();
    }

    /// <summary>立即换色（不写库），用于取色窗实时预览。</summary>
    public static bool TrySetAccent(string? hex)
    {
        if (!ThemeColor.TryParseHex(hex, out var color))
        {
            return false;
        }

        AccentHex = ThemeColor.Normalize(color);
        ApplyVisuals();
        return true;
    }

    public static void PersistAccent(BoardViewModel viewModel) =>
        viewModel.SetSetting(AccentKey, AccentHex);

    /// <summary>换色并持久化，用于设置页色块。</summary>
    public static void SetAccent(BoardViewModel viewModel, string? hex)
    {
        if (TrySetAccent(hex))
        {
            PersistAccent(viewModel);
        }
    }

    public static void SetGlass(BoardViewModel viewModel, bool enabled)
    {
        IsGlass = enabled;
        viewModel.SetSetting(GlassKey, enabled ? "1" : "0");
        ApplyVisuals();
    }

    public static void ApplyVisuals()
    {
        if (Application.Current is null)
        {
            return;
        }

        var raw = ThemeColor.TryParseHex(AccentHex, out var parsed)
            ? parsed
            : Parse(ThemeColor.DefaultAccent);
        var accent = ThemeColor.EnsureReadable(raw);
        var white = Colors.White;

        SetSolid("AccentBrush", accent);
        SetSolid("AccentHoverBrush", ThemeColor.Darken(accent, 0.87));
        SetSolid("AccentPressedBrush", ThemeColor.Darken(accent, 0.75));
        SetSolid("AccentLineBrush", ThemeColor.Blend(accent, white, 0.26));
        SetSolid("AccentChipBrush", ThemeColor.Blend(accent, white, 0.16));
        SetSolid("AccentSoftBrush", ThemeColor.Blend(accent, white, 0.085));
        SetSolid("AccentTextBrush", ThemeColor.Darken(accent, 0.88));

        var windowTop = ThemeColor.Blend(accent, Parse("#F4F6FB"), 0.035);
        var windowBottom = ThemeColor.Blend(accent, Parse("#EBF0F7"), 0.055);
        var windowBase = ThemeColor.Blend(accent, Parse("#F0F3F9"), 0.04);
        var surface = ThemeColor.Blend(accent, white, 0.008);
        var surfaceAlt = ThemeColor.Blend(accent, Parse("#F7F9FC"), 0.025);
        var chip = ThemeColor.Blend(accent, Parse("#EEF2F7"), 0.045);
        var hover = ThemeColor.Blend(accent, Parse("#F0F4F9"), 0.045);
        var track = ThemeColor.Blend(accent, Parse("#E4E9F1"), 0.05);
        var divider = ThemeColor.Blend(accent, Parse("#E9EDF4"), 0.05);
        var hairline = ThemeColor.Blend(accent, Parse("#EEF1F6"), 0.03);
        var borderSoft = ThemeColor.Blend(accent, Parse("#E4EAF2"), 0.05);
        var windowBorder = ThemeColor.Blend(accent, Parse("#DCE3EE"), 0.2);

        if (IsGlass)
        {
            var top = ThemeColor.WithAlpha(ThemeColor.Blend(accent, white, 0.045), 0xEC);
            var bottom = ThemeColor.WithAlpha(ThemeColor.Blend(accent, Parse("#F4F8FF"), 0.03), 0xE2);
            SetBrush("WindowBackgroundBrush", VerticalGradient(top, bottom));
            SetSolid("WindowBrush", ThemeColor.WithAlpha(windowBase, 0xE8));
            SetSolid("SurfaceBrush", ThemeColor.WithAlpha(surface, 0xF2));
            SetSolid("SurfaceAltBrush", ThemeColor.WithAlpha(surfaceAlt, 0xE8));
            SetSolid("PanelBrush", ThemeColor.WithAlpha(surface, 0xEF));
            SetSolid("CardBrush", ThemeColor.WithAlpha(surface, 0xF2));
            SetSolid("CardDoneBrush", ThemeColor.WithAlpha(ThemeColor.Blend(accent, Parse("#F5F7FB"), 0.02), 0xE8));
            SetSolid("SubtleFillBrush", ThemeColor.WithAlpha(surfaceAlt, 0xE6));
            SetSolid("ChipBrush", ThemeColor.WithAlpha(chip, 0xE8));
            SetSolid("HoverBrush", ThemeColor.WithAlpha(hover, 0xF0));
            SetSolid("TrackBrush", ThemeColor.WithAlpha(track, 0xE2));
            SetSolid("DividerBrush", ThemeColor.WithAlpha(divider, 0xC8));
            SetSolid("HairlineBrush", ThemeColor.WithAlpha(hairline, 0xC0));
            SetSolid("BorderSoftBrush", ThemeColor.WithAlpha(borderSoft, 0xD2));
            SetSolid("WindowBorderBrush", ThemeColor.WithAlpha(windowBorder, 0xC8));
            SetSolid("BarSurfaceBrush", ThemeColor.WithAlpha(surface, 0xE2));
            SetSolid("BarHoverBrush", ThemeColor.WithAlpha(surface, 0xF4));
            SetSolid("EmptyCellBrush", ThemeColor.WithAlpha(ThemeColor.Blend(accent, Parse("#F9FBFC"), 0.02), 0xE6));
            SetSolid("EmptyCellBorderBrush", ThemeColor.WithAlpha(ThemeColor.Blend(accent, Parse("#E3E9F2"), 0.05), 0xCC));
            SetBrush("GlassSheenBrush", SheenGradient());
            SetBrush("GlassHighlightBrush", HighlightGradient());
            SetBrush("WindowBorderVisualBrush", HighlightGradient());
            SetBrush("BarBorderVisualBrush", HighlightGradient());
        }
        else
        {
            SetBrush("WindowBackgroundBrush", VerticalGradient(windowTop, windowBottom));
            SetSolid("WindowBrush", windowBase);
            SetSolid("SurfaceBrush", surface);
            SetSolid("SurfaceAltBrush", surfaceAlt);
            SetSolid("PanelBrush", ThemeColor.Blend(accent, white, 0.015));
            SetSolid("CardBrush", surface);
            SetSolid("CardDoneBrush", ThemeColor.Blend(accent, Parse("#F5F7FB"), 0.02));
            SetSolid("SubtleFillBrush", surfaceAlt);
            SetSolid("ChipBrush", chip);
            SetSolid("HoverBrush", hover);
            SetSolid("TrackBrush", track);
            SetSolid("DividerBrush", divider);
            SetSolid("HairlineBrush", hairline);
            SetSolid("BorderSoftBrush", borderSoft);
            SetSolid("WindowBorderBrush", windowBorder);
            SetSolid("BarSurfaceBrush", Parse("#F7FFFFFF"));
            SetSolid("BarHoverBrush", white);
            SetSolid("EmptyCellBrush", ThemeColor.Blend(accent, Parse("#F7F9FC"), 0.02));
            SetSolid("EmptyCellBorderBrush", ThemeColor.Blend(accent, Parse("#E3E9F2"), 0.05));
            SetSolid("GlassSheenBrush", Colors.Transparent);
            SetSolid("GlassHighlightBrush", Colors.Transparent);
            SetSolid("WindowBorderVisualBrush", windowBorder);
            SetSolid("BarBorderVisualBrush", borderSoft);
        }
    }

    private static void SetSolid(string key, Color color)
    {
        var resources = Application.Current.Resources;
        if (resources[key] is SolidColorBrush { IsFrozen: false } brush)
        {
            brush.Color = color;
            return;
        }

        resources[key] = new SolidColorBrush(color);
    }

    private static void SetBrush(string key, Brush brush) =>
        Application.Current!.Resources[key] = brush;

    private static Color Parse(string hex) =>
        ThemeColor.TryParseHex(hex, out var color) ? color : Colors.White;

    private static LinearGradientBrush VerticalGradient(Color top, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(top, 0),
                new GradientStop(bottom, 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush SheenGradient()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), 0.38),
                new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.62),
                new GradientStop(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush HighlightGradient()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF), 0.45),
                new GradientStop(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF), 0.8),
                new GradientStop(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF), 1)
            }
        };
        brush.Freeze();
        return brush;
    }
}
