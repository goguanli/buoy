using Buoy.App.Platform;
using System.Windows.Input;

namespace Buoy.App.Tests;

public class HotKeyGestureTests
{
    [Fact]
    public void Default_formats_as_alt_space()
    {
        Assert.Equal("Alt+Space", HotKeyGesture.Default.ToString());
    }

    [Fact]
    public void TryParse_roundtrips_default()
    {
        Assert.True(HotKeyGesture.TryParse("Alt+Space", out var gesture));
        Assert.Equal(HotKeyGesture.Default, gesture);
    }

    [Fact]
    public void Legacy_default_formats_as_ctrl_alt_b()
    {
        Assert.Equal("Ctrl+Alt+B", HotKeyGesture.LegacyDefault.ToString());
    }

    [Fact]
    public void Shot_default_formats_and_parses_as_ctrl_alt_a()
    {
        Assert.Equal("Ctrl+Alt+A", HotKeyGesture.ShotDefault.ToString());
        Assert.True(HotKeyGesture.TryParse("Ctrl+Alt+A", out var gesture));
        Assert.Equal(HotKeyGesture.ShotDefault, gesture);
        Assert.NotEqual(HotKeyGesture.Default, HotKeyGesture.ShotDefault);
    }

    [Fact]
    public void TryParse_accepts_lowercase_and_spaces()
    {
        Assert.True(HotKeyGesture.TryParse("ctrl + shift + f9", out var gesture));
        Assert.Equal(HotKeyGesture.ModControl | HotKeyGesture.ModShift, gesture.Modifiers);
        Assert.Equal("Ctrl+Shift+F9", gesture.ToString());
    }

    [Fact]
    public void TryParse_formats_digits_without_prefix()
    {
        Assert.True(HotKeyGesture.TryParse("Win+1", out var gesture));
        Assert.Equal("Win+1", gesture.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("B")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Alt+")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Space+F1")]
    public void TryParse_rejects_invalid_text(string? text)
    {
        Assert.False(HotKeyGesture.TryParse(text, out _));
    }

    [Fact]
    public void TryCreate_builds_matching_gesture()
    {
        Assert.True(HotKeyGesture.TryCreate(Key.Space, ModifierKeys.Alt, out var gesture));
        Assert.Equal(HotKeyGesture.Default, gesture);
    }

    [Fact]
    public void TryCreate_requires_modifier()
    {
        Assert.False(HotKeyGesture.TryCreate(Key.B, ModifierKeys.None, out _));
    }

    [Fact]
    public void TryCreate_rejects_escape_and_modifier_keys()
    {
        Assert.False(HotKeyGesture.TryCreate(Key.Escape, ModifierKeys.Control, out _));
        Assert.False(HotKeyGesture.TryCreate(Key.LeftCtrl, ModifierKeys.Control, out _));
        Assert.False(HotKeyGesture.TryCreate(Key.None, ModifierKeys.Control, out _));
    }
}
