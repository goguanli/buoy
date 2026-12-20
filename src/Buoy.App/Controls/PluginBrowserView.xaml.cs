using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.App.ViewModels;

namespace Buoy.App.Controls;

public partial class PluginBrowserView : UserControl
{
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact),
        typeof(bool),
        typeof(PluginBrowserView),
        new PropertyMetadata(false, (d, _) => ((PluginBrowserView)d).ApplyMode()));

    private PluginBrowserViewModel? _browser;

    public PluginBrowserView()
    {
        InitializeComponent();
        ApplyMode();
    }

    /// <summary>点“打开”或行内动作时触发，宿主决定怎么打开插件。</summary>
    public event Action<string>? OpenRequested;

    /// <summary>请求重新扫描插件目录。</summary>
    public event EventHandler? RescanRequested;

    /// <summary>请求联网刷新在线插件目录（只拉目录，不安装）。</summary>
    public event EventHandler? RefreshCatalogRequested;

    /// <summary>点击在线插件的「安装」。</summary>
    public event Action<string>? InstallRequested;

    /// <summary>点击已安装插件的「更新」。</summary>
    public event Action<string>? UpdateRequested;

    /// <summary>紧凑模式底部“在完整页面中管理”。</summary>
    public event EventHandler? ManageRequested;

    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public PluginBrowserViewModel? Model => _browser;

    public void Attach(BoardViewModel viewModel)
    {
        _browser = new PluginBrowserViewModel(viewModel);
        DataContext = _browser;
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.CaretIndex = SearchBox.Text.Length;
    }

    private void ApplyMode()
    {
        if (LeftRail is null)
        {
            return;
        }

        var compact = Compact;
        LeftRail.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactChips.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        CompactFooter.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        FullActions.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CatalogStatusRow.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        FullInstalledHeader.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        SectionHeader.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        CatalogHost.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        RailColumn.Width = compact ? new GridLength(0) : new GridLength(196);
        GapColumn.Width = compact ? new GridLength(0) : new GridLength(16);
        MinWidth = compact ? 300 : 0;
        SearchRow.Height = compact ? 36 : 38;
        SearchBox.Height = compact ? 36 : 38;
        SearchBox.MinHeight = compact ? 36 : 38;
        SearchBox.Padding = compact ? new Thickness(30, 0, 30, 0) : new Thickness(34, 0, 30, 0);
        SearchBox.FontSize = compact ? 11.5 : 12;
        SearchIcon.Margin = compact ? new Thickness(10, 0, 0, 0) : new Thickness(12, 0, 0, 0);
        SearchIcon.FontSize = compact ? 11.5 : 12;
        SearchPlaceholder.Margin = compact ? new Thickness(30, 0, 0, 0) : new Thickness(34, 0, 0, 0);
        SearchPlaceholder.FontSize = compact ? 11.5 : 12;
        SectionHeader.Margin = compact ? new Thickness(2, 8, 4, 7) : new Thickness(2, 14, 4, 10);
        SectionTitle.FontSize = compact ? 12.5 : 14;
        SectionSummary.FontSize = compact ? 10.5 : 11;
        ListScroll.MaxHeight = compact ? 268 : double.PositiveInfinity;
        PluginList.ItemTemplate = (DataTemplate)FindResource(compact ? "CompactPluginTemplate" : "FullPluginTemplate");
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (_browser is not null && sender is FrameworkElement { Tag: string key })
        {
            _browser.SelectFilter(key);
        }
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        if (_browser is not null)
        {
            _browser.Query = "";
        }

        SearchBox.Focus();
    }

    private void Card_Click(object sender, MouseButtonEventArgs e)
    {
        if (_browser is null || sender is not FrameworkElement { DataContext: PluginItemViewModel item } || !item.Enabled || item.IsBusy)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject source && IsInsideButton(source))
        {
            return;
        }

        OpenRequested?.Invoke(item.Id);
    }

    private static bool IsInsideButton(DependencyObject source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is Button)
            {
                return true;
            }

            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void RowAction_Click(object sender, RoutedEventArgs e)
    {
        if (_browser is null || sender is not FrameworkElement { DataContext: PluginItemViewModel item } || item.IsBusy)
        {
            return;
        }

        if (item.Enabled)
        {
            OpenRequested?.Invoke(item.Id);
        }
        else
        {
            _browser.ToggleEnabled(item);
        }
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_browser is null || sender is not FrameworkElement { DataContext: PluginItemViewModel item } || !item.CanUpdate)
        {
            return;
        }

        UpdateRequested?.Invoke(item.Id);
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_browser is null || sender is not FrameworkElement { DataContext: CatalogPluginViewModel entry } || !entry.CanInstall)
        {
            return;
        }

        InstallRequested?.Invoke(entry.Id);
    }

    private void RefreshCatalog_Click(object sender, RoutedEventArgs e) =>
        RefreshCatalogRequested?.Invoke(this, EventArgs.Empty);

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            if (button.DataContext is PluginItemViewModel { IsBusy: true })
            {
                return;
            }

            menu.DataContext = button.DataContext;
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private void MenuToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_browser is not null
            && sender is FrameworkElement { DataContext: PluginItemViewModel item }
            && !item.IsBusy)
        {
            _browser.ToggleEnabled(item);
        }
    }

    private void Rescan_Click(object sender, RoutedEventArgs e) =>
        RescanRequested?.Invoke(this, EventArgs.Empty);

    private void Manage_Click(object sender, RoutedEventArgs e) =>
        ManageRequested?.Invoke(this, EventArgs.Empty);
}
