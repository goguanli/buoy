using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Buoy.App.Plugins;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.App.Windows;

namespace Buoy.App;

public sealed class AppController : IDisposable
{
    private IResidentHost _host;
    private readonly MainWindow _panel;
    private readonly BoardViewModel _viewModel;
    private readonly TrayService _tray;
    private readonly StickyNoteManager _stickies;
    private readonly PluginHost _plugins;
    private readonly RemoteContentService _contentService = new();
    private readonly PluginCatalogService _catalogService = new();
    private readonly CancellationTokenSource _remoteCts = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly DispatcherTimer _remoteTimer = new()
    {
        Interval = TimeSpan.FromHours(12)
    };
    private readonly HashSet<string> _iconLoading = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _installing = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<PluginCatalogEntry> _catalogEntries = [];
    private bool _syncingPlacement;
    private bool _disposed;

    public AppController(MainWindow panel, BoardViewModel viewModel, TrayService tray)
    {
        _panel = panel;
        _viewModel = viewModel;
        _tray = tray;
        _stickies = new StickyNoteManager(viewModel);
        _plugins = new PluginHost(viewModel);
        _host = CreateHost();

        _panel.TaskStickyRequested += OnTaskStickyRequested;
        _stickies.OpenTaskRequested += OnStickyOpenTask;
        _panel.OpenPluginRequested += OnPanelOpenPluginRequested;
        _panel.RescanPluginsRequested += OnPanelRescanPluginsRequested;
        _panel.RefreshPluginCatalogRequested += OnPanelRefreshPluginCatalogRequested;
        _panel.InstallPluginRequested += OnPanelInstallPluginRequested;
        _panel.UpdatePluginRequested += OnPanelUpdatePluginRequested;
        _viewModel.PluginsChanged += OnPluginsChanged;
        _panel.IsVisibleChanged += OnPanelVisibilityChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _tray.OpenPanelRequested += OnTrayOpenPanel;
        _tray.ToggleBarRequested += OnTrayToggleBar;
        _tray.ExitRequested += OnTrayExit;
        _remoteTimer.Tick += OnRemoteTimerTick;
    }

    public void Start()
    {
        _panel.ApplyRemoteContent(_contentService.LoadCached());
        _catalogEntries = _catalogService.LoadCached();
        _viewModel.Reload();
        StartHost();
        _stickies.Restore();
        _plugins.Load();
        _viewModel.LoadPluginItems(_plugins.ManagedItems);
        _host.SetPlugins(_plugins.BarItems);
        ApplyCatalogState();
        QueueCatalogIcons(_catalogEntries);
        _remoteTimer.Start();
        _ = RefreshRemoteAsync(manual: false);
        _panel.StartStartupUpdateCheck();
    }

    // 桌面上只留一个入口：按「驻留形态」建边条或桌宠，两边发同一组请求
    private IResidentHost CreateHost()
    {
        IResidentHost host = _viewModel.IsPetForm ? new PetWindow(_viewModel) : new EdgeBarWindow(_viewModel);
        host.BoardRequested += OnBarBoardRequested;
        host.BoardPresetRequested += OnBarBoardPresetRequested;
        host.ManagePluginsRequested += OnBarManagePluginsRequested;
        host.NewTaskRequested += OnBarNewTaskRequested;
        host.TaskOpenRequested += OnBarTaskOpenRequested;
        host.PluginRequested += OnPluginRequested;
        switch (host)
        {
            case EdgeBarWindow bar:
                bar.PlacementChanged += OnBarPlacementChanged;
                break;
            case PetWindow pet:
                pet.FormSwitchRequested += OnPetFormSwitchRequested;
                pet.ExitRequested += OnTrayExit;
                break;
        }

        _tray.ToggleLabel = _viewModel.IsPetForm ? "显示 / 隐藏阿标" : "显示 / 隐藏边条";
        return host;
    }

    private void DetachHost(IResidentHost host)
    {
        host.BoardRequested -= OnBarBoardRequested;
        host.BoardPresetRequested -= OnBarBoardPresetRequested;
        host.ManagePluginsRequested -= OnBarManagePluginsRequested;
        host.NewTaskRequested -= OnBarNewTaskRequested;
        host.TaskOpenRequested -= OnBarTaskOpenRequested;
        host.PluginRequested -= OnPluginRequested;
        switch (host)
        {
            case EdgeBarWindow bar:
                bar.PlacementChanged -= OnBarPlacementChanged;
                break;
            case PetWindow pet:
                pet.FormSwitchRequested -= OnPetFormSwitchRequested;
                pet.ExitRequested -= OnTrayExit;
                break;
        }
    }

    private void StartHost()
    {
        if (_host is EdgeBarWindow bar)
        {
            bar.SetPlacement(
                _viewModel.BarEdge,
                _viewModel.BarFloating,
                _viewModel.BarFloatLeft,
                _viewModel.BarFloatTop,
                _viewModel.BarHorizontal);
        }

        UpdateBar();
        _host.KeepVisible = _panel.IsVisible;
        _host.Show();
        _host.ShowBar();
        _host.SetPlugins(_plugins.BarItems);
    }

    // 切换形态 = 关旧的、建新的；数据和插件重放一遍，边条的贴边位置、桌宠的位置各自记着
    private void SwitchHost()
    {
        DetachHost(_host);
        _host.Close();
        _host = CreateHost();
        StartHost();
    }

    private void OnPetFormSwitchRequested(object? sender, EventArgs e) => _viewModel.BarForm = "edge";

    public void Dispose()
    {
        _disposed = true;
        _remoteTimer.Stop();
        _remoteTimer.Tick -= OnRemoteTimerTick;
        _remoteCts.Cancel();
        DetachHost(_host);
        _panel.TaskStickyRequested -= OnTaskStickyRequested;
        _stickies.OpenTaskRequested -= OnStickyOpenTask;
        _panel.OpenPluginRequested -= OnPanelOpenPluginRequested;
        _panel.RescanPluginsRequested -= OnPanelRescanPluginsRequested;
        _panel.RefreshPluginCatalogRequested -= OnPanelRefreshPluginCatalogRequested;
        _panel.InstallPluginRequested -= OnPanelInstallPluginRequested;
        _panel.UpdatePluginRequested -= OnPanelUpdatePluginRequested;
        _viewModel.PluginsChanged -= OnPluginsChanged;
        _panel.IsVisibleChanged -= OnPanelVisibilityChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _tray.OpenPanelRequested -= OnTrayOpenPanel;
        _tray.ToggleBarRequested -= OnTrayToggleBar;
        _tray.ExitRequested -= OnTrayExit;

        _stickies.Dispose();
        _plugins.Dispose();
        _host.Close();
        _panel.AllowClose();
        _panel.Close();
        _tray.Dispose();
    }

    private void OnTaskStickyRequested(string taskId, Point screenPoint) =>
        _stickies.OpenNear(taskId, screenPoint);

    private void OnStickyOpenTask(string taskId)
    {
        ShowPanel();
        _panel.OpenEditorById(taskId);
    }

    private void OnBarBoardRequested(object? sender, EventArgs e)
    {
        _viewModel.Reload();
        _panel.ShowBoardTab();
    }

    // 边条胶囊直达看板：先清空其它筛选，只套用对应条件，保证看板筛出数 = 胶囊数字
    private void OnBarBoardPresetRequested(BoardPreset preset)
    {
        _viewModel.Reload();
        _viewModel.ClearBoardFilter();
        switch (preset.Kind)
        {
            case BoardPresetKind.Open:
                _viewModel.BoardStageFilter = "open";
                break;
            case BoardPresetKind.Overdue:
                _viewModel.BoardDueFilter = "overdue";
                break;
            case BoardPresetKind.Urgent:
                _viewModel.BoardPriorityFilter = "urgent";
                _viewModel.BoardStageFilter = "open";
                break;
            case BoardPresetKind.Stage:
                _viewModel.BoardStageFilter = preset.StageId.ToString(CultureInfo.InvariantCulture);
                break;
        }

        _panel.ShowBoardTab();
    }

    private void OnBarManagePluginsRequested(object? sender, EventArgs e)
    {
        ShowPanel();
        _panel.ShowPluginsTab();
    }

    private void OnPanelOpenPluginRequested(string id) => _plugins.Open(id);

    private void OnPanelRescanPluginsRequested(object? sender, EventArgs e) => RefreshPlugins();

    private void OnPluginsChanged(object? sender, EventArgs e) => RefreshPlugins();

    private void OnPanelRefreshPluginCatalogRequested(object? sender, EventArgs e) =>
        _ = RefreshRemoteAsync(manual: true);

    private void OnPanelInstallPluginRequested(string id) =>
        _ = InstallOrUpdateAsync(id, isUpdate: false);

    private void OnPanelUpdatePluginRequested(string id) =>
        _ = InstallOrUpdateAsync(id, isUpdate: true);

    private void OnRemoteTimerTick(object? sender, EventArgs e) =>
        _ = RefreshRemoteAsync(manual: false);

    private void RefreshPlugins()
    {
        _plugins.Load();
        _viewModel.LoadPluginItems(_plugins.ManagedItems);
        _host.SetPlugins(_plugins.BarItems);
        ApplyCatalogState();
    }

    private void ApplyCatalogState()
    {
        if (_panel.PluginBrowserModel is not { } browser)
        {
            return;
        }

        browser.SetCatalog(_catalogEntries, _catalogService.LastUpdatedUtc);
        ApplyPendingMarkers(browser);
    }

    private void ApplyPendingMarkers(PluginBrowserViewModel browser)
    {
        foreach (var id in PluginPackageInstaller.GetPendingIds(_plugins.PendingRoot))
        {
            if (browser.FindInstalled(id) is not null)
            {
                browser.SetInstalledState(id, busy: false, progress: 0, text: "待下次启动更新", pending: true);
            }
            else
            {
                browser.SetCatalogBusy(id, "pending", 1, "文件被占用，已下载，下次启动生效");
            }
        }
    }

    private bool IsInstalled(string id) =>
        _viewModel.PluginItems.Any(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    private async Task RefreshRemoteAsync(bool manual)
    {
        if (_disposed)
        {
            return;
        }

        var token = _remoteCts.Token;
        var acquired = false;
        try
        {
            acquired = await _refreshGate.WaitAsync(0, token).ConfigureAwait(true);
            if (!acquired)
            {
                return;
            }

            if (_panel.PluginBrowserModel is not { } browser)
            {
                return;
            }

            browser.SetCatalogOffline(false);
            browser.SetRefreshing(true);
            try
            {
                var content = await _contentService.RefreshAsync(token).ConfigureAwait(true);
                _panel.ApplyRemoteContent(content);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                CrashLogger.Write(exception);
            }

            var catalogOk = false;
            IReadOnlyList<PluginCatalogEntry> entries = [];
            try
            {
                entries = await _catalogService.RefreshAsync(token).ConfigureAwait(true);
                _catalogEntries = entries;
                browser.SetCatalog(_catalogEntries, _catalogService.LastUpdatedUtc ?? DateTime.UtcNow);
                ApplyPendingMarkers(browser);
                browser.SetCatalogOffline(false);
                catalogOk = true;
                QueueCatalogIcons(entries);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                CrashLogger.Write(exception);
                browser.SetCatalogOffline(true);
            }

            if (manual)
            {
                if (catalogOk)
                {
                    var updates = _viewModel.PluginItems.Count(item => item.NeedsUpdate);
                    var available = entries.Count(entry => !IsInstalled(entry.Id));
                    browser.ShowNotice(
                        $"插件目录已刷新：{updates} 个更新，{available} 个新插件。点击「安装 / 更新」后才会下载。",
                        error: false);
                }
                else
                {
                    browser.ShowNotice("暂时连不上更新服务，继续显示上次缓存的结果。", error: true);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
        }
        finally
        {
            if (acquired)
            {
                if (!_disposed)
                {
                    _panel.PluginBrowserModel?.SetRefreshing(false);
                }

                _refreshGate.Release();
            }
        }
    }

    private void QueueCatalogIcons(IReadOnlyList<PluginCatalogEntry> entries)
    {
        if (_disposed || _panel.PluginBrowserModel is not { } browser)
        {
            return;
        }

        var token = _remoteCts.Token;
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.IconUrl) || !PluginCatalogParser.IsSafeUrl(entry.IconUrl))
            {
                continue;
            }

            var cached = _catalogService.GetCachedIconPath(entry.Id);
            if (cached is not null)
            {
                var cachedImage = DecodeIcon(cached);
                if (cachedImage is not null)
                {
                    browser.SetCatalogIcon(entry.Id, cachedImage);
                    continue;
                }
            }

            if (!_iconLoading.Add(entry.Id))
            {
                continue;
            }

            _ = LoadIconAsync(entry, browser, token);
        }
    }

    private async Task LoadIconAsync(
        PluginCatalogEntry entry,
        PluginBrowserViewModel browser,
        CancellationToken token)
    {
        try
        {
            var path = await _catalogService.EnsureIconAsync(entry, token).ConfigureAwait(false);
            if (path is null)
            {
                return;
            }

            var image = DecodeIcon(path);
            if (image is null)
            {
                return;
            }

            await _panel.Dispatcher.InvokeAsync(() =>
            {
                if (!_disposed)
                {
                    browser.SetCatalogIcon(entry.Id, image);
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
        }
        finally
        {
            try
            {
                _ = _panel.Dispatcher.BeginInvoke(new Action(() => _iconLoading.Remove(entry.Id)));
            }
            catch (Exception)
            {
                // 窗口关闭后调度器可能已停止，忽略即可
            }
        }
    }

    private static ImageSource? DecodeIcon(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            return null;
        }
    }

    private async Task InstallOrUpdateAsync(string id, bool isUpdate)
    {
        var browser = _panel.PluginBrowserModel;
        if (_disposed || browser is null)
        {
            return;
        }

        var entry = _catalogEntries.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            browser.ShowNotice("插件不在当前目录中，请点「刷新目录」后再试。", error: true);
            return;
        }

        var installed = browser.FindInstalled(id);
        if (isUpdate)
        {
            if (installed is null)
            {
                browser.ShowNotice($"找不到已安装的「{entry.Title}」，可点「刷新目录」后再试。", error: true);
                return;
            }

            if (installed.IsUpdatePending)
            {
                browser.ShowNotice($"「{entry.Title}」的更新已下载，将在下次启动时生效。", error: false);
                return;
            }

            if (!installed.CanUpdate)
            {
                if (!installed.IsBusy)
                {
                    browser.ShowNotice($"「{entry.Title}」已是最新版本。", error: false);
                }

                return;
            }
        }
        else if (installed is not null)
        {
            browser.ShowNotice($"「{entry.Title}」已经安装，可直接打开。", error: false);
            return;
        }

        if (!_installing.Add(id))
        {
            return;
        }

        browser.ClearNotice();
        var token = _remoteCts.Token;
        var tempZip = Path.Combine(Path.GetTempPath(), $"buoy-plugin-{entry.Id}-{Guid.NewGuid():N}.zip");
        StagedPlugin? staged = null;
        var unloaded = false;
        var succeeded = false;
        var downloading = true;
        try
        {
            SetBusyState(browser, entry, isUpdate, "downloading", 0.02, $"正在下载 {entry.Title} {entry.Version}…");
            var progress = new Progress<double>(percent =>
            {
                if (!downloading || _disposed)
                {
                    return;
                }

                var value = Math.Clamp(percent, 0, 1);
                SetBusyState(
                    browser,
                    entry,
                    isUpdate,
                    "downloading",
                    value,
                    $"正在下载 {entry.Title} {entry.Version}…");
            });
            await _catalogService.DownloadAsync(entry, tempZip, progress, token).ConfigureAwait(true);
            downloading = false;
            SetBusyState(browser, entry, isUpdate, "installing", 1, "正在校验并安装…");
            staged = await Task.Run(
                    () => PluginPackageInstaller.Stage(tempZip, entry, entry.Sha256, PluginPackageInstaller.DefaultStagingRoot),
                    token)
                .ConfigureAwait(true);
            if (isUpdate)
            {
                var released = _plugins.UnloadForUpdate(entry.Id);
                unloaded = true;
                if (!released)
                {
                    CrashLogger.Write($"插件 {entry.Id} 卸载时资源未完全释放，将尝试替换或安排下次启动更新。");
                }
            }

            var stagedResult = staged;
            var outcome = await Task.Run(
                    () => PluginPackageInstaller.Commit(
                        stagedResult,
                        _plugins.PluginsRoot,
                        _plugins.PendingRoot,
                        _plugins.BackupsRoot),
                    CancellationToken.None)
                .ConfigureAwait(true);
            browser.ClearCatalogBusy(id);
            RefreshPlugins();
            var current = _viewModel.PluginItems.FirstOrDefault(item =>
                string.Equals(item.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            var versionApplied = current is not null
                && !PluginCatalogParser.IsNewer(entry.Version, current.Version);
            if (outcome == PluginInstallOutcome.Installed || versionApplied)
            {
                browser.ShowNotice(
                    isUpdate
                        ? $"已更新「{entry.Title}」到 {entry.Version}。"
                        : $"已安装「{entry.Title}」{entry.Version}，可在插件列表中打开。",
                    error: false);
            }
            else
            {
                browser.ShowNotice(
                    isUpdate
                        ? $"「{entry.Title}」更新已下载，插件正在使用中，将在下次启动时生效。"
                        : $"「{entry.Title}」已下载，文件暂时被占用，将在下次启动时生效。",
                    error: false);
            }

            succeeded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            browser.ShowNotice($"「{entry.Title}」下载超时，请检查网络后重试。", error: true);
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            if (isUpdate && unloaded)
            {
                try
                {
                    RefreshPlugins();
                }
                catch (Exception refreshError)
                {
                    CrashLogger.Write(refreshError);
                }
            }

            browser.ShowNotice(
                $"「{entry.Title}」{(isUpdate ? "更新" : "安装")}失败：{InstallErrorText(exception)}",
                error: true);
        }
        finally
        {
            if (!succeeded && !_disposed)
            {
                browser.ClearCatalogBusy(id);
                browser.SetInstalledState(id, busy: false, progress: 0, text: "", pending: false);
            }

            if (staged is not null)
            {
                PluginPackageInstaller.DeleteQuietly(staged.StagingRoot);
            }

            try
            {
                if (File.Exists(tempZip))
                {
                    File.Delete(tempZip);
                }
            }
            catch (Exception exception)
            {
                CrashLogger.Write(exception);
            }

            _installing.Remove(id);
        }
    }

    private static void SetBusyState(
        PluginBrowserViewModel browser,
        PluginCatalogEntry entry,
        bool isUpdate,
        string phase,
        double progress,
        string text)
    {
        if (isUpdate)
        {
            browser.SetInstalledState(entry.Id, busy: true, progress: progress, text: text, pending: false);
        }
        else
        {
            browser.SetCatalogBusy(entry.Id, phase, progress, text);
        }
    }

    private static string InstallErrorText(Exception exception) => exception switch
    {
        PluginInstallException => exception.Message,
        PluginCatalogException => exception.Message,
        UnauthorizedAccessException => "没有权限写入插件目录，请检查系统权限后重试。",
        IOException => "读写本地文件遇到问题，请确认磁盘空间充足后重试。",
        _ => "请检查网络或磁盘状态后重试。"
    };

    private void OnBarTaskOpenRequested(string taskId) => _panel.OpenEditorById(taskId);

    private void OnBarNewTaskRequested(object? sender, EventArgs e) => _panel.OpenNewTask();

    private void OnPluginRequested(string id) => _plugins.Open(id);

    private void OnBarPlacementChanged(BarPlacement placement)
    {
        _syncingPlacement = true;
        try
        {
            _viewModel.SetBarPlacement(placement.Edge, placement.Floating, placement.Left, placement.Top, placement.Horizontal);
        }
        finally
        {
            _syncingPlacement = false;
        }
    }

    private void OnPanelVisibilityChanged(object? sender, DependencyPropertyChangedEventArgs e)
    {
        _host.KeepVisible = _panel.IsVisible;
        if (_panel.IsVisible)
        {
            _host.ShowBar();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BoardViewModel.OverallProgress)
            or nameof(BoardViewModel.TotalTasks)
            or nameof(BoardViewModel.OpenTasks)
            or nameof(BoardViewModel.UrgentCount)
            or nameof(BoardViewModel.OverdueCount))
        {
            UpdateBar();
        }

        if (e.PropertyName == nameof(BoardViewModel.BarForm))
        {
            SwitchHost();
        }

        if (e.PropertyName is nameof(BoardViewModel.BarEdge)
            && !_syncingPlacement
            && _host is EdgeBarWindow { } bar)
        {
            var edge = _viewModel.BarEdge;
            if (edge.Length > 0)
            {
                var horizontal = edge is "top" or "bottom";
                bar.SetPlacement(edge, false, 0, 0, horizontal);
                _syncingPlacement = true;
                try
                {
                    _viewModel.SetBarPlacement(edge, false, 0, 0, horizontal);
                }
                finally
                {
                    _syncingPlacement = false;
                }
            }
        }
    }

    private void UpdateBar()
    {
        _host.SetState(
            _viewModel.TotalTasks,
            _viewModel.OpenTasks,
            _viewModel.OverdueCount,
            _viewModel.UrgentCount);
    }

    private void OnTrayOpenPanel(object? sender, EventArgs e) => ShowPanel();

    private void OnTrayToggleBar(object? sender, EventArgs e)
    {
        if (_host.IsVisible)
        {
            _host.Hide();
            return;
        }

        _host.Show();
        _host.ShowBar();
    }

    private void OnTrayExit(object? sender, EventArgs e) => Exit();

    private void ShowPanel()
    {
        _viewModel.Reload();
        _panel.ShowNearEdge();

        // 桌宠选了「不挡窗口」会被最大化的窗口盖住：主界面已经开着时不会有可见性变化，
        // 所以这里直接叫它到前面（跳一下）。
        if (_host is PetWindow)
        {
            _host.ShowBar();
        }
    }

    private void Exit()
    {
        _panel.AllowClose();
        _panel.Close();
        Application.Current.Shutdown();
    }
}
