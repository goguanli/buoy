using System;
using System.Text;
using System.Windows.Input;

namespace Buoy.App.Platform;

/// <summary>
/// 全局快捷键组合：修饰键 + 虚拟键。文本形式如 “Alt+Space”。
/// </summary>
public readonly record struct HotKeyGesture(uint Modifiers, uint VirtualKey)
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint NoRepeat = 0x4000;

    /// <summary>默认 Alt + Space。</summary>
    public static HotKeyGesture Default { get; } = new(ModAlt, 0x20);

    /// <summary>截图默认 Ctrl + Alt + A。</summary>
    public static HotKeyGesture ShotDefault { get; } = new(ModControl | ModAlt, 0x41);

    /// <summary>旧版本默认的 Ctrl + Alt + B，用于把升级前落盘的旧默认值换成新默认。</summary>
    public static HotKeyGesture LegacyDefault { get; } = new(ModControl | ModAlt, 0x42);

    public static bool TryCreate(Key key, ModifierKeys modifiers, out HotKeyGesture gesture)
    {
        gesture = default;
        if (key is Key.None or Key.System or Key.Escape || IsModifier(key))
        {
            return false;
        }

        var mods = 0u;
        if ((modifiers & ModifierKeys.Control) != 0)
        {
            mods |= ModControl;
        }

        if ((modifiers & ModifierKeys.Alt) != 0)
        {
            mods |= ModAlt;
        }

        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            mods |= ModShift;
        }

        if ((modifiers & ModifierKeys.Windows) != 0)
        {
            mods |= ModWin;
        }

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (mods == 0 || virtualKey == 0)
        {
            return false;
        }

        gesture = new HotKeyGesture(mods, virtualKey);
        return true;
    }

    public static bool TryParse(string? text, out HotKeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var mods = 0u;
        var virtualKey = 0u;
        foreach (var part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    mods |= ModControl;
                    break;
                case "alt":
                    mods |= ModAlt;
                    break;
                case "shift":
                    mods |= ModShift;
                    break;
                case "win" or "windows":
                    mods |= ModWin;
                    break;
                default:
                    if (virtualKey != 0)
                    {
                        return false;
                    }

                    var key = KeyFromName(part);
                    if (key == Key.None)
                    {
                        return false;
                    }

                    virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
                    break;
            }
        }

        if (mods == 0 || virtualKey == 0)
        {
            return false;
        }

        gesture = new HotKeyGesture(mods, virtualKey);
        return true;
    }

    public override string ToString()
    {
        var builder = new StringBuilder();
        if ((Modifiers & ModControl) != 0)
        {
            builder.Append("Ctrl+");
        }

        if ((Modifiers & ModAlt) != 0)
        {
            builder.Append("Alt+");
        }

        if ((Modifiers & ModShift) != 0)
        {
            builder.Append("Shift+");
        }

        if ((Modifiers & ModWin) != 0)
        {
            builder.Append("Win+");
        }

        builder.Append(FormatKey(VirtualKey));
        return builder.ToString();
    }

    private static Key KeyFromName(string name)
    {
        if (name.Length == 1 && char.IsDigit(name[0]))
        {
            return (Key)((int)Key.D0 + (name[0] - '0'));
        }

        if (name.Length == 1 && char.IsLetter(name[0]))
        {
            return (Key)((int)Key.A + (char.ToUpperInvariant(name[0]) - 'A'));
        }

        return Enum.TryParse<Key>(name, ignoreCase: true, out var key) && !IsModifier(key)
            ? key
            : Key.None;
    }

    private static string FormatKey(uint virtualKey)
    {
        var key = KeyInterop.KeyFromVirtualKey((int)virtualKey);
        if (key is >= Key.D0 and <= Key.D9)
        {
            return ((char)('0' + ((int)key - (int)Key.D0))).ToString();
        }

        if (key is >= Key.A and <= Key.Z)
        {
            return key.ToString();
        }

        return key == Key.None ? virtualKey.ToString("X2") : key.ToString();
    }

    public static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin;
}
