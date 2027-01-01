using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Buoy.App.Platform;

namespace Buoy.App.Services;

/// <summary>
/// 托盘图标用固定 GUID 注册：Windows 默认按 exe 路径分别记忆托盘图标，
/// 换路径/换版本后旧图标会留在“隐藏的图标”里越积越多；固定 GUID 始终复用同一个槽位。
/// </summary>
public sealed class TrayService : IDisposable
{
    private const int WmTrayCallback = 0x0400 + 1001;
    private const int WmNull = 0x0000;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;

    private const int NimAdd = 0x00000000;
    private const int NimDelete = 0x00000002;
    private const int NifMessage = 0x00000001;
    private const int NifIcon = 0x00000002;
    private const int NifTip = 0x00000004;
    private const int NifGuid = 0x00000020;

    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;

    private const int CmdOpenPanel = 1;
    private const int CmdToggleBar = 2;
    private const int CmdExit = 3;

    private static readonly Guid IconGuid = new("3E1C6B52-9A47-4D2E-B1F8-6C0A5D9E4B73");
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    private readonly TrayWindow _window;
    private readonly Icon _icon;
    private bool _added;
    private bool _disposed;

    public TrayService()
    {
        _icon = LoadAppIcon();
        _window = new TrayWindow(this);
        AddIcon();
    }

    public event EventHandler? OpenPanelRequested;
    public event EventHandler? ToggleBarRequested;
    public event EventHandler? ExitRequested;

    /// <summary>托盘第二项的文字，随驻留形态变化：显示 / 隐藏边条、显示 / 隐藏桌宠。</summary>
    public string ToggleLabel { get; set; } = "显示 / 隐藏边条";

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_added)
        {
            var data = CreateData();
            Shell_NotifyIcon(NimDelete, ref data);
            _added = false;
        }

        _window.DestroyHandle();
        _icon.Dispose();
    }

    private void AddIcon()
    {
        var data = CreateData();
        if (Shell_NotifyIcon(NimAdd, ref data))
        {
            _added = true;
            return;
        }

        // 进程被强杀时同 GUID 的旧图标可能还挂在系统里，先清掉再注册一次
        Shell_NotifyIcon(NimDelete, ref data);
        _added = Shell_NotifyIcon(NimAdd, ref data);
    }

    private NotifyIconData CreateData() => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = _window.Handle,
        uID = 0,
        uFlags = NifMessage | NifIcon | NifTip | NifGuid,
        uCallbackMessage = WmTrayCallback,
        hIcon = _icon.Handle,
        szTip = "小浮标",
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
        guidItem = IconGuid
    };

    private bool HandleMessage(int message, IntPtr lParam)
    {
        if (unchecked((uint)message) == TaskbarCreated)
        {
            if (!_disposed)
            {
                AddIcon();
            }

            return true;
        }

        if (message != WmTrayCallback)
        {
            return false;
        }

        switch (unchecked((int)lParam.ToInt64()))
        {
            case WmLButtonDblClk:
                OpenPanelRequested?.Invoke(this, EventArgs.Empty);
                break;
            case WmRButtonUp:
            case WmContextMenu:
                ShowMenu();
                break;
        }

        return true;
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            AppendMenu(menu, MfString, CmdOpenPanel, "打开看板");
            AppendMenu(menu, MfString, CmdToggleBar, ToggleLabel);
            AppendMenu(menu, MfSeparator, 0, null);
            AppendMenu(menu, MfString, CmdExit, "退出小浮标");

            if (!NativeMethods.GetCursorPos(out var point))
            {
                return;
            }

            NativeMethods.SetForegroundWindow(_window.Handle);
            var command = TrackPopupMenuEx(
                menu,
                TpmRightButton | TpmReturnCmd,
                point.X,
                point.Y,
                _window.Handle,
                IntPtr.Zero);
            PostMessage(_window.Handle, WmNull, IntPtr.Zero, IntPtr.Zero);

            switch (command)
            {
                case CmdOpenPanel:
                    OpenPanelRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdToggleBar:
                    ToggleBarRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdExit:
                    ExitRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                using var source = Icon.ExtractAssociatedIcon(path);
                if (source is not null)
                {
                    return new Icon(source, SystemInformation.SmallIconSize);
                }
            }
        }
        catch
        {
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    private sealed class TrayWindow : NativeWindow
    {
        private readonly TrayService _owner;

        public TrayWindow(TrayService owner)
        {
            _owner = owner;
            CreateHandle(new CreateParams
            {
                Caption = "Buoy.TraySink",
                ExStyle = 0x00000080, // WS_EX_TOOLWINDOW，不进任务栏和 Alt+Tab
                Style = 0,
                X = 0,
                Y = 0,
                Width = 0,
                Height = 0
            });
        }

        protected override void WndProc(ref Message m)
        {
            if (_owner.HandleMessage(m.Msg, m.LParam))
            {
                return;
            }

            base.WndProc(ref m);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, uint itemId, string? text);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(
        IntPtr menu,
        uint flags,
        int x,
        int y,
        IntPtr window,
        IntPtr parameters);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
