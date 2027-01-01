using System;
using System.Collections.Generic;
using Buoy.App.Plugins;

namespace Buoy.App.Windows;

/// <summary>
/// 常驻在桌面上的那一个入口：边条或桌宠，二选一。
/// AppController 只认这个接口；两种形态从同一条胶囊取数据、发同一组请求，点下去的结果完全一样。
/// </summary>
public interface IResidentHost
{
    event EventHandler? BoardRequested;
    event Action<BoardPreset>? BoardPresetRequested;
    event EventHandler? ManagePluginsRequested;
    event EventHandler? NewTaskRequested;
    event Action<string>? TaskOpenRequested;
    event Action<string>? PluginRequested;

    /// <summary>主界面开着时保持可见，不自动隐藏。</summary>
    bool KeepVisible { get; set; }

    bool IsVisible { get; }

    void Show();
    void Hide();
    void Close();
    void ShowBar();
    void HideBar();
    void SetState(int total, int open, int overdue, int urgent);
    void SetPlugins(IReadOnlyList<PluginBarItem> plugins);
}
