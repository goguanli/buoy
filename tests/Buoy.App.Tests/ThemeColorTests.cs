using System.Windows.Media;
using Buoy.App.Services;

namespace Buoy.App.Tests;

public class ThemeColorTests
{
    [Theory]
    [InlineData("#2F6FEB")]
    [InlineData("2f6feb")]
    [InlineData("  #2F6FEB  ")]
    [InlineData("＃2F6FEB")]
    public void TryParseHex_AcceptsSixDigitForms(string text)
    {
        Assert.True(ThemeColor.TryParseHex(text, out var color));
        Assert.Equal(0x2F, color.R);
        Assert.Equal(0x6F, color.G);
        Assert.Equal(0xEB, color.B);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#2F6FE")]
    [InlineData("#2F6FEB0")]
    [InlineData("#GGGGGG")]
    [InlineData("blue")]
    public void TryParseHex_RejectsInvalidForms(string? text)
    {
        Assert.False(ThemeColor.TryParseHex(text, out _));
    }

    [Fact]
    public void Normalize_ProducesUpperHexWithHash()
    {
        var color = Color.FromRgb(0x2F, 0x6F, 0xEB);
        Assert.Equal("#2F6FEB", ThemeColor.Normalize(color));
        Assert.Equal(ThemeColor.DefaultAccent, ThemeColor.NormalizeOrDefault("nope"));
    }

    [Fact]
    public void Blend_MixesChannelsByWeight()
    {
        var mixed = ThemeColor.Blend(Colors.White, Colors.Black, 0.5);
        Assert.Equal(128, mixed.R);
        Assert.Equal(128, mixed.G);
        Assert.Equal(128, mixed.B);
    }

    [Fact]
    public void EnsureReadable_KeepsPresetColors()
    {
        foreach (var hex in new[] { "#2F6FEB", "#0F9B8E", "#23945A", "#7357E8", "#D9497F", "#D98324", "#E05252", "#51607A" })
        {
            Assert.True(ThemeColor.TryParseHex(hex, out var color));
            var readable = ThemeColor.EnsureReadable(color);
            Assert.Equal(color, readable);
            Assert.True(ThemeColor.Luminance(readable) <= 0.341);
            Assert.True(ThemeColor.ContrastWithWhite(readable) > 2.5);
        }
    }

    [Fact]
    public void EnsureReadable_DarkensLightColors_ButKeepsHue()
    {
        Assert.True(ThemeColor.TryParseHex("#FFE066", out var yellow));
        var readable = ThemeColor.EnsureReadable(yellow);

        Assert.True(ThemeColor.Luminance(readable) <= 0.341);
        Assert.True(readable.R > readable.G);
        Assert.True(readable.G > readable.B);
        Assert.NotEqual(yellow, readable);
    }

    [Fact]
    public void WithAlpha_PreservesRgb()
    {
        Assert.True(ThemeColor.TryParseHex("#51607A", out var color));
        var translucent = ThemeColor.WithAlpha(color, 0xE8);

        Assert.Equal(0xE8, translucent.A);
        Assert.Equal(color.R, translucent.R);
        Assert.Equal(color.G, translucent.G);
        Assert.Equal(color.B, translucent.B);
    }
}
