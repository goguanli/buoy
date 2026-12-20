using System;
using System.Runtime.InteropServices;

namespace Buoy.App.Platform;

/// <summary>
/// 全局低级鼠标钩子：只观察滚轮键（中键）单击，移动超过阈值视为拖拽不触发。
/// </summary>
internal sealed class GlobalMouseHook : IDisposable
{
    private const int WhMouseLl = 14;
    private const int WmMouseMove = 0x0200;
    private const int WmMButtonDown = 0x0207;
    private const int WmMButtonUp = 0x0208;
    private const int DragThreshold = 6;

    private readonly HookProc _proc;
    private IntPtr _hook;
    private bool _buttonDown;
    private bool _dragged;
    private int _downX;
    private int _downY;

    public GlobalMouseHook()
    {
        _proc = HookCallback;
    }

    public event Action? MiddleClicked;

    public bool Install()
    {
        if (_hook != IntPtr.Zero)
        {
            return true;
        }

        var module = GetModuleHandle(null);
        if (module == IntPtr.Zero)
        {
            return false;
        }

        _hook = SetWindowsHookEx(WhMouseLl, _proc, module, 0);
        return _hook != IntPtr.Zero;
    }

    public void Uninstall()
    {
        _buttonDown = false;
        _dragged = false;
        if (_hook == IntPtr.Zero)
        {
            return;
        }

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    public void Dispose() => Uninstall();

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = wParam.ToInt32();
            if (message is WmMButtonDown or WmMouseMove or WmMButtonUp)
            {
                var info = Marshal.PtrToStructure<MouseHookStruct>(lParam);
                if (message == WmMButtonDown)
                {
                    _buttonDown = true;
                    _dragged = false;
                    _downX = info.Point.X;
                    _downY = info.Point.Y;
                }
                else if (message == WmMouseMove && _buttonDown)
                {
                    var dx = info.Point.X - _downX;
                    var dy = info.Point.Y - _downY;
                    if ((dx * dx) + (dy * dy) > DragThreshold * DragThreshold)
                    {
                        _dragged = true;
                    }
                }
                else if (message == WmMButtonUp)
                {
                    var clicked = _buttonDown && !_dragged;
                    _buttonDown = false;
                    _dragged = false;
                    if (clicked)
                    {
                        MiddleClicked?.Invoke();
                    }
                }
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookStruct
    {
        public NativePoint Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
