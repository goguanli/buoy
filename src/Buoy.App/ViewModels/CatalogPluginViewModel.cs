using System;
using System.Globalization;
using System.Windows.Media;
using Buoy.App.Plugins;

namespace Buoy.App.ViewModels;

/// <summary>在线目录里尚未安装的插件卡片；状态只存在于本次浏览，不写设置。</summary>
public sealed class CatalogPluginViewModel : ObservableObject
{
    private PluginCatalogEntry _entry;
    private ImageSource? _icon;
    private bool _isBusy;
    private double _progress;
    private string _phase = "";
    private string _stateText = "";

    public CatalogPluginViewModel(PluginCatalogEntry entry)
    {
        _entry = entry;
        TileBrush = PluginItemViewModel.BuildTileBrush(entry.Id);
    }

    public PluginCatalogEntry Entry => _entry;

    public string Id => _entry.Id;

    public string Title => _entry.Title;

    public string Version => _entry.Version;

    public string VersionText => "v" + _entry.Version;

    public string Description => _entry.Description;

    public string Glyph => _entry.Glyph.Length > 0
        ? _entry.Glyph
        : (Title.Length > 0 ? StringInfo.GetNextTextElement(Title) : "?");

    public string Kind => _entry.Kind;

    public string KindText => Kind == "interactive" ? "互动" : "独立";

    public Brush TileBrush { get; }

    public bool HasVersion => Version.Length > 0;

    public bool HasDescription => Description.Length > 0;

    public ImageSource? Icon => _icon;

    public bool HasIcon => _icon is not null;

    public string Haystack => string.Join('\n', Title, Description, Id, KindText);

    public bool IsBusy => _isBusy;

    public double Progress => _progress;

    public string StateText => _stateText;

    public bool HasStateText => _stateText.Length > 0;

    public bool ShowProgress => _isBusy && _phase != "pending";

    public bool CanInstall => !_isBusy;

    public string ActionText => !_isBusy
        ? "安装"
        : _phase switch
        {
            "installing" => "安装中…",
            "pending" => "下次启动生效",
            _ => $"下载中 {Math.Round(_progress * 100, MidpointRounding.AwayFromZero)}%"
        };

    public bool Matches(string query) =>
        query.Length == 0 || Haystack.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    public void SetIcon(ImageSource? icon)
    {
        if (ReferenceEquals(_icon, icon))
        {
            return;
        }

        _icon = icon;
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(HasIcon));
    }

    public void SetBusy(bool busy, string phase, double progress, string stateText)
    {
        _isBusy = busy;
        _phase = phase ?? "";
        _progress = Math.Clamp(progress, 0, 1);
        _stateText = stateText ?? "";
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(HasStateText));
        OnPropertyChanged(nameof(ShowProgress));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(ActionText));
    }
}
