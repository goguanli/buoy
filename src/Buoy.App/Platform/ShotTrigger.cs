using System;

namespace Buoy.App.Platform;

/// <summary>
/// 截图触发方式：默认鼠标滚轮单击，也兼容既有的键盘组合快捷键。
/// </summary>
public readonly record struct ShotTrigger(bool IsMouseMiddle, HotKeyGesture HotKey)
{
    public const string MouseMiddleSetting = "MouseMiddle";
    private const string KeyboardPrefix = "Key:";

    /// <summary>默认单击鼠标滚轮。</summary>
    public static ShotTrigger Default { get; } = new(true, default);

    /// <summary>键盘触发时的默认组合 Ctrl + Alt + A。</summary>
    public static ShotTrigger KeyboardDefault { get; } = new(false, HotKeyGesture.ShotDefault);

    public static bool TryParse(string? text, out ShotTrigger trigger)
    {
        trigger = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (string.Equals(trimmed, MouseMiddleSetting, StringComparison.OrdinalIgnoreCase))
        {
            trigger = Default;
            return true;
        }

        if (trimmed.StartsWith(KeyboardPrefix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[KeyboardPrefix.Length..].Trim();
        }

        if (HotKeyGesture.TryParse(trimmed, out var gesture))
        {
            trigger = new ShotTrigger(false, gesture);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 读取已保存的设置。旧版本默认的 Ctrl+Alt+A 统一迁到新的默认鼠标滚轮单击，
    /// 但通过当前界面显式保存的键盘组合（带 Key: 前缀）不会被迁移。
    /// </summary>
    public static ShotTrigger Resolve(string? configured, out bool migrated)
    {
        migrated = false;
        if (!TryParse(configured, out var trigger))
        {
            return Default;
        }

        var raw = configured!.Trim();
        if (!trigger.IsMouseMiddle
            && trigger.HotKey == HotKeyGesture.ShotDefault
            && !raw.StartsWith(KeyboardPrefix, StringComparison.OrdinalIgnoreCase))
        {
            migrated = true;
            return Default;
        }

        return trigger;
    }

    public string Serialize() => IsMouseMiddle ? MouseMiddleSetting : KeyboardPrefix + HotKey;

    public string DisplayText => IsMouseMiddle ? "鼠标滚轮单击" : HotKey.ToString().Replace("+", " + ");
}
