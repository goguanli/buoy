using System;
using System.Globalization;
using System.Windows.Media;

namespace Buoy.App.Services;

/// <summary>
/// 主题色计算：解析、混合、压暗、亮度。全部是纯函数，便于单元测试。
/// </summary>
public static class ThemeColor
{
    public const string DefaultAccent = "#2F6FEB";

    public static bool TryParseHex(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith('#') || value.StartsWith('＃'))
        {
            value = value[1..];
        }

        if (value.Length != 6 ||
            !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return false;
        }

        color = Color.FromRgb(
            (byte)((rgb >> 16) & 0xFF),
            (byte)((rgb >> 8) & 0xFF),
            (byte)(rgb & 0xFF));
        return true;
    }

    public static string Normalize(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    public static string NormalizeOrDefault(string? hex) =>
        TryParseHex(hex, out var color) ? Normalize(color) : DefaultAccent;

    /// <summary>把 b 叠加到 a 上，weightA 是 a 的权重。</summary>
    public static Color Blend(Color a, Color b, double weightA)
    {
        var weight = Math.Clamp(weightA, 0, 1);
        return Color.FromRgb(
            Mix(a.R, b.R, weight),
            Mix(a.G, b.G, weight),
            Mix(a.B, b.B, weight));
    }

    public static Color Darken(Color color, double keep) => Scale(color, Math.Clamp(keep, 0, 1));

    public static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    public static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            var v = value / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    public static double ContrastWithWhite(Color color) => 1.05 / (Luminance(color) + 0.05);

    /// <summary>
    /// 白字按钮压在主题色上，过亮的颜色先按 HSL 降低亮度，避免看不清。
    /// </summary>
    public static Color EnsureReadable(Color color, double maxLuminance = 0.34)
    {
        if (Luminance(color) <= maxLuminance)
        {
            return color;
        }

        var (hue, saturation, lightness) = ToHsl(color);
        var adjusted = color;
        while (lightness > 0.18)
        {
            lightness = Math.Max(0, lightness - 0.02);
            adjusted = FromHsl(hue, saturation, lightness);
            if (Luminance(adjusted) <= maxLuminance)
            {
                break;
            }
        }

        return adjusted;
    }

    private static byte Mix(byte a, byte b, double weightA) =>
        (byte)Math.Round(a * weightA + b * (1 - weightA));

    private static Color Scale(Color color, double keep) => Color.FromRgb(
        (byte)Math.Round(color.R * keep),
        (byte)Math.Round(color.G * keep),
        (byte)Math.Round(color.B * keep));

    private static (double Hue, double Saturation, double Lightness) ToHsl(Color color)
    {
        double r = color.R / 255.0;
        double g = color.G / 255.0;
        double b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;

        if (Math.Abs(max - min) < 0.00001)
        {
            return (0, 0, lightness);
        }

        var delta = max - min;
        var saturation = lightness > 0.5 ? delta / (2 - max - min) : delta / (max + min);
        double hue;
        if (max == r)
        {
            hue = (g - b) / delta + (g < b ? 6 : 0);
        }
        else if (max == g)
        {
            hue = (b - r) / delta + 2;
        }
        else
        {
            hue = (r - g) / delta + 4;
        }

        return (hue / 6, saturation, lightness);
    }

    private static Color FromHsl(double hue, double saturation, double lightness)
    {
        if (saturation <= 0.00001)
        {
            var gray = (byte)Math.Round(lightness * 255);
            return Color.FromRgb(gray, gray, gray);
        }

        var q = lightness < 0.5
            ? lightness * (1 + saturation)
            : lightness + saturation - lightness * saturation;
        var p = 2 * lightness - q;

        static double Component(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }

        return Color.FromRgb(
            (byte)Math.Round(Component(p, q, hue + 1.0 / 3) * 255),
            (byte)Math.Round(Component(p, q, hue) * 255),
            (byte)Math.Round(Component(p, q, hue - 1.0 / 3) * 255));
    }
}
