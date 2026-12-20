using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Buoy.App.Services;

/// <summary>
/// 在资源管理器中定位文件。优先复用已经打开的同目录窗口并把它带到前台，
/// 避免连点“打开文件夹位置”时不断弹出新窗口，也解决新窗口被其他程序挡在后面。
/// </summary>
public static class ExplorerReveal
{
    private static string? _pendingPath;

    public static async Task RevealAsync(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        if (Interlocked.CompareExchange(ref _pendingPath, fullPath, null) is not null)
        {
            // 上一次定位还在等待窗口出现，忽略这次连点。
            return;
        }

        try
        {
            if (TryRevealInOpenWindow(fullPath))
            {
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"")
            {
                UseShellExecute = true
            });

            var deadline = DateTime.UtcNow.AddMilliseconds(1800);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(120);
                if (TryRevealInOpenWindow(fullPath))
                {
                    return;
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _pendingPath, null);
        }
    }

    private static bool TryRevealInOpenWindow(string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory))
        {
            return false;
        }

        object? shell = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null)
            {
                return false;
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return false;
            }

            dynamic windows = ((dynamic)shell).Windows();
            var count = (int)windows.Count;
            for (var index = 0; index < count; index++)
            {
                try
                {
                    dynamic window = windows.Item(index);
                    dynamic document = window.Document;
                    dynamic? folder = document.Folder;
                    if (folder is null)
                    {
                        continue;
                    }

                    string? folderPath = folder.Self.Path;
                    if (!SameDirectory(folderPath, directory))
                    {
                        continue;
                    }

                    dynamic? item = folder.ParseName(Path.GetFileName(fullPath));
                    if (item is not null)
                    {
                        document.SelectItem(item, 13); // 选中、取消其他选中并滚动可见
                    }

                    window.Visible = true;
                    BringToForeground((IntPtr)(long)window.HWND);
                    return true;
                }
                catch (Exception)
                {
                    // 控制面板、IE 等窗口没有 Folder，跳过继续找。
                }
            }
        }
        catch (Exception)
        {
            // Shell COM 不可用时退回直接打开。
        }
        finally
        {
            if (shell is not null)
            {
                try
                {
                    Marshal.FinalReleaseComObject(shell);
                }
                catch (Exception)
                {
                    // 忽略释放失败
                }
            }
        }

        return false;
    }

    private static bool SameDirectory(string? left, string right) =>
        !string.IsNullOrEmpty(left)
        && string.Equals(
            left.TrimEnd('\\', '/'),
            right.TrimEnd('\\', '/'),
            StringComparison.OrdinalIgnoreCase);

    private const int SwRestore = 9;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;

    private static readonly IntPtr HwndTopMost = new(-1);
    private static readonly IntPtr HwndNoTopMost = new(-2);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private static void BringToForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        ShowWindow(hwnd, SwRestore);

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero
            ? 0
            : GetWindowThreadProcessId(foreground, out _);
        var currentThread = GetCurrentThreadId();
        var attached = false;
        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            attached = AttachThreadInput(currentThread, foregroundThread, true);
        }

        try
        {
            SetForegroundWindow(hwnd);
            if (GetForegroundWindow() == hwnd)
            {
                return;
            }

            // 前台锁偶尔会拒绝切换，短暂置顶再取消置顶通常可以把窗口拉到最前。
            SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            SetWindowPos(hwnd, HwndNoTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }
}
