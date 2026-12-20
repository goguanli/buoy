using System;
using System.Text;
using System.Windows;

namespace Buoy.App.Platform;

/// <summary>判断光标是否落在真实桌面（Progman/WorkerW/桌面图标层）上，供拖出生成桌面便签使用。</summary>
internal static class DesktopHitTest
{
    public static bool TryGetPoint(out Point screenPoint)
    {
        screenPoint = default;
        if (!NativeMethods.GetCursorPos(out var raw))
        {
            return false;
        }

        screenPoint = new Point(raw.X, raw.Y);
        var hwnd = NativeMethods.WindowFromPoint(raw);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var root = NativeMethods.GetAncestor(hwnd, NativeMethods.GaRoot);
        if (root == IntPtr.Zero)
        {
            root = hwnd;
        }

        var name = new StringBuilder(64);
        if (NativeMethods.GetClassName(root, name, name.Capacity) == 0)
        {
            return false;
        }

        return name.ToString() is "Progman" or "WorkerW" or "SysListView32";
    }
}
