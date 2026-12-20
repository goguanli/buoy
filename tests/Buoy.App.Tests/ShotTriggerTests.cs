using Buoy.App.Platform;

namespace Buoy.App.Tests;

public class ShotTriggerTests
{
    [Fact]
    public void Default_is_mouse_middle_click()
    {
        Assert.True(ShotTrigger.Default.IsMouseMiddle);
        Assert.Equal("鼠标滚轮单击", ShotTrigger.Default.DisplayText);
        Assert.Equal(ShotTrigger.MouseMiddleSetting, ShotTrigger.Default.Serialize());
    }

    [Fact]
    public void TryParse_accepts_mouse_middle_case_insensitively()
    {
        Assert.True(ShotTrigger.TryParse("MouseMiddle", out var trigger));
        Assert.Equal(ShotTrigger.Default, trigger);
        Assert.True(ShotTrigger.TryParse("  mousemiddle ", out var lower));
        Assert.Equal(ShotTrigger.Default, lower);
    }

    [Fact]
    public void TryParse_keeps_saved_keyboard_hotkey_compatible()
    {
        Assert.True(ShotTrigger.TryParse("Ctrl+Alt+A", out var trigger));
        Assert.False(trigger.IsMouseMiddle);
        Assert.Equal(HotKeyGesture.ShotDefault, trigger.HotKey);
        Assert.Equal("Ctrl + Alt + A", trigger.DisplayText);
        Assert.Equal("Key:Ctrl+Alt+A", trigger.Serialize());
        Assert.True(ShotTrigger.TryParse(trigger.Serialize(), out var roundtrip));
        Assert.Equal(trigger, roundtrip);
    }

    [Fact]
    public void TryParse_accepts_custom_keyboard_hotkey()
    {
        Assert.True(ShotTrigger.TryParse("ctrl + shift + f9", out var trigger));
        Assert.False(trigger.IsMouseMiddle);
        Assert.Equal("Ctrl+Shift+F9", trigger.HotKey.ToString());
        Assert.Equal("Ctrl + Shift + F9", trigger.DisplayText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Middle")]
    [InlineData("Ctrl+")]
    [InlineData("B")]
    [InlineData("Key:")]
    public void TryParse_rejects_invalid_text(string? text)
    {
        Assert.False(ShotTrigger.TryParse(text, out _));
    }

    [Fact]
    public void Resolve_migrates_legacy_default_hotkey_to_mouse_middle()
    {
        var trigger = ShotTrigger.Resolve("Ctrl+Alt+A", out var migrated);
        Assert.True(migrated);
        Assert.Equal(ShotTrigger.Default, trigger);
    }

    [Fact]
    public void Resolve_keeps_custom_and_explicit_keyboard_hotkey()
    {
        var custom = ShotTrigger.Resolve("Ctrl+Shift+S", out var customMigrated);
        Assert.False(customMigrated);
        Assert.False(custom.IsMouseMiddle);
        Assert.Equal("Ctrl+Shift+S", custom.HotKey.ToString());

        var explicitDefault = ShotTrigger.Resolve("Key:Ctrl+Alt+A", out var explicitMigrated);
        Assert.False(explicitMigrated);
        Assert.False(explicitDefault.IsMouseMiddle);
        Assert.Equal(HotKeyGesture.ShotDefault, explicitDefault.HotKey);
    }

    [Fact]
    public void Resolve_defaults_to_mouse_middle_when_missing_or_invalid()
    {
        Assert.Equal(ShotTrigger.Default, ShotTrigger.Resolve(null, out var missingMigrated));
        Assert.False(missingMigrated);

        Assert.Equal(ShotTrigger.Default, ShotTrigger.Resolve("not-a-trigger", out var invalidMigrated));
        Assert.False(invalidMigrated);
    }

    [Fact]
    public void Keyboard_default_is_ctrl_alt_a()
    {
        Assert.False(ShotTrigger.KeyboardDefault.IsMouseMiddle);
        Assert.Equal(HotKeyGesture.ShotDefault, ShotTrigger.KeyboardDefault.HotKey);
        Assert.Equal("Key:Ctrl+Alt+A", ShotTrigger.KeyboardDefault.Serialize());
    }
}
