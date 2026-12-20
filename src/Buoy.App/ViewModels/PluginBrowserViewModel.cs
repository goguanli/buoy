using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Media;
using Buoy.App.Plugins;

namespace Buoy.App.ViewModels;

/// <summary>插件页与边条浮层共用的筛选/搜索、在线目录与安装状态。</summary>
public sealed class PluginBrowserViewModel : ObservableObject
{
    private sealed record CatalogBusyState(string Phase, double Progress, string Text);

    private readonly BoardViewModel _board;
    private readonly HashSet<PluginItemViewModel> _tracked = [];
    private readonly Dictionary<string, ImageSource> _catalogIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CatalogBusyState> _catalogBusy = new(StringComparer.OrdinalIgnoreCase);
    private List<PluginCatalogEntry> _catalogEntries = [];
    private string _filterKey = "all";
    private string _query = "";
    private bool _isRefreshing;
    private bool _catalogOffline;
    private DateTime? _catalogUpdatedUtc;
    private string _noticeText = "";
    private bool _noticeIsError;

    public PluginBrowserViewModel(BoardViewModel board)
    {
        _board = board;
        PrimaryFilters.Add(new PluginFilterOption("all", "全部插件", "全部", "\uE8A9"));
        PrimaryFilters.Add(new PluginFilterOption("enabled", "已启用", "已启用", "\uE73E"));
        PrimaryFilters.Add(new PluginFilterOption("updates", "可更新", "可更新", "\uE896"));
        CategoryFilters.Add(new PluginFilterOption("interactive", "互动插件", "互动", "\uE8BD"));
        CategoryFilters.Add(new PluginFilterOption("standalone", "独立插件", "独立", "\uE7F4"));
        PrimaryFilters[0].IsActive = true;
        QuickFilters = PrimaryFilters.Concat(CategoryFilters).ToList();

        _board.PluginItems.CollectionChanged += OnPluginsChanged;
        TrackPlugins();
        Refresh();
    }

    public ObservableCollection<PluginFilterOption> PrimaryFilters { get; } = [];

    public ObservableCollection<PluginFilterOption> CategoryFilters { get; } = [];

    /// <summary>边条紧凑模式用：筛选项按展示顺序排列。</summary>
    public IReadOnlyList<PluginFilterOption> QuickFilters { get; }

    public ObservableCollection<PluginItemViewModel> VisibleItems { get; } = [];

    public ObservableCollection<CatalogPluginViewModel> CatalogItems { get; } = [];

    public string Query
    {
        get => _query;
        set
        {
            if (SetProperty(ref _query, value ?? ""))
            {
                OnPropertyChanged(nameof(HasQuery));
                Refresh();
            }
        }
    }

    public bool HasQuery => _query.Length > 0;

    public string CurrentTitle =>
        AllFilters.FirstOrDefault(filter => filter.Key == _filterKey)?.Name ?? "全部插件";

    public string CurrentSummary => $"共 {VisibleItems.Count} 个";

    public string InstalledSummary => $"共 {VisibleItems.Count} 个";

    public bool IsEmpty => _board.PluginItems.Count == 0;

    public bool HasNoMatch => !IsEmpty && VisibleItems.Count == 0;

    public bool IsRefreshing => _isRefreshing;

    public bool CanRefreshCatalog => !_isRefreshing;

    public bool IsCatalogOffline => _catalogOffline;

    public bool HasCatalogEntries => _catalogEntries.Count > 0;

    public bool ShowCatalogSection =>
        HasCatalogEntries && _filterKey is "all" or "interactive" or "standalone";

    public bool IsCatalogListEmpty => ShowCatalogSection && CatalogItems.Count == 0;

    public string CatalogAvailableText => $"{CatalogItems.Count} 个可安装";

    public string CatalogEmptyText => HasQuery || _filterKey is "interactive" or "standalone"
        ? "没有匹配的在线插件"
        : "在线目录里的插件都已安装，可点「刷新目录」检查是否有新插件";

    public string CatalogStatusText
    {
        get
        {
            if (_isRefreshing)
            {
                return "正在刷新插件目录…";
            }

            if (_catalogOffline)
            {
                return _catalogUpdatedUtc is { } cached
                    ? $"无法连接更新服务，已显示上次结果（{cached.ToLocalTime():MM-dd HH:mm}）"
                    : "暂时无法连接更新服务，稍后会自动重试";
            }

            if (_catalogUpdatedUtc is { } updated)
            {
                var updates = _board.PluginItems.Count(item => item.NeedsUpdate);
                var available = CountNewAvailable();
                var suffix = updates > 0
                    ? $"发现 {updates} 个插件更新"
                    : available > 0
                        ? $"发现 {available} 个新插件"
                        : "已是最新";
                return $"目录更新于 {updated.ToLocalTime():MM-dd HH:mm} · {suffix}";
            }

            return "尚未获取插件目录";
        }
    }

    public string NoticeText => _noticeText;

    public bool HasNotice => _noticeText.Length > 0;

    public bool NoticeIsError => _noticeIsError;

    public string NoticeGlyph => _noticeIsError ? "\uE783" : "\uE73E";

    private IEnumerable<PluginFilterOption> AllFilters => QuickFilters;

    public void SelectFilter(string key)
    {
        if (_filterKey == key || AllFilters.All(filter => filter.Key != key))
        {
            return;
        }

        _filterKey = key;
        foreach (var filter in AllFilters)
        {
            filter.IsActive = filter.Key == key;
        }

        Refresh();
    }

    public void ToggleEnabled(PluginItemViewModel item) =>
        _board.SetPluginEnabled(item.Id, !item.Enabled);

    public void SetCatalog(IReadOnlyList<PluginCatalogEntry> entries, DateTime? updatedUtc)
    {
        _catalogEntries = entries.ToList();
        if (updatedUtc is not null)
        {
            _catalogUpdatedUtc = updatedUtc;
        }

        _catalogOffline = false;
        var byId = new Dictionary<string, PluginCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _catalogEntries)
        {
            byId.TryAdd(entry.Id, entry);
        }

        foreach (var item in _board.PluginItems)
        {
            item.SetUpdate(byId.TryGetValue(item.Id, out var entry) ? entry : null);
        }

        _board.RefreshPluginUpdateCount();
        Refresh();
    }

    public void SetRefreshing(bool refreshing)
    {
        if (_isRefreshing == refreshing)
        {
            return;
        }

        _isRefreshing = refreshing;
        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(CanRefreshCatalog));
        OnPropertyChanged(nameof(CatalogStatusText));
    }

    public void SetCatalogOffline(bool offline)
    {
        if (_catalogOffline == offline)
        {
            return;
        }

        _catalogOffline = offline;
        OnPropertyChanged(nameof(IsCatalogOffline));
        OnPropertyChanged(nameof(CatalogStatusText));
    }

    public void SetCatalogUpdated(DateTime? updatedUtc)
    {
        if (_catalogUpdatedUtc == updatedUtc)
        {
            return;
        }

        _catalogUpdatedUtc = updatedUtc;
        OnPropertyChanged(nameof(CatalogStatusText));
    }

    public void SetCatalogIcon(string id, ImageSource? icon)
    {
        if (icon is null)
        {
            _catalogIcons.Remove(id);
        }
        else
        {
            _catalogIcons[id] = icon;
        }

        foreach (var item in CatalogItems)
        {
            if (string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                item.SetIcon(icon);
            }
        }
    }

    public void SetCatalogBusy(string id, string phase, double progress, string text)
    {
        _catalogBusy[id] = new CatalogBusyState(phase, progress, text);
        foreach (var item in CatalogItems)
        {
            if (string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                item.SetBusy(true, phase, progress, text);
            }
        }
    }

    public void ClearCatalogBusy(string id)
    {
        _catalogBusy.Remove(id);
        foreach (var item in CatalogItems)
        {
            if (string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                item.SetBusy(false, "", 0, "");
            }
        }
    }

    public PluginItemViewModel? FindInstalled(string id) =>
        _board.PluginItems.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    public void SetInstalledState(string id, bool busy, double progress, string text, bool pending = false)
    {
        FindInstalled(id)?.SetUpdateState(busy, progress, text, pending);
    }

    public void ShowNotice(string text, bool error)
    {
        _noticeText = text ?? "";
        _noticeIsError = error;
        OnPropertyChanged(nameof(NoticeText));
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(NoticeIsError));
        OnPropertyChanged(nameof(NoticeGlyph));
    }

    public void ClearNotice()
    {
        if (_noticeText.Length == 0)
        {
            return;
        }

        _noticeText = "";
        _noticeIsError = false;
        OnPropertyChanged(nameof(NoticeText));
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(NoticeIsError));
        OnPropertyChanged(nameof(NoticeGlyph));
    }

    public void Refresh()
    {
        var items = _board.PluginItems;
        SetCount("all", items.Count);
        SetCount("enabled", items.Count(item => item.Enabled));
        SetCount("updates", items.Count(item => item.NeedsUpdate));
        SetCount("interactive", items.Count(item => item.Kind == "interactive"));
        SetCount("standalone", items.Count(item => item.Kind == "standalone"));

        VisibleItems.Clear();
        foreach (var item in items.Where(MatchesInstalled))
        {
            VisibleItems.Add(item);
        }

        RefreshCatalog();
        OnPropertyChanged(nameof(CurrentTitle));
        OnPropertyChanged(nameof(CurrentSummary));
        OnPropertyChanged(nameof(InstalledSummary));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoMatch));
        OnPropertyChanged(nameof(CatalogStatusText));
    }

    private void RefreshCatalog()
    {
        CatalogItems.Clear();
        if (!ShowCatalogSection)
        {
            NotifyCatalogList();
            return;
        }

        var installedIds = new HashSet<string>(
            _board.PluginItems.Select(item => item.Id),
            StringComparer.OrdinalIgnoreCase);
        var query = _query.Trim();
        var kindFilter = _filterKey is "interactive" or "standalone" ? _filterKey : "";
        foreach (var entry in _catalogEntries)
        {
            if (installedIds.Contains(entry.Id)
                || (kindFilter.Length > 0 && entry.Kind != kindFilter)
                || !EntryMatches(entry, query))
            {
                continue;
            }

            var item = new CatalogPluginViewModel(entry);
            if (_catalogIcons.TryGetValue(entry.Id, out var icon))
            {
                item.SetIcon(icon);
            }

            if (_catalogBusy.TryGetValue(entry.Id, out var busy))
            {
                item.SetBusy(true, busy.Phase, busy.Progress, busy.Text);
            }

            CatalogItems.Add(item);
        }

        NotifyCatalogList();
    }

    private void NotifyCatalogList()
    {
        OnPropertyChanged(nameof(HasCatalogEntries));
        OnPropertyChanged(nameof(ShowCatalogSection));
        OnPropertyChanged(nameof(IsCatalogListEmpty));
        OnPropertyChanged(nameof(CatalogAvailableText));
        OnPropertyChanged(nameof(CatalogEmptyText));
    }

    private int CountNewAvailable()
    {
        var installedIds = new HashSet<string>(
            _board.PluginItems.Select(item => item.Id),
            StringComparer.OrdinalIgnoreCase);
        return _catalogEntries.Count(entry => !installedIds.Contains(entry.Id));
    }

    private static bool EntryMatches(PluginCatalogEntry entry, string query)
    {
        if (query.Length == 0)
        {
            return true;
        }

        var kindText = entry.Kind == "interactive" ? "互动" : "独立";
        var haystack = string.Join('\n', entry.Title, entry.Description, entry.Id, kindText);
        return haystack.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool MatchesInstalled(PluginItemViewModel item)
    {
        var kindOk = _filterKey switch
        {
            "enabled" => item.Enabled,
            "updates" => item.NeedsUpdate,
            "interactive" => item.Kind == "interactive",
            "standalone" => item.Kind == "standalone",
            _ => true
        };
        return kindOk && item.Matches(_query.Trim());
    }

    private void SetCount(string key, int count)
    {
        var filter = AllFilters.FirstOrDefault(item => item.Key == key);
        if (filter is not null)
        {
            filter.Count = count;
        }
    }

    private void OnPluginsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        TrackPlugins();
        Refresh();
    }

    private void TrackPlugins()
    {
        foreach (var item in _tracked)
        {
            item.PropertyChanged -= OnPluginChanged;
        }

        _tracked.Clear();
        foreach (var item in _board.PluginItems)
        {
            item.PropertyChanged += OnPluginChanged;
            _tracked.Add(item);
        }
    }

    private void OnPluginChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PluginItemViewModel.Enabled)
            or nameof(PluginItemViewModel.HasUpdate)
            or nameof(PluginItemViewModel.IsUpdatePending))
        {
            Refresh();
        }
    }
}

public sealed class PluginFilterOption(string key, string name, string shortName, string glyph)
    : ObservableObject
{
    public string Key { get; } = key;

    public string Name { get; } = name;

    public string ShortName { get; } = shortName;

    public string Glyph { get; } = glyph;

    private int _count;
    public int Count
    {
        get => _count;
        set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(CountText));
            }
        }
    }

    public string CountText => _count.ToString();

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}
