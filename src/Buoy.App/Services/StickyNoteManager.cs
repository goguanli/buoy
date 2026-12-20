using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Buoy.App.ViewModels;
using Buoy.App.Windows;

namespace Buoy.App.Services;

/// <summary>管理桌面任务便签：任务卡拖到桌面后生成，位置尺寸持久化，重启后恢复。</summary>
public sealed class StickyNoteManager : IDisposable
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const double DefaultWidth = 300;
    private const double DefaultHeight = 256;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private readonly BoardViewModel _viewModel;
    private readonly Dictionary<string, StickyNoteWindow> _windows = new(StringComparer.Ordinal);
    private bool _shuttingDown;

    public StickyNoteManager(BoardViewModel viewModel)
    {
        _viewModel = viewModel;
        _viewModel.TasksReloaded += OnTasksReloaded;
    }

    public event Action<string>? OpenTaskRequested;

    public void Restore()
    {
        foreach (var state in _viewModel.LoadStickyNotes())
        {
            if (_viewModel.FindTask(state.Id) is null)
            {
                continue;
            }

            Open(state.Id, state);
        }

        Persist();
    }

    public void OpenNear(string taskId, Point screenPoint)
    {
        if (RaiseIfOpen(taskId))
        {
            return;
        }

        var work = SystemParameters.WorkArea;
        var window = Open(taskId, new StickyNoteState
        {
            Id = taskId,
            Width = DefaultWidth,
            Height = DefaultHeight,
            Left = Math.Clamp(screenPoint.X + 24, work.Left + 8, work.Right - DefaultWidth - 8),
            Top = Math.Clamp(screenPoint.Y - 12, work.Top + 8, work.Bottom - DefaultHeight - 8)
        });
        window.PlayEntrance();
    }

    public bool IsOpen(string taskId) => _windows.ContainsKey(taskId);

    public void Dispose()
    {
        if (_shuttingDown)
        {
            return;
        }

        Persist();
        _shuttingDown = true;
        _viewModel.TasksReloaded -= OnTasksReloaded;

        foreach (var window in _windows.Values.ToList())
        {
            window.AllowClose();
            window.Close();
        }

        _windows.Clear();
    }

    private StickyNoteWindow Open(string taskId, StickyNoteState state)
    {
        if (_windows.TryGetValue(taskId, out var existing))
        {
            Raise(existing);
            return existing;
        }

        Clamp(state);
        var window = new StickyNoteWindow(_viewModel, taskId, state);
        window.ReturnRequested += (_, _) => CloseWindow(taskId);
        window.OpenTaskRequested += id => OpenTaskRequested?.Invoke(id);
        window.LayoutChanged += (_, _) => Persist();
        window.Closed += (_, _) =>
        {
            _windows.Remove(taskId);
            if (!_shuttingDown)
            {
                Persist();
            }
        };

        _windows[taskId] = window;
        window.Show();
        Persist();
        return window;
    }

    private void CloseWindow(string taskId)
    {
        if (!_windows.TryGetValue(taskId, out var window))
        {
            return;
        }

        window.AllowClose();
        window.Close();
    }

    private void OnTasksReloaded(object? sender, EventArgs e)
    {
        foreach (var taskId in _windows.Keys.ToList())
        {
            if (_viewModel.FindTask(taskId) is null)
            {
                CloseWindow(taskId);
            }
        }
    }

    private void Persist() =>
        _viewModel.SaveStickyNotes(_windows.Values.Select(window => window.State).ToList());

    private bool RaiseIfOpen(string taskId)
    {
        if (!_windows.TryGetValue(taskId, out var window))
        {
            return false;
        }

        Raise(window);
        return true;
    }

    private static void Raise(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero)
        {
            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    private static void Clamp(StickyNoteState state)
    {
        state.Width = Math.Clamp(state.Width, 240, 420);
        state.Height = Math.Clamp(state.Height, 236, 460);

        var left = SystemParameters.VirtualScreenLeft;
        var top = SystemParameters.VirtualScreenTop;
        var right = left + SystemParameters.VirtualScreenWidth;
        var bottom = top + SystemParameters.VirtualScreenHeight;
        state.Left = Math.Clamp(state.Left, left + 4, Math.Max(left + 4, right - 80));
        state.Top = Math.Clamp(state.Top, top + 4, Math.Max(top + 4, bottom - 40));
    }
}
