using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Buoy.App.Plugins;
using Buoy.App.Services;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.App.ViewModels;

public sealed class BoardViewModel : ObservableObject
{
    public static readonly string[] StagePalette =
        ["#4C8DFF", "#7FB0FF", "#B07CFF", "#F5A524", "#FF7A5C", "#33D69F", "#FF5D6C", "#7F8EA6"];

    public const int StageNameMaxLength = 20;

    private static readonly StringComparer ItemTextComparer =
        StringComparer.Create(CultureInfo.GetCultureInfo("zh-Hans-CN"), false);

    private readonly BoardRepository _repository;
    private readonly ItemRepository _items;
    private readonly SettingsRepository _settings;
    private readonly List<long> _barStageIds = [];

    private double _overallProgress;
    private int _totalTasks;
    private int _openTasks;
    private int _doneTasks;
    private int _urgentCount;
    private int _overdueCount;
    private int _stageCount = 1;
    private string _summaryText = "还没有任务，先加一条吧";
    private string _stageSummary = "";
    private GridLength _groupColumnWidth = new(132);
    private Board? _board;
    private IReadOnlySet<long> _doneStageIds = new HashSet<long>();
    private string _boardSearch = "";
    private string _boardPriority = "all";
    private string _boardOwner = "";
    private string _boardStage = "all";
    private string _boardDue = "all";
    private string _boardFilterSummary = "";
    private string _recordKindFilter = "all";
    private string _recordTaskFilter = "";
    private string _barEdge;
    private bool _barFloating;
    private bool _barHorizontal;
    private double _barFloatLeft = double.NaN;
    private double _barFloatTop = double.NaN;
    private string _personSearch = "";
    private string _weekSummary = "近 7 天完成 0 项";
    private DateTime _calendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _calendarSelected = DateTime.Today;
    private string _calendarTitle = "";
    private string _calendarMonthSummary = "本月完成 0 项";
    private string _calendarSelectedTitle = "";
    private string _calendarSelectedSummary = "";
    private Dictionary<DateTime, List<TaskItem>> _calendarByDate = [];
    private string _recordCountText = "共 0 条流程记录";
    private bool _panelPinned;
    private bool _barPinned;
    private string _barForm = "pet";
    private double _petLeft = double.NaN;
    private double _petTop = double.NaN;
    private bool _petTopmost;
    private bool _petRemind;
    private bool _petQuips;
    private string? _focusTaskId;
    private PetFocusInfo? _focusTask;
    private PetState _petState = PetState.Empty;
    private int _doneBaseline = -1;
    private bool _alertBaseline;
    private readonly PetAlertMemory _petAlerts = new();
    private readonly Queue<PetAlertLine> _petAlertLines = new();
    private IReadOnlyList<Cabinet> _cabinetRecords = [];
    private List<ItemViewModel> _allItems = [];
    private long _selectedCabinetId;
    private string _itemSearch = "";
    private ItemFilterOption _itemCategoryFilter = new("", "全部分类");
    private ItemFilterOption _itemSpotFilter = new("", "全部位置");
    private ItemFilterOption _itemStatusFilter = new("", "全部状态");
    private ItemFilterOption _itemSort = new("updated", "最近更新");
    private ItemFilterOption _itemPageSize = new("10", "10 条/页");
    private int _itemPage = 1;
    private int _itemPageCount = 1;
    private int _itemFilteredCount;
    private int _itemSelectedCount;
    private bool _itemListView = true;
    private bool _itemFilterSync;
    private bool _itemSelectionSync;
    private int _itemAll;
    private int _itemCabinetCount;
    private bool _hasCabinets;
    private bool _isItemCabinetMode;
    private string _selectedCabinetName = "全部物品";
    private Brush _selectedCabinetBrush = UiPalette.Get("#3B7BEA");
    private string _selectedCabinetCount = "共 0 件";
    private bool _cabinetItemsVisible;
    private string _itemEmptyTitle = "还没有文件柜";
    private string _itemEmptyHint = "先建一个文件柜，比如：工作台、样品柜、文件柜";
    private readonly HashSet<long> _collapsedCabinetIds = [];
    private Dictionary<long, string> _cabinetPaths = [];
    private IReadOnlyList<CabinetOption> _allCabinetOptions = [];
    private const string UncategorizedFilterValue = "__uncategorized__";
    private string _archiveSearch = "";
    private IReadOnlyList<TaskItem> _archivedCache = [];
    private int _archivedCount;
    private bool _archiveEmptyVisible = true;
    private string _archiveEmptyTitle = "还没有归档任务";
    private string _archiveEmptyHint = "在「已完成」泳道把卡片归档后，会出现在这里，可搜索、可恢复。";
    private string _archiveSummaryText = "共 0 项";

    public BoardViewModel(
        BoardRepository repository,
        ItemRepository items,
        SettingsRepository settings)
    {
        _repository = repository;
        _items = items;
        _settings = settings;
        var edge = settings.Get("bar.edge");
        _barFloating = settings.Get("bar.floating") == "1";
        _barHorizontal = settings.Get("bar.orientation") == "horizontal";
        _barEdge = edge is "left" or "right" or "top" or "bottom" ? edge : "";
        if (_barEdge.Length == 0 && !_barFloating)
        {
            _barEdge = _barHorizontal ? "top" : "right";
        }

        _barFloatLeft = ParseBarPosition(settings.Get("bar.float.left"));
        _barFloatTop = ParseBarPosition(settings.Get("bar.float.top"));
        _barStageIds.AddRange(ParseStageIds(settings.Get("bar.stages")));
        _panelPinned = settings.Get("panel.pinned") == "1";
        _barPinned = settings.Get("bar.pinned") == "1";
        _barForm = settings.Get("bar.form") == "edge" ? "edge" : "pet";
        _petLeft = ParseBarPosition(settings.Get("bar.pet.left"));
        _petTop = ParseBarPosition(settings.Get("bar.pet.top"));
        _petTopmost = settings.Get("bar.pet.topmost") != "0";
        _petRemind = settings.Get("bar.pet.remind") != "0";
        _petQuips = settings.Get("bar.pet.quips") != "0";
        _focusTaskId = settings.Get("bar.pet.focus") is { Length: > 0 } focus ? focus : null;

        // 下拉框按引用匹配选中项，这里换成集合里的实例，避免初始值不在列表里导致空白。
        _itemStatusFilter = ItemStatusFilters[0];
        _itemSort = ItemSortOptions[0];
        _itemPageSize = ItemPageSizes[0];
    }

    public ObservableCollection<LaneRowViewModel> Lanes { get; } = [];
    public ObservableCollection<ArchivedTaskViewModel> ArchivedTasks { get; } = [];
    public ObservableCollection<StageHeaderViewModel> Stages { get; } = [];
    public ObservableCollection<UrgentTaskInfo> UrgentTasks { get; } = [];
    public ObservableCollection<LaneStatViewModel> LaneStats { get; } = [];
    public ObservableCollection<PriorityStatViewModel> PriorityStats { get; } = [];
    public ObservableCollection<DueItemViewModel> DueTasks { get; } = [];
    public ObservableCollection<WeekBarViewModel> WeekBars { get; } = [];
    public ObservableCollection<CalendarDayViewModel> CalendarDays { get; } = [];
    public ObservableCollection<CompletedTaskViewModel> CalendarTasks { get; } = [];
    public ObservableCollection<RecordDayViewModel> Records { get; } = [];
    public ObservableCollection<RecordTaskOption> RecordTaskOptions { get; } = [];
    public ObservableCollection<CabinetViewModel> Cabinets { get; private set; } = [];
    public ObservableCollection<CabinetViewModel> SubCabinets { get; } = [];
    /// <summary>子柜卡片流：真实子柜 + 末尾一条虚线「新建子文件柜」（Id = 0）。</summary>
    public ObservableCollection<CabinetViewModel> SubCabinetTiles { get; } = [];
    public IReadOnlyList<CabinetOption> AllCabinetOptions => _allCabinetOptions;
    public ObservableCollection<ItemViewModel> VisibleItems { get; } = [];
    public ObservableCollection<ItemFilterOption> ItemCategoryFilters { get; } = [];
    public ObservableCollection<ItemFilterOption> ItemSpotFilters { get; } = [];
    public ObservableCollection<ItemFilterOption> ItemStatusFilters { get; } =
    [
        new("", "全部状态"),
        new(ItemStatus.Normal, ItemStatus.Normal),
        new(ItemStatus.OutOfStock, ItemStatus.OutOfStock)
    ];
    public ObservableCollection<ItemFilterOption> ItemSortOptions { get; } =
    [
        new("updated", "最近更新"),
        new("name", "名称"),
        new("category", "分类")
    ];
    public ObservableCollection<ItemFilterOption> ItemPageSizes { get; } =
    [
        new("10", "10 条/页"),
        new("20", "20 条/页"),
        new("50", "50 条/页")
    ];
    public ObservableCollection<PersonViewModel> Persons { get; } = [];
    public ObservableCollection<OwnerFilterOption> OwnerFilters { get; } = [];
    public ObservableCollection<StageFilterOption> StageFilters { get; } = [];
    public ObservableCollection<PluginItemViewModel> PluginItems { get; } = [];

    private int _pluginUpdateCount;
    public int PluginUpdateCount
    {
        get => _pluginUpdateCount;
        private set
        {
            if (SetProperty(ref _pluginUpdateCount, value))
            {
                OnPropertyChanged(nameof(HasPluginUpdates));
                OnPropertyChanged(nameof(PluginUpdateBadgeText));
            }
        }
    }

    public bool HasPluginUpdates => _pluginUpdateCount > 0;

    public string PluginUpdateBadgeText => $"更新 {_pluginUpdateCount}";
    public ObservableCollection<PanelTaskViewModel> PanelUrgent { get; } = [];
    public ObservableCollection<PanelTaskViewModel> PanelDoing { get; } = [];
    public ObservableCollection<PanelTaskViewModel> PanelToday { get; } = [];
    public ObservableCollection<BarStageViewModel> BarStages { get; } = [];

    public double OverallProgress
    {
        get => _overallProgress;
        private set => SetProperty(ref _overallProgress, value);
    }

    public int TotalTasks
    {
        get => _totalTasks;
        private set => SetProperty(ref _totalTasks, value);
    }

    public int OpenTasks
    {
        get => _openTasks;
        private set => SetProperty(ref _openTasks, value);
    }

    public int DoneTasks
    {
        get => _doneTasks;
        private set
        {
            if (SetProperty(ref _doneTasks, value))
            {
                OnPropertyChanged(nameof(CanArchiveDone));
            }
        }
    }

    public int UrgentCount
    {
        get => _urgentCount;
        private set => SetProperty(ref _urgentCount, value);
    }

    public int OverdueCount
    {
        get => _overdueCount;
        private set => SetProperty(ref _overdueCount, value);
    }

    public int StageCount
    {
        get => _stageCount;
        private set => SetProperty(ref _stageCount, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public string StageSummary
    {
        get => _stageSummary;
        private set => SetProperty(ref _stageSummary, value);
    }

    public bool CanAddStage => Stages.Count < BoardRepository.MaxStages;

    public string AddStageSlotText => CanAddStage ? "＋ 添加泳道" : $"已满 {BoardRepository.MaxStages} 条";

    public string AddStageSlotTooltip => CanAddStage
        ? $"添加泳道（最多 {BoardRepository.MaxStages} 条）"
        : $"泳道最多 {BoardRepository.MaxStages} 条，先删除一条";

    /// <summary>分组数 ≤1 时不显示分组侧栏，泳道列铺满。</summary>
    public GridLength GroupColumnWidth
    {
        get => _groupColumnWidth;
        private set => SetProperty(ref _groupColumnWidth, value);
    }

    /// <summary>看板筛选：关键字命中标题/备注/标签/人员；多个词按空格拆分，全部命中才显示。</summary>
    public string BoardSearch
    {
        get => _boardSearch;
        set
        {
            if (SetProperty(ref _boardSearch, value ?? ""))
            {
                RefreshBoardFilter();
            }
        }
    }

    public string BoardPriorityFilter
    {
        get => _boardPriority;
        set
        {
            var next = value is "urgent" or "high" or "normal" ? value : "all";
            if (SetProperty(ref _boardPriority, next))
            {
                RefreshBoardFilter();
            }
        }
    }

    public string BoardOwnerFilter
    {
        get => _boardOwner;
        set
        {
            if (SetProperty(ref _boardOwner, value ?? ""))
            {
                RefreshBoardFilter();
            }
        }
    }

    /// <summary>泳道筛选："all" 全部泳道，"open" 未完成（不含已完成泳道），其余为泳道 Id。</summary>
    public string BoardStageFilter
    {
        get => _boardStage;
        set
        {
            var next = value == "open"
                ? "open"
                : long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0
                    ? value!
                    : "all";
            if (SetProperty(ref _boardStage, next))
            {
                RefreshBoardFilter();
            }
        }
    }

    public string BoardDueFilter
    {
        get => _boardDue;
        set
        {
            var next = value is "overdue" or "today" or "week" ? value : "all";
            if (SetProperty(ref _boardDue, next))
            {
                RefreshBoardFilter();
            }
        }
    }

    public bool HasBoardFilter =>
        _boardSearch.Trim().Length > 0
        || _boardPriority != "all"
        || _boardOwner.Length > 0
        || _boardStage != "all"
        || _boardDue != "all";

    public string BoardFilterSummary
    {
        get => _boardFilterSummary;
        private set => SetProperty(ref _boardFilterSummary, value);
    }

    public void ClearBoardFilter()
    {
        _boardSearch = "";
        _boardPriority = "all";
        _boardOwner = "";
        _boardStage = "all";
        _boardDue = "all";
        OnPropertyChanged(nameof(BoardSearch));
        OnPropertyChanged(nameof(BoardPriorityFilter));
        OnPropertyChanged(nameof(BoardOwnerFilter));
        OnPropertyChanged(nameof(BoardStageFilter));
        OnPropertyChanged(nameof(BoardDueFilter));
        RefreshBoardFilter();
    }

    /// <summary>归档搜索：标题、备注、标签、负责人/参与人、分组与泳道名都参与匹配。</summary>
    public string ArchiveSearch
    {
        get => _archiveSearch;
        set
        {
            if (SetProperty(ref _archiveSearch, value ?? ""))
            {
                RebuildArchiveView();
            }
        }
    }

    public int ArchivedCount
    {
        get => _archivedCount;
        private set => SetProperty(ref _archivedCount, value);
    }

    public bool HasArchivedTasks => _archivedCount > 0;

    public bool ArchiveEmptyVisible
    {
        get => _archiveEmptyVisible;
        private set => SetProperty(ref _archiveEmptyVisible, value);
    }

    public string ArchiveEmptyTitle
    {
        get => _archiveEmptyTitle;
        private set => SetProperty(ref _archiveEmptyTitle, value);
    }

    public string ArchiveEmptyHint
    {
        get => _archiveEmptyHint;
        private set => SetProperty(ref _archiveEmptyHint, value);
    }

    public string ArchiveSummaryText
    {
        get => _archiveSummaryText;
        private set => SetProperty(ref _archiveSummaryText, value);
    }

    /// <summary>看板是否有一键归档的目标（已完成任务）。</summary>
    public bool CanArchiveDone => _doneTasks > 0;

    /// <summary>只重建表头计数与泳道矩阵，不重新读库；筛选切换即时生效。</summary>
    private void RefreshBoardFilter()
    {
        OnPropertyChanged(nameof(HasBoardFilter));
        if (_board is null)
        {
            return;
        }

        BuildStageHeaders(_board);
        BuildLanes(_board);
        var matched = VisibleTasks(_board).Count();
        BoardFilterSummary = HasBoardFilter ? $"筛出 {matched} / {_board.Tasks.Count} 项" : "";
    }

    private IEnumerable<TaskItem> VisibleTasks(Board board) => board.Tasks.Where(MatchesBoardFilter);

    private bool MatchesBoardFilter(TaskItem task)
    {
        if (_boardPriority != "all" && !TaskPriorityInfo.Matches(task.Priority, PriorityOf(_boardPriority)))
        {
            return false;
        }

        if (_boardOwner.Length > 0 && !IsOnTask(task, _boardOwner))
        {
            return false;
        }

        if (_boardStage == "open")
        {
            if (IsCompleted(task, _doneStageIds))
            {
                return false;
            }
        }
        else if (_boardStage != "all")
        {
            if (!long.TryParse(_boardStage, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stageId)
                || task.StageId != stageId)
            {
                return false;
            }
        }

        if (_boardDue != "all")
        {
            if (task.EndAt is null)
            {
                return false;
            }

            var date = task.EndAt.Value.ToLocalTime().Date;
            var today = DateTimeOffset.Now.Date;
            var done = IsCompleted(task, _doneStageIds);
            var match = _boardDue switch
            {
                "overdue" => !done && date < today,
                "today" => date == today,
                "week" => !done && date >= today && date <= today.AddDays(7),
                _ => true
            };
            if (!match)
            {
                return false;
            }
        }

        var search = _boardSearch.Trim();
        if (search.Length > 0)
        {
            var haystack = task.Title + "\n" + (task.Note ?? "") + "\n" + (task.Owner ?? "") + "\n"
                + string.Join('\n', task.Tags) + "\n" + string.Join('\n', task.Members) + "\n"
                + string.Join('\n', task.Subtasks.Select(subtask => subtask.Title));
            foreach (var term in search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (haystack.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) < 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static TaskPriority PriorityOf(string value) => value switch
    {
        "urgent" => TaskPriority.Urgent,
        "high" => TaskPriority.High,
        _ => TaskPriority.Normal
    };

    private static bool IsOnTask(TaskItem task, string personId) =>
        string.Equals(task.OwnerId, personId, StringComparison.Ordinal)
        || task.MemberIds.Contains(personId, StringComparer.Ordinal);

    public string WeekSummary
    {
        get => _weekSummary;
        private set => SetProperty(ref _weekSummary, value);
    }

    public string CalendarTitle
    {
        get => _calendarTitle;
        private set => SetProperty(ref _calendarTitle, value);
    }

    public string CalendarMonthSummary
    {
        get => _calendarMonthSummary;
        private set => SetProperty(ref _calendarMonthSummary, value);
    }

    public string CalendarSelectedTitle
    {
        get => _calendarSelectedTitle;
        private set => SetProperty(ref _calendarSelectedTitle, value);
    }

    public string CalendarSelectedSummary
    {
        get => _calendarSelectedSummary;
        private set => SetProperty(ref _calendarSelectedSummary, value);
    }

    public string RecordCountText
    {
        get => _recordCountText;
        private set => SetProperty(ref _recordCountText, value);
    }

    public int ItemAllCount
    {
        get => _itemAll;
        private set => SetProperty(ref _itemAll, value);
    }

    public int PersonAllCount => Persons.Count;

    public bool HasPersons => Persons.Count > 0;

    /// <summary>人物超过 8 张才显示搜索框。</summary>
    public bool ShowPersonTools => Persons.Count > 8;

    public ObservableCollection<PersonViewModel> FilteredPersons { get; } = [];

    public int CabinetCount
    {
        get => _itemCabinetCount;
        private set => SetProperty(ref _itemCabinetCount, value);
    }

    public bool HasCabinets
    {
        get => _hasCabinets;
        private set => SetProperty(ref _hasCabinets, value);
    }

    public bool IsItemCabinetMode
    {
        get => _isItemCabinetMode;
        private set
        {
            if (SetProperty(ref _isItemCabinetMode, value))
            {
                OnPropertyChanged(nameof(IsItemAllMode));
            }
        }
    }

    public bool IsItemAllMode => !IsItemCabinetMode;

    public string SelectedCabinetName
    {
        get => _selectedCabinetName;
        private set => SetProperty(ref _selectedCabinetName, value);
    }

    public Brush SelectedCabinetBrush
    {
        get => _selectedCabinetBrush;
        private set => SetProperty(ref _selectedCabinetBrush, value);
    }

    public string SelectedCabinetCountText
    {
        get => _selectedCabinetCount;
        private set => SetProperty(ref _selectedCabinetCount, value);
    }

    public ItemFilterOption SelectedCategoryFilter
    {
        get => _itemCategoryFilter;
        set
        {
            if (value is null || value.Value == _itemCategoryFilter.Value)
            {
                if (value is not null)
                {
                    _itemCategoryFilter = value;
                }

                return;
            }

            _itemCategoryFilter = value;
            OnPropertyChanged();
            if (!_itemFilterSync)
            {
                ResetItemPage();
            }
        }
    }

    public ItemFilterOption SelectedSpotFilter
    {
        get => _itemSpotFilter;
        set
        {
            if (value is null || value.Value == _itemSpotFilter.Value)
            {
                if (value is not null)
                {
                    _itemSpotFilter = value;
                }

                return;
            }

            _itemSpotFilter = value;
            OnPropertyChanged();
            if (!_itemFilterSync)
            {
                ResetItemPage();
            }
        }
    }

    public ItemFilterOption SelectedStatusFilter
    {
        get => _itemStatusFilter;
        set
        {
            if (value is null || value.Value == _itemStatusFilter.Value)
            {
                if (value is not null)
                {
                    _itemStatusFilter = value;
                }

                return;
            }

            _itemStatusFilter = value;
            OnPropertyChanged();
            if (!_itemFilterSync)
            {
                ResetItemPage();
            }
        }
    }

    public ItemFilterOption SelectedSortOption
    {
        get => _itemSort;
        set
        {
            if (value is null || value.Value == _itemSort.Value)
            {
                return;
            }

            _itemSort = value;
            OnPropertyChanged();
            ResetItemPage();
        }
    }

    public ItemFilterOption SelectedPageSize
    {
        get => _itemPageSize;
        set
        {
            if (value is null || value.Value == _itemPageSize.Value)
            {
                return;
            }

            _itemPageSize = value;
            OnPropertyChanged();
            ResetItemPage();
        }
    }

    public bool IsItemListView
    {
        get => _itemListView;
        private set
        {
            if (SetProperty(ref _itemListView, value))
            {
                OnPropertyChanged(nameof(IsItemGridView));
            }
        }
    }

    public bool IsItemGridView => !_itemListView;

    public void SetItemViewMode(bool listView)
    {
        if (_itemListView != listView)
        {
            IsItemListView = listView;
        }
    }

    public bool CabinetItemsVisible
    {
        get => _cabinetItemsVisible;
        private set
        {
            if (SetProperty(ref _cabinetItemsVisible, value))
            {
                OnPropertyChanged(nameof(ItemListVisible));
            }
        }
    }

    public bool ItemListVisible => CabinetItemsVisible;

    public string ItemFooterText => $"共 {_itemFilteredCount} 项 · 已选 {_itemSelectedCount} 项";

    public bool HasSelection => _itemSelectedCount > 0;

    public int ItemSelectedCount => _itemSelectedCount;

    public string ItemPageText => $"{_itemPage} / {_itemPageCount}";

    public bool CanGoPrevItemPage => _itemPage > 1;

    public bool CanGoNextItemPage => _itemPage < _itemPageCount;

    public bool ArePageItemsSelected
    {
        get => VisibleItems.Count > 0 && VisibleItems.All(item => item.IsSelected);
        set
        {
            var target = value;
            _itemSelectionSync = true;
            try
            {
                foreach (var item in VisibleItems)
                {
                    item.IsSelected = target;
                }
            }
            finally
            {
                _itemSelectionSync = false;
            }

            UpdateItemSelectionState();
        }
    }

    public string ItemEmptyTitle
    {
        get => _itemEmptyTitle;
        private set => SetProperty(ref _itemEmptyTitle, value);
    }

    public string ItemEmptyHint
    {
        get => _itemEmptyHint;
        private set => SetProperty(ref _itemEmptyHint, value);
    }

    public string BarEdge
    {
        get => _barEdge;
        set
        {
            if (value is not ("left" or "right" or "top" or "bottom"))
            {
                return;
            }

            if (SetProperty(ref _barEdge, value))
            {
                _settings.Set("bar.edge", value);
            }
        }
    }

    public bool BarFloating => _barFloating;
    public bool BarHorizontal => _barHorizontal;
    public double BarFloatLeft => _barFloatLeft;
    public double BarFloatTop => _barFloatTop;

    public void SetBarPlacement(string edge, bool floating, double left, double top, bool horizontal)
    {
        _barFloating = floating;
        _barHorizontal = horizontal;
        if (floating)
        {
            _barFloatLeft = left;
            _barFloatTop = top;
            _settings.Set("bar.float.left", left.ToString("0.##", CultureInfo.InvariantCulture));
            _settings.Set("bar.float.top", top.ToString("0.##", CultureInfo.InvariantCulture));
        }

        _settings.Set("bar.floating", floating ? "1" : "0");
        _settings.Set("bar.orientation", horizontal ? "horizontal" : "vertical");

        var stored = floating || edge is not ("left" or "right" or "top" or "bottom") ? "" : edge;
        if (SetProperty(ref _barEdge, stored, nameof(BarEdge)))
        {
            _settings.Set("bar.edge", stored);
        }
    }

    private static double ParseBarPosition(string? raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

    public bool PanelPinned
    {
        get => _panelPinned;
        set
        {
            if (SetProperty(ref _panelPinned, value))
            {
                _settings.Set("panel.pinned", value ? "1" : "0");
            }
        }
    }

    /// <summary>边条固定：常驻显示，不随鼠标移开自动隐藏。</summary>
    public bool BarPinned
    {
        get => _barPinned;
        set
        {
            if (SetProperty(ref _barPinned, value))
            {
                _settings.Set("bar.pinned", value ? "1" : "0");
            }
        }
    }

    /// <summary>驻留形态：pet 阿标（默认），edge 边条。缺省或非法值一律当阿标。</summary>
    public string BarForm
    {
        get => _barForm;
        set
        {
            if (value is not ("edge" or "pet"))
            {
                return;
            }

            if (SetProperty(ref _barForm, value))
            {
                _settings.Set("bar.form", value);
                OnPropertyChanged(nameof(IsPetForm));
            }
        }
    }

    public bool IsPetForm => _barForm == "pet";

    /// <summary>桌宠位置（DIP）；NaN 表示还没放过，用工作区右下角的默认位置。</summary>
    public double PetLeft => _petLeft;
    public double PetTop => _petTop;

    public void SetPetPosition(double left, double top)
    {
        _petLeft = left;
        _petTop = top;
        _settings.Set("bar.pet.left", left.ToString("0.##", CultureInfo.InvariantCulture));
        _settings.Set("bar.pet.top", top.ToString("0.##", CultureInfo.InvariantCulture));
    }

    /// <summary>桌宠始终置顶；关掉后是「不挡窗口」，会被最大化窗口盖住。</summary>
    public bool PetTopmost
    {
        get => _petTopmost;
        set
        {
            if (SetProperty(ref _petTopmost, value))
            {
                _settings.Set("bar.pet.topmost", value ? "1" : "0");
            }
        }
    }

    /// <summary>出现逾期或紧急任务时主动说一次。</summary>
    public bool PetRemind
    {
        get => _petRemind;
        set
        {
            if (SetProperty(ref _petRemind, value))
            {
                _settings.Set("bar.pet.remind", value ? "1" : "0");
                if (!value)
                {
                    _petAlertLines.Clear();
                    OnPropertyChanged(nameof(HasPetAlerts));
                }
            }
        }
    }

    /// <summary>每隔十几分钟冒一句随机段子。</summary>
    public bool PetQuips
    {
        get => _petQuips;
        set
        {
            if (SetProperty(ref _petQuips, value))
            {
                _settings.Set("bar.pet.quips", value ? "1" : "0");
            }
        }
    }

    /// <summary>盯住的任务 id；「盯住」不改任务的任何字段。</summary>
    public string? FocusTaskId => _focusTaskId;

    /// <summary>盯住的任务现在显示在胶囊小方块上的内容；没盯或任务已完成、已删除时为 null。</summary>
    public PetFocusInfo? FocusTask
    {
        get => _focusTask;
        private set => SetProperty(ref _focusTask, value);
    }

    public void SetFocusTask(string? taskId)
    {
        if (taskId == _focusTaskId)
        {
            return;
        }

        _focusTaskId = taskId;
        _settings.Set("bar.pet.focus", taskId ?? "");
        OnPropertyChanged(nameof(FocusTaskId));
        RefreshFocusTask();
    }

    /// <summary>桌宠当前情绪，任务一变就重算。「开心」是瞬时状态，由 <see cref="PetHappy"/> 触发、窗口计时。</summary>
    public PetState PetState
    {
        get => _petState;
        private set => SetProperty(ref _petState, value);
    }

    /// <summary>完成数比上一次多：任何地方完成了一个任务。</summary>
    public event EventHandler? PetHappy;

    /// <summary>还有等着说的提醒。</summary>
    public bool HasPetAlerts => _petAlertLines.Count > 0;

    /// <summary>取走下一条提醒（提醒气泡 6 秒收起后再取）。</summary>
    public PetAlertLine? TakePetAlert()
    {
        if (!_petAlertLines.TryDequeue(out var line))
        {
            return null;
        }

        OnPropertyChanged(nameof(HasPetAlerts));
        return line;
    }

    /// <summary>插件启停变更（设置页 Toggle），AppController 据此刷新边条。</summary>
    public event EventHandler? PluginsChanged;

    public void LoadPluginItems(IReadOnlyList<PluginManagedItem> items)
    {
        PluginItems.Clear();
        foreach (var item in items)
        {
            var vm = new PluginItemViewModel(item);
            vm.BindEnabledChanged(SetPluginEnabled);
            vm.UpdateStateChanged += OnPluginUpdateStateChanged;
            PluginItems.Add(vm);
        }

        RefreshPluginUpdateCount();
    }

    public void RefreshPluginUpdateCount() =>
        PluginUpdateCount = PluginItems.Count(item => item.NeedsUpdate);

    private void OnPluginUpdateStateChanged(object? sender, EventArgs e) =>
        RefreshPluginUpdateCount();

    public void SetPluginEnabled(string id, bool enabled)
    {
        // settings 是唯一事实源；写完后同步内存条目并通知边条刷新
        var raw = GetSetting("plugins.disabled");
        var ids = raw?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList() ?? [];
        bool changed;
        if (enabled)
        {
            changed = ids.RemoveAll(item => string.Equals(item, id, StringComparison.Ordinal)) > 0;
        }
        else if (!ids.Contains(id, StringComparer.Ordinal))
        {
            ids.Add(id);
            changed = true;
        }
        else
        {
            changed = false;
        }
        if (changed)
        {
            SetSetting("plugins.disabled", string.Join(',', ids));
            if (PluginItems.FirstOrDefault(plugin => plugin.Id == id) is { } item)
            {
                item.SetEnabledSilently(enabled);
            }
        }

        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public string? GetSetting(string key) =>
        _settings.Get(key) is { Length: > 0 } value ? value : null;

    public void SetSetting(string key, string value) =>
        _settings.Set(key, value);

    public double GetBarOffset(string edge)
    {
        var key = "bar.offset." + (edge is "left" or "right" or "top" or "bottom" ? edge : "right");
        return double.TryParse(_settings.Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : double.NaN;
    }

    public void SetBarOffset(string edge, double value)
    {
        var key = "bar.offset." + (edge is "left" or "right" or "top" or "bottom" ? edge : "right");
        _settings.Set(key, value.ToString("0.##", CultureInfo.InvariantCulture));
    }

    public bool PinBarStage(long stageId)
    {
        if (!Stages.Any(stage => stage.Id == stageId) || _barStageIds.Contains(stageId))
        {
            return false;
        }

        _barStageIds.Add(stageId);
        SaveBarStageIds();
        BuildBarStages();
        return true;
    }

    public bool UnpinBarStage(long stageId)
    {
        if (!_barStageIds.Remove(stageId))
        {
            return false;
        }

        SaveBarStageIds();
        BuildBarStages();
        return true;
    }

    private void BuildBarStages()
    {
        BarStages.Clear();
        var kept = new List<long>();
        foreach (var stageId in _barStageIds)
        {
            var stage = Stages.FirstOrDefault(item => item.Id == stageId);
            if (stage is null || kept.Contains(stageId))
            {
                continue;
            }

            kept.Add(stageId);
            // 边条胶囊展示全局计数，不受看板筛选影响
            var count = _board is { } board
                ? board.Tasks.Count(task => task.StageId == stageId)
                : stage.Count;
            BarStages.Add(new BarStageViewModel(stage.Id, stage.Name, count, stage.ColorHex));
        }

        if (kept.Count != _barStageIds.Count)
        {
            _barStageIds.Clear();
            _barStageIds.AddRange(kept);
            SaveBarStageIds();
        }
    }

    private void SaveBarStageIds() =>
        _settings.Set("bar.stages", string.Join(',', _barStageIds));

    private static IEnumerable<long> ParseStageIds(string? raw) =>
        (raw ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(id => id > 0)
            .Distinct();

    private void BuildStageHeaders(Board board)
    {
        var stageCounts = VisibleTasks(board)
            .GroupBy(task => task.StageId)
            .ToDictionary(group => group.Key, group => group.Count());

        Stages.Clear();
        foreach (var stage in board.Stages)
        {
            Stages.Add(new StageHeaderViewModel(stage, stageCounts.GetValueOrDefault(stage.Id)));
        }
    }

    private void BuildLanes(Board board)
    {
        var visible = VisibleTasks(board).ToList();
        Lanes.Clear();
        LaneStats.Clear();
        foreach (var lane in board.Lanes)
        {
            var row = new LaneRowViewModel(lane.Id, lane.Name, lane.Color, board.Stages.Count, board.Lanes.Count > 1);
            var laneTasks = visible.Where(task => task.LaneId == lane.Id).ToList();
            foreach (var stage in board.Stages)
            {
                var tasks = laneTasks
                    .Where(task => task.StageId == stage.Id)
                    .OrderBy(task => task.SortOrder)
                    .ThenBy(task => task.CreatedAt)
                    .Select(task => new TaskCardViewModel(
                        task, lane.Name, stage.Name, stage.IsDone, stage.Color, stage.IsStart))
                    .ToList();
                var hiddenByFilter = tasks.Count == 0
                                     && board.Tasks.Any(task => task.LaneId == lane.Id && task.StageId == stage.Id);
                row.Cells.Add(new StageCellViewModel(
                    lane.Id, stage.Id, stage.Name, stage.Color, stage.RequiresReason, tasks, hiddenByFilter));
            }

            var laneDone = laneTasks.Count(task => IsCompleted(task, _doneStageIds));
            var laneProgress = Math.Round(ProgressCalculator.Overall(laneTasks, _doneStageIds), 1);
            row.Progress = laneProgress;
            row.ProgressText = $"{laneProgress:0.#}%";
            row.DetailText = $"{laneTasks.Count} 项任务 · {laneProgress:0.#}%";
            Lanes.Add(row);

            LaneStats.Add(new LaneStatViewModel
            {
                Name = lane.Name,
                ColorBrush = UiPalette.Get(lane.Color),
                DetailText = $"{laneDone} / {laneTasks.Count} 项 · {laneProgress:0.#}%",
                Progress = laneProgress,
                ProgressText = $"{laneProgress:0.#}%"
            });
        }
    }

    private void ReloadArchive()
    {
        _archivedCache = _repository.LoadArchivedTasks();
        ArchivedCount = _archivedCache.Count;
        OnPropertyChanged(nameof(HasArchivedTasks));
        RebuildArchiveView();
    }

    /// <summary>内存里按关键字过滤归档列表，输入时无需重新读库。</summary>
    private void RebuildArchiveView()
    {
        var laneNames = _board?.Lanes.ToDictionary(lane => lane.Id, lane => lane.Name) ?? [];
        var stageNames = _board?.Stages.ToDictionary(stage => stage.Id, stage => stage.Name) ?? [];
        var terms = _archiveSearch.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        ArchivedTasks.Clear();
        foreach (var task in _archivedCache)
        {
            if (terms.Length > 0)
            {
                var lane = laneNames.TryGetValue(task.LaneId, out var laneName) ? laneName : "";
                var stage = stageNames.TryGetValue(task.StageId, out var stageName) ? stageName : "";
                var haystack = task.Title + "\n" + (task.Note ?? "") + "\n" + (task.Owner ?? "") + "\n"
                               + string.Join('\n', task.Tags) + "\n" + string.Join('\n', task.Members) + "\n"
                               + string.Join('\n', task.Subtasks.Select(subtask => subtask.Title)) + "\n"
                               + lane + "\n" + stage;
                var hit = true;
                foreach (var term in terms)
                {
                    if (haystack.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) < 0)
                    {
                        hit = false;
                        break;
                    }
                }

                if (!hit)
                {
                    continue;
                }
            }

            ArchivedTasks.Add(new ArchivedTaskViewModel(
                task,
                laneNames.TryGetValue(task.LaneId, out var laneText) ? laneText : "未知分组",
                stageNames.TryGetValue(task.StageId, out var stageText) ? stageText : "已完成"));
        }

        ArchiveEmptyVisible = ArchivedTasks.Count == 0;
        if (_archivedCount == 0)
        {
            ArchiveEmptyTitle = "还没有归档任务";
            ArchiveEmptyHint = "在「已完成」泳道把卡片归档后，会出现在这里，可搜索、可恢复。";
            ArchiveSummaryText = "共 0 项";
        }
        else if (ArchivedTasks.Count == 0)
        {
            ArchiveEmptyTitle = "没有匹配的归档任务";
            ArchiveEmptyHint = "换个关键词试试，标题、备注、标签、负责人都能搜。";
            ArchiveSummaryText = $"筛出 0 / {_archivedCount} 项";
        }
        else
        {
            ArchiveSummaryText = terms.Length > 0
                ? $"筛出 {ArchivedTasks.Count} / {_archivedCount} 项"
                : $"共 {_archivedCount} 项";
        }
    }

    public void Reload()
    {
        var board = _repository.LoadBoard();
        var doneStageIds = board.Stages.Where(stage => stage.IsDone).Select(stage => stage.Id).ToHashSet();
        _board = board;
        _doneStageIds = doneStageIds;
        SyncStageFilters(board);

        BuildStageHeaders(board);
        StageCount = Math.Max(1, board.Stages.Count);
        OnPropertyChanged(nameof(CanAddStage));
        OnPropertyChanged(nameof(AddStageSlotText));
        OnPropertyChanged(nameof(AddStageSlotTooltip));
        BuildLanes(board);
        BoardFilterSummary = HasBoardFilter
            ? $"筛出 {VisibleTasks(board).Count()} / {board.Tasks.Count} 项"
            : "";

        var summary = ProgressCalculator.Summarize(board.Tasks, board.Stages);
        TotalTasks = summary.Total;
        DoneTasks = summary.Completed;
        OpenTasks = summary.Total - summary.Completed;
        OverallProgress = summary.OverallProgress;
        SummaryText = summary.Total == 0
            ? "还没有任务，先加一条吧"
            : $"{summary.Total} 项任务 · {summary.Total - summary.Completed} 项未完成 · " +
              $"{board.Tasks.Count(task => !IsCompleted(task, doneStageIds) && TaskPriorityInfo.HasUrgent(task.Priority))} 项紧急";
        StageSummary = $"{board.Lanes.Count} 个分组 · {board.Stages.Count} 条泳道 · 数据保存在本机";
        GroupColumnWidth = board.Lanes.Count > 1 ? new GridLength(132) : new GridLength(0);

        var urgent = board.Tasks
            .Where(task => !IsCompleted(task, doneStageIds) && TaskPriorityInfo.HasUrgent(task.Priority))
            .OrderBy(task => task.EndAt is null)
            .ThenBy(task => task.EndAt)
            .ToList();
        UrgentCount = urgent.Count;
        UrgentTasks.Clear();
        foreach (var task in urgent)
        {
            var due = DueDisplay.Describe(task.EndAt);
            UrgentTasks.Add(new UrgentTaskInfo(
                task.Id,
                task.Title,
                TaskMeta(board, task),
                string.IsNullOrEmpty(due.Text) ? "未设结束" : due.Text,
                UiPalette.Get(string.IsNullOrEmpty(due.Text) ? "#66748A" : due.Color)));
        }

        var overdue = board.Tasks
            .Where(task => !IsCompleted(task, doneStageIds)
                           && task.EndAt is not null
                           && task.EndAt.Value.ToLocalTime().Date < DateTimeOffset.Now.Date)
            .OrderBy(task => task.EndAt)
            .ToList();
        OverdueCount = overdue.Count;

        BuildPanel(board, doneStageIds, urgent);
        BuildPriorityStats(board.Tasks);
        BuildDueList(board, doneStageIds);
        ReloadArchive();
        // 归档只是把任务移出看板，完成历史仍应保留已归档的完成任务
        var completionHistory = board.Tasks.Concat(_archivedCache).ToList();
        BuildWeekBars(completionHistory, doneStageIds);
        BuildCalendar(completionHistory, doneStageIds);
        LoadRecords();
        ReloadItems();
        ReloadPersons(board);
        UpdatePet(board, doneStageIds, urgent, overdue, summary.Completed);
        BuildBarStages();
        TasksReloaded?.Invoke(this, EventArgs.Empty);
    }

    // ---- 桌宠：情绪、盯住、主动提醒、开心。状态是数据的纯函数，任何入口改了任务都会走到 Reload ----

    private void UpdatePet(Board board, IReadOnlySet<long> doneStageIds, List<TaskItem> urgent, List<TaskItem> overdue, int completed)
    {
        // 盯住的任务完成或删除后自动取消
        if (_focusTaskId is not null && FindFocusTask(board, doneStageIds) is null)
        {
            SetFocusTask(null);
        }
        else
        {
            RefreshFocusTask();
        }

        // 刚出现的逾期、紧急任务各说一次；启动时先认一遍现有的，不把老任务当成「刚出现」
        var overdueIds = overdue.Select(task => task.Id).ToHashSet();
        var fresh = _petAlerts.Take(overdueIds.Concat(urgent.Select(task => task.Id)).ToArray());
        if (_alertBaseline && _petRemind && fresh.Count > 0)
        {
            foreach (var id in fresh)
            {
                var overdueTask = overdue.FirstOrDefault(task => task.Id == id);
                var text = overdueTask is not null
                    ? $"「{overdueTask.Title}」已经{DueDisplay.Describe(overdueTask.EndAt).Text}了"
                    : $"「{urgent.First(task => task.Id == id).Title}」是紧急任务";
                _petAlertLines.Enqueue(new PetAlertLine(id, text));
            }

            OnPropertyChanged(nameof(HasPetAlerts));
        }

        _alertBaseline = true;

        // 完成数比上一次多，就是任何地方完成了一个任务
        if (_doneBaseline >= 0 && completed > _doneBaseline)
        {
            PetHappy?.Invoke(this, EventArgs.Empty);
        }

        _doneBaseline = completed;
        PetState = urgent.Count > 0 || overdue.Count > 0 ? PetState.Alert
            : PanelDoing.Count > 0 ? PetState.Working
            : OpenTasks > 0 ? PetState.Calm
            : PetState.Empty;
    }

    private TaskItem? FindFocusTask(Board board, IReadOnlySet<long> doneStageIds) =>
        _focusTaskId is null
            ? null
            : board.Tasks.FirstOrDefault(task => task.Id == _focusTaskId && !IsCompleted(task, doneStageIds));

    private void RefreshFocusTask()
    {
        var task = _focusTaskId is null ? null : _repository.LoadTask(_focusTaskId);
        FocusTask = task is null ? null : new PetFocusInfo(task.Id, task.Title, task.Progress, task.CardColor);
    }

    /// <summary>看板数据整体刷新完成（拖拽换阶段、保存、完成、删除等都会触发）。</summary>
    public event EventHandler? TasksReloaded;

    /// <summary>从数据库取单个任务的最新快照，供桌面便签等独立窗口使用；归档任务也能打开。</summary>
    public TaskCardViewModel? FindTask(string taskId)
    {
        var board = _repository.LoadBoard();
        var task = _repository.LoadTask(taskId);
        if (task is null)
        {
            return null;
        }

        var lane = board.Lanes.FirstOrDefault(item => item.Id == task.LaneId);
        var stage = board.Stages.FirstOrDefault(item => item.Id == task.StageId);
        return new TaskCardViewModel(
            task,
            lane?.Name ?? "",
            stage?.Name ?? "",
            stage?.IsDone ?? false,
            stage?.Color,
            stage?.IsStart ?? false);
    }

    public bool AddTask(string? title, TaskPriority priority, DateTimeOffset? endAt = null, long? stageId = null, long? laneId = null)
    {
        title = title?.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        var board = _repository.LoadBoard();
        var lane = laneId is { } wantedLane
            ? board.Lanes.FirstOrDefault(item => item.Id == wantedLane)
            : board.Lanes.FirstOrDefault();
        var stage = stageId is { } wantedStage
            ? board.Stages.FirstOrDefault(item => item.Id == wantedStage)
            : board.Stages.FirstOrDefault();
        if (lane is null || stage is null)
        {
            return false;
        }

        _repository.AddTask(title, lane.Id, stage.Id, priority, endAt);
        Reload();
        return true;
    }

    /// <summary>
    /// 新建任务详情一次落库；主题为空返回 null，不产生记录。
    /// </summary>
    public TaskCardViewModel? CreateTask(TaskEdit edit)
    {
        var title = edit.Title?.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var board = _repository.LoadBoard();
        var lane = board.Lanes.FirstOrDefault(item => item.Id == edit.LaneId)
                   ?? board.Lanes.FirstOrDefault();
        var stage = board.Stages.FirstOrDefault(item => item.Id == edit.StageId)
                    ?? board.Stages.FirstOrDefault();
        if (lane is null || stage is null)
        {
            return null;
        }

        var created = _repository.AddTask(edit with
        {
            Title = title,
            LaneId = lane.Id,
            StageId = stage.Id
        });
        Reload();
        return FindTask(created.Id);
    }

    public void UpdateTask(TaskCardViewModel task, TaskEdit edit)
    {
        _repository.UpdateTask(task.Id, edit);
        Reload();
    }

    public void UpdateTaskNote(string taskId, string? note)
    {
        _repository.UpdateTaskNote(taskId, note);
        Reload();
    }

    public void MoveTask(TaskCardViewModel task, StageCellViewModel target, string? reason = null)
    {
        if (task.LaneId == target.LaneId && task.StageId == target.StageId)
        {
            return;
        }

        _repository.MoveTask(task.Id, target.LaneId, target.StageId, reason);
        Reload();
    }

    public void DeleteTask(TaskCardViewModel task)
    {
        _repository.DeleteTask(task.Id);
        Reload();
    }

    /// <summary>把已完成任务移入归档；未完成或已归档返回 false。</summary>
    public bool ArchiveTask(string taskId)
    {
        var archived = _repository.ArchiveTask(taskId);
        if (archived)
        {
            Reload();
        }

        return archived;
    }

    /// <summary>一键归档全部已完成任务，返回条数。</summary>
    public int ArchiveCompletedTasks()
    {
        var count = _repository.ArchiveCompletedTasks();
        if (count > 0)
        {
            Reload();
        }

        return count;
    }

    public bool RestoreTask(string taskId)
    {
        var restored = _repository.RestoreTask(taskId);
        if (restored)
        {
            Reload();
        }

        return restored;
    }

    public void DeleteArchivedTask(string taskId)
    {
        _repository.DeleteTask(taskId);
        Reload();
    }

    public IReadOnlyList<TaskAttachmentViewModel> GetTaskAttachments(string taskId) =>
        _repository.LoadTaskAttachments(taskId)
            .Select(attachment => new TaskAttachmentViewModel(attachment))
            .ToList();

    /// <summary>把原文件或本地文件夹登记为链接；不复制内容，之后的改动会直接反映在这里。</summary>
    public TaskAttachmentViewModel AddTaskAttachment(string taskId, string sourcePath)
    {
        var fullPath = Path.GetFullPath(sourcePath);
        if (Directory.Exists(fullPath))
        {
            var folder = new DirectoryInfo(fullPath);
            var folderDuplicate = _repository.LoadTaskAttachments(taskId)
                .Any(item => string.Equals(item.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
            if (folderDuplicate)
            {
                throw new InvalidOperationException($"「{folder.Name}」已经在文件列表里了。");
            }

            var folderAttachment = _repository.AddTaskAttachment(taskId, folder.Name, fullPath, 0, isFolder: true);
            return new TaskAttachmentViewModel(folderAttachment);
        }

        var info = new FileInfo(fullPath);
        if (!info.Exists)
        {
            throw new FileNotFoundException("找不到要添加的文件，可能已被移动或重命名。", fullPath);
        }

        var duplicate = _repository.LoadTaskAttachments(taskId)
            .Any(item => string.Equals(item.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
        {
            throw new InvalidOperationException($"「{info.Name}」已经在文件列表里了。");
        }

        var attachment = _repository.AddTaskAttachment(taskId, info.Name, fullPath, info.Length);
        return new TaskAttachmentViewModel(attachment);
    }

    public void RemoveTaskAttachment(TaskAttachmentViewModel attachment) =>
        _repository.DeleteTaskAttachment(attachment.Source);

    public IReadOnlyList<TaskLogViewModel> GetTaskLogs(string taskId)
    {
        var stageOrder = Stages.Select(stage => stage.Name).ToList();
        var ordered = _repository.LoadTaskLogs(taskId).Reverse().ToList();
        var result = new List<TaskLogViewModel>(ordered.Count);
        DateTime? lastDay = null;
        foreach (var log in ordered)
        {
            var day = log.OccurredAt.ToLocalTime().Date;
            var isDayStart = lastDay != day;
            result.Add(new TaskLogViewModel(
                log, stageOrder, isDayStart, isDayStart ? DayLabel(day) : ""));
            lastDay = day;
        }

        return result;
    }

    private static string DayLabel(DateTime day)
    {
        var today = DateTime.Now.Date;
        if (day == today)
        {
            return "今天";
        }

        return day == today.AddDays(-1)
            ? "昨天"
            : day.ToString("MM-dd", CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<TaskLogViewModel> AddTaskLog(string taskId, string text, string kind = TaskLogKind.Note)
    {
        _repository.AddTaskLog(taskId, text, kind);
        return GetTaskLogs(taskId);
    }

    public IReadOnlyList<StageDraft> CreateStageDrafts() =>
        Stages.Select(stage => new StageDraft(
            stage.Id,
            stage.Name,
            stage.ColorHex,
            stage.IsLocked,
            stage.IsDone,
            stage.RequiresReason)).ToList();

    public void SaveStages(IReadOnlyList<StageDraft> drafts)
    {
        _repository.SaveStages(drafts);
        Reload();
    }

    public (string Name, string? Error) ValidateStageName(string? rawName, long editingStageId = 0)
    {
        var name = (rawName ?? "").Trim();
        if (name.Length > StageNameMaxLength)
        {
            name = name[..StageNameMaxLength].TrimEnd();
        }

        if (name.Length == 0)
        {
            return ("", "泳道名称不能为空");
        }

        if (Stages.Any(stage => stage.Id != editingStageId
                                && string.Equals(stage.Name, name, StringComparison.Ordinal)))
        {
            return (name, $"已有同名泳道「{name}」");
        }

        return (name, null);
    }

    public string NextStageColor()
    {
        foreach (var color in StagePalette)
        {
            if (Stages.All(stage => !string.Equals(stage.ColorHex, color, StringComparison.OrdinalIgnoreCase)))
            {
                return color;
            }
        }

        return StagePalette[Stages.Count % StagePalette.Length];
    }

    public string? AddStage(string rawName, string colorHex, bool requiresReason)
    {
        var (name, error) = ValidateStageName(rawName);
        if (error is not null)
        {
            return error;
        }

        var drafts = Stages.Select(stage => DraftOf(stage)).ToList();
        var doneIndex = drafts.FindIndex(stage => stage.IsDone);
        drafts.Insert(
            doneIndex < 0 ? drafts.Count : doneIndex,
            new StageDraft(0, name, NormalizeStageColor(colorHex), false, false, requiresReason));
        return TrySaveStages(drafts);
    }

    public string? RenameStage(long stageId, string rawName)
    {
        var target = Stages.FirstOrDefault(stage => stage.Id == stageId);
        if (target is null || target.IsLocked)
        {
            return null;
        }

        var (name, error) = ValidateStageName(rawName, stageId);
        if (error is not null)
        {
            return error;
        }

        if (string.Equals(name, target.Name, StringComparison.Ordinal))
        {
            return null;
        }

        var drafts = Stages.Select(stage => stage.Id == stageId
            ? DraftOf(stage) with { Name = name }
            : DraftOf(stage)).ToList();
        return TrySaveStages(drafts);
    }

    public bool SetStageColor(long stageId, string colorHex)
    {
        var target = Stages.FirstOrDefault(stage => stage.Id == stageId);
        if (target is null || target.IsLocked)
        {
            return false;
        }

        var normalized = NormalizeStageColor(colorHex);
        if (string.Equals(target.ColorHex, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var drafts = Stages.Select(stage => stage.Id == stageId
            ? DraftOf(stage) with { Color = normalized }
            : DraftOf(stage)).ToList();
        return TrySaveStages(drafts) is null;
    }

    public bool SetStageRequiresReason(long stageId, bool requiresReason)
    {
        var target = Stages.FirstOrDefault(stage => stage.Id == stageId);
        if (target is null || target.IsLocked || target.RequiresReason == requiresReason)
        {
            return false;
        }

        var drafts = Stages.Select(stage => stage.Id == stageId
            ? DraftOf(stage) with { RequiresReason = requiresReason }
            : DraftOf(stage)).ToList();
        return TrySaveStages(drafts) is null;
    }

    /// <summary>泳道内的任务总数（不受当前筛选影响），用于删除确认与结果提示。</summary>
    public int StageTaskCount(long stageId) =>
        _board is { } board ? board.Tasks.Count(task => task.StageId == stageId) : 0;

    public string? DeleteStage(long stageId)
    {
        var target = Stages.FirstOrDefault(stage => stage.Id == stageId);
        if (target is null || target.IsLocked)
        {
            return null;
        }

        var drafts = Stages.Select(stage => stage.Id == stageId
            ? DraftOf(stage, removed: true)
            : DraftOf(stage)).ToList();
        return TrySaveStages(drafts);
    }

    private static StageDraft DraftOf(StageHeaderViewModel stage, bool removed = false) =>
        new(stage.Id, stage.Name, stage.ColorHex, stage.IsLocked, stage.IsDone, stage.RequiresReason, removed);

    private static string NormalizeStageColor(string? color)
    {
        var value = (color ?? "").Trim();
        return value.Length == 7 && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit)
            ? value.ToUpperInvariant()
            : StagePalette[0];
    }

    private string? TrySaveStages(IReadOnlyList<StageDraft> drafts)
    {
        try
        {
            _repository.SaveStages(drafts);
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }

        Reload();
        return null;
    }

    /// <summary>把一条泳道拖到目标泳道前/后；待办与已完成固定在两端，不可拖动。</summary>
    public void MoveStage(long stageId, long targetStageId, bool afterTarget)
    {
        var stages = _repository.LoadBoard().Stages.OrderBy(stage => stage.SortOrder).ToList();
        var fromIndex = stages.FindIndex(stage => stage.Id == stageId);
        var targetIndex = stages.FindIndex(stage => stage.Id == targetStageId);
        if (fromIndex < 0 || targetIndex < 0 || fromIndex == targetIndex || stages[fromIndex].IsLocked)
        {
            return;
        }

        var moved = stages[fromIndex];
        stages.RemoveAt(fromIndex);
        var insertAt = targetIndex > fromIndex ? targetIndex - 1 : targetIndex;
        if (afterTarget)
        {
            insertAt++;
        }

        insertAt = Math.Clamp(insertAt, 1, stages.Count - 1);
        if (insertAt == fromIndex)
        {
            return;
        }

        stages.Insert(insertAt, moved);
        _repository.SaveStages(stages
            .Select(stage => new StageDraft(
                stage.Id, stage.Name, stage.Color, stage.IsLocked, stage.IsDone, stage.RequiresReason))
            .ToList());
        Reload();
    }

    public void RenameLane(long laneId, string name)
    {
        _repository.RenameLane(laneId, name);
        Reload();
    }

    public void SetProgress(string taskId, double progress, string? note = null)
    {
        _repository.UpdateProgress(taskId, progress, note);
        Reload();
    }

    public void CompleteTask(string taskId)
    {
        var board = _repository.LoadBoard();
        var task = board.Tasks.FirstOrDefault(item => item.Id == taskId);
        var doneStage = board.Stages.LastOrDefault(stage => stage.IsDone);
        if (task is null || doneStage is null || task.StageId == doneStage.Id)
        {
            return;
        }

        _repository.MoveTask(task.Id, task.LaneId, doneStage.Id);
        Reload();
    }

    public TaskCardViewModel? AddSubtask(string taskId, string title)
    {
        _repository.AddSubtask(taskId, title);
        Reload();
        return FindTask(taskId);
    }

    public TaskCardViewModel? RenameSubtask(string taskId, string subtaskId, string title)
    {
        _repository.RenameSubtask(subtaskId, title);
        Reload();
        return FindTask(taskId);
    }

    public TaskCardViewModel? SetSubtaskDone(string taskId, string subtaskId, bool isDone)
    {
        _repository.SetSubtaskDone(subtaskId, isDone);
        Reload();
        return FindTask(taskId);
    }

    public TaskCardViewModel? DeleteSubtask(string taskId, string subtaskId)
    {
        _repository.DeleteSubtask(subtaskId);
        Reload();
        return FindTask(taskId);
    }

    public void ExportData(string path)
    {
        var board = _repository.LoadBoard();
        var payload = new
        {
            exportedAt = DateTimeOffset.UtcNow,
            persons = _repository.LoadPersons().Select(person => new
            {
                person.Id,
                person.Name,
                person.Color,
                person.Note,
                person.CreatedAt,
                person.UpdatedAt
            }),
            stages = board.Stages.Select(stage => new
            {
                stage.Id,
                stage.Name,
                stage.Color,
                stage.SortOrder,
                stage.IsDone,
                stage.IsLocked,
                stage.RequiresReason
            }),
            lanes = board.Lanes.Select(lane => new
            {
                lane.Id,
                lane.Name,
                lane.Color,
                tasks = board.Tasks.Where(task => task.LaneId == lane.Id).Select(task => new
                {
                    task.Id,
                    task.Title,
                    task.StageId,
                    task.Progress,
                    task.Note,
                    Priority = TaskPriorityInfo.Label(task.Priority),
                    task.StartAt,
                    task.EndAt,
                    task.Owner,
                    task.Members,
                    task.StageReason,
                    task.CreatedAt,
                    task.CompletedAt,
                    task.ArchivedAt,
                    logs = _repository.LoadTaskLogs(task.Id).Select(log => new
                    {
                        log.OccurredAt,
                        log.Kind,
                        log.Text,
                        log.Detail
                    })
                })
            }),
            archived = _repository.LoadArchivedTasks().Select(task => new
            {
                task.Id,
                task.Title,
                task.LaneId,
                task.StageId,
                task.Progress,
                task.Note,
                Priority = TaskPriorityInfo.Label(task.Priority),
                task.StartAt,
                task.EndAt,
                task.Owner,
                task.Members,
                task.Tags,
                task.StageReason,
                task.CardColor,
                task.CreatedAt,
                task.CompletedAt,
                task.ArchivedAt
            }),
            items = _items.Load().Select(item => new
            {
                item.Id,
                item.CabinetId,
                item.Name,
                item.Spot,
                item.Quantity,
                item.Note,
                item.Category,
                item.Status,
                item.CreatedAt,
                item.UpdatedAt
            }),
            cabinets = _items.LoadCabinets().Select(cabinet => new
            {
                cabinet.Id,
                cabinet.Name,
                cabinet.Color,
                cabinet.SortOrder,
                cabinet.CreatedAt,
                cabinet.UpdatedAt
            })
        };

        File.WriteAllText(path, JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }));
    }

    public IReadOnlyList<StickyNoteState> LoadStickyNotes()
    {
        var raw = _settings.Get("sticky.notes");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<StickyNoteState>>(raw) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void SaveStickyNotes(IEnumerable<StickyNoteState> notes)
    {
        var payload = notes.Where(note => note.Id.Length > 0).ToList();
        _settings.Set("sticky.notes", JsonSerializer.Serialize(payload));
    }

    public PersonViewModel? FindPerson(string id) =>
        Persons.FirstOrDefault(person => string.Equals(person.Id, id, StringComparison.Ordinal));

    public string NextPersonColor()
    {
        var used = Persons.Select(person => person.Color).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var color in Cabinet.Palette)
        {
            if (!used.Contains(color))
            {
                return color;
            }
        }

        return Cabinet.Palette[Persons.Count % Cabinet.Palette.Length];
    }

    public PersonViewModel? AddPerson(string? name, string? color = null, string? note = null)
    {
        name = name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var person = _repository.AddPerson(
            name, color ?? NextPersonColor(), string.IsNullOrWhiteSpace(note) ? null : note.Trim());
        Reload();
        return FindPerson(person.Id);
    }

    public PersonViewModel? AddPerson(PersonEdit edit)
    {
        if (string.IsNullOrWhiteSpace(edit.Name))
        {
            return null;
        }

        var person = _repository.AddPerson(edit);
        Reload();
        return FindPerson(person.Id);
    }

    public bool UpdatePerson(PersonViewModel person, PersonEdit edit)
    {
        if (string.IsNullOrWhiteSpace(edit.Name))
        {
            return false;
        }

        _repository.UpdatePerson(person.Id, edit);
        Reload();
        return true;
    }

    public bool UpdatePerson(PersonViewModel person, string name, string color, string? note) =>
        UpdatePerson(person, new PersonEdit(name, color, Note: note));

    public int DeletePerson(PersonViewModel person)
    {
        var affected = _repository.DeletePerson(person.Id, person.Name);
        PersonAvatarStore.Delete(person.AvatarPath);
        Reload();
        return affected;
    }

    private void ReloadPersons(Board board)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var archivedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        CountPersonReferences(board.Tasks, counts);
        CountPersonReferences(_archivedCache, archivedCounts);

        Persons.Clear();
        foreach (var person in _repository.LoadPersons())
        {
            Persons.Add(new PersonViewModel(
                person,
                counts.GetValueOrDefault(person.Id),
                archivedCounts.GetValueOrDefault(person.Id)));
        }

        SyncOwnerFilters();
        OnPropertyChanged(nameof(PersonAllCount));
        OnPropertyChanged(nameof(HasPersons));
        OnPropertyChanged(nameof(ShowPersonTools));
        RebuildPersonView();
    }

    private static void CountPersonReferences(IEnumerable<TaskItem> tasks, Dictionary<string, int> counts)
    {
        foreach (var task in tasks)
        {
            if (task.OwnerId is { } owner)
            {
                counts[owner] = counts.GetValueOrDefault(owner) + 1;
            }

            foreach (var memberId in task.MemberIds)
            {
                counts[memberId] = counts.GetValueOrDefault(memberId) + 1;
            }
        }
    }

    /// <summary>负责人筛选下拉与人物列表保持同步；已选人物被删除时回落到「全部」。</summary>
    private void SyncOwnerFilters()
    {
        if (OwnerFilters.Count == 0)
        {
            OwnerFilters.Add(new OwnerFilterOption("", "全部负责人"));
        }

        for (var i = OwnerFilters.Count - 1; i >= 1; i--)
        {
            if (Persons.All(person => person.Id != OwnerFilters[i].Id))
            {
                OwnerFilters.RemoveAt(i);
            }
        }

        foreach (var person in Persons)
        {
            var option = OwnerFilters.FirstOrDefault(item => item.Id == person.Id);
            if (option is null)
            {
                OwnerFilters.Add(new OwnerFilterOption(person.Id, person.Name));
            }
            else if (option.Name != person.Name)
            {
                option.Name = person.Name;
            }
        }

        if (_boardOwner.Length > 0 && Persons.All(person => person.Id != _boardOwner))
        {
            BoardOwnerFilter = "";
        }
    }

    /// <summary>泳道筛选下拉与表头泳道管理保持同步；已选泳道被删除时回落到「全部泳道」。</summary>
    private void SyncStageFilters(Board board)
    {
        if (StageFilters.Count == 0)
        {
            StageFilters.Add(new StageFilterOption("all", "全部泳道"));
            StageFilters.Add(new StageFilterOption("open", "未完成"));
        }

        var stageIds = board.Stages.Select(stage => stage.Id.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        for (var i = StageFilters.Count - 1; i >= 2; i--)
        {
            if (!stageIds.Contains(StageFilters[i].Id))
            {
                StageFilters.RemoveAt(i);
            }
        }

        var insertAt = 2;
        foreach (var stage in board.Stages)
        {
            var id = stage.Id.ToString(CultureInfo.InvariantCulture);
            var option = StageFilters.FirstOrDefault(item => item.Id == id);
            if (option is null)
            {
                StageFilters.Insert(Math.Min(insertAt, StageFilters.Count), new StageFilterOption(id, stage.Name));
            }
            else
            {
                if (option.Name != stage.Name)
                {
                    option.Name = stage.Name;
                }

                var currentIndex = StageFilters.IndexOf(option);
                if (currentIndex != insertAt)
                {
                    StageFilters.Move(currentIndex, Math.Min(insertAt, StageFilters.Count - 1));
                }
            }

            insertAt++;
        }

        if (_boardStage != "all" && StageFilters.All(item => item.Id != _boardStage))
        {
            BoardStageFilter = "all";
        }
    }

    public void SetPersonSearch(string search)
    {
        _personSearch = search?.Trim() ?? "";
        RebuildPersonView();
    }

    private void RebuildPersonView()
    {
        FilteredPersons.Clear();
        foreach (var person in Persons)
        {
            if (_personSearch.Length > 0
                && !person.SearchHaystack.Contains(_personSearch, StringComparison.CurrentCultureIgnoreCase))
            {
                continue;
            }

            FilteredPersons.Add(person);
        }
    }

    public void SelectCabinet(long cabinetId)
    {
        if (cabinetId != 0 && _cabinetRecords.All(cabinet => cabinet.Id != cabinetId))
        {
            return;
        }

        _selectedCabinetId = cabinetId;
        _itemPage = 1;
        foreach (var cabinet in Cabinets)
        {
            cabinet.IsSelected = cabinet.Id == cabinetId;
        }

        RebuildItemView();
    }

    /// <summary>展开/收起文件柜；只影响左栏树，不改变当前选中。</summary>
    public void ToggleCabinet(long cabinetId)
    {
        if (!_collapsedCabinetIds.Remove(cabinetId))
        {
            _collapsedCabinetIds.Add(cabinetId);
        }

        RebuildCabinetTree();
    }

    public string NextCabinetColor()
    {
        var used = _cabinetRecords
            .Select(cabinet => cabinet.Color)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var color in Cabinet.Palette)
        {
            if (!used.Contains(color))
            {
                return color;
            }
        }

        return Cabinet.Palette[_cabinetRecords.Count % Cabinet.Palette.Length];
    }

    public CabinetViewModel? AddCabinet(string? name, string? color, long? parentId = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var created = _items.AddCabinet(name, color ?? NextCabinetColor(), parentId);
        ExpandAncestors(parentId);
        _selectedCabinetId = created.Id;
        _itemPage = 1;
        ReloadItems();
        return Cabinets.FirstOrDefault(cabinet => cabinet.Id == created.Id);
    }

    public bool UpdateCabinet(CabinetViewModel cabinet, string? name, string? color, long? parentId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        _items.UpdateCabinet(cabinet.Id, name, color ?? cabinet.Color, parentId);
        ExpandAncestors(parentId);
        ReloadItems();
        return true;
    }

    public void DeleteCabinet(CabinetViewModel cabinet)
    {
        var ids = CollectSubtree(cabinet.Id);
        var photos = _allItems
            .Where(item => ids.Contains(item.CabinetId) && item.Photo.Length > 0)
            .Select(item => item.Photo)
            .ToList();

        _items.DeleteCabinet(cabinet.Id);
        foreach (var photo in photos)
        {
            ItemPhotoStore.Delete(photo);
        }

        if (ids.Contains(_selectedCabinetId))
        {
            _selectedCabinetId = 0;
        }

        foreach (var id in ids)
        {
            _collapsedCabinetIds.Remove(id);
        }

        ReloadItems();
    }

    /// <summary>删除确认用：该柜的子柜数与整棵子树的物品总数。</summary>
    public (int Cabinets, int Items) DescendantSummary(CabinetViewModel cabinet)
    {
        var ids = CollectSubtree(cabinet.Id);
        var itemCount = _allItems.Count(item => ids.Contains(item.CabinetId));
        return (Math.Max(0, ids.Count - 1), itemCount);
    }

    /// <summary>编辑文件柜时的上级候选：「（顶层）」加排除自己与后代后的全部柜。</summary>
    public IReadOnlyList<CabinetOption> CabinetParentOptions(long? excludeCabinetId)
    {
        var excluded = excludeCabinetId is long id ? CollectSubtree(id) : new HashSet<long>();
        var options = new List<CabinetOption> { new(0, "（顶层）") };
        foreach (var option in _allCabinetOptions)
        {
            if (!excluded.Contains(option.Id))
            {
                options.Add(option);
            }
        }

        return options;
    }

    public string ItemSearch
    {
        get => _itemSearch;
        set
        {
            var next = value?.Trim() ?? "";
            if (_itemSearch == next)
            {
                return;
            }

            _itemSearch = next;
            OnPropertyChanged();
            _itemPage = 1;
            RebuildItemView();
        }
    }

    public void SetItemSearch(string search) => ItemSearch = search;

    /// <summary>已在库中使用的物品分类（供编辑窗分类建议，不含空值）。</summary>
    public IReadOnlyList<string> UsedCategories => _allItems
        .Select(item => item.Category)
        .Where(category => category.Length > 0)
        .Distinct(ItemTextComparer)
        .OrderBy(category => category, ItemTextComparer)
        .ToList();

    public ItemViewModel? AddItem(
        long cabinetId,
        string? name,
        string? spot,
        string? quantity,
        string? note,
        string? category = null,
        string? status = null,
        string? photo = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var created = _items.Add(cabinetId, name, spot, quantity, note, category, status, photo);
        ReloadItems();
        if (_allItems.FirstOrDefault(item => item.Id == created.Id) is { } viewModel)
        {
            EnsureItemVisible(viewModel);
        }

        return _allItems.FirstOrDefault(item => item.Id == created.Id);
    }

    public bool UpdateItem(
        ItemViewModel item,
        long cabinetId,
        string? name,
        string? spot,
        string? quantity,
        string? note,
        string? category = null,
        string? status = null,
        string? photo = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        _items.Update(item.Id, cabinetId, name, spot, quantity, note, category, status, photo);
        ReloadItems();
        return true;
    }

    public void DeleteItem(ItemViewModel item)
    {
        _items.Delete(item.Id);
        if (item.Photo.Length > 0)
        {
            ItemPhotoStore.Delete(item.Photo);
        }

        ReloadItems();
    }

    public int DeleteSelectedItems()
    {
        var selected = _allItems.Where(item => item.IsSelected).ToList();
        if (selected.Count == 0)
        {
            return 0;
        }

        _items.DeleteMany(selected.Select(item => item.Id));
        foreach (var photo in selected.Where(item => item.Photo.Length > 0).Select(item => item.Photo))
        {
            ItemPhotoStore.Delete(photo);
        }

        ReloadItems();
        return selected.Count;
    }

    public void ClearItemSelection()
    {
        _itemSelectionSync = true;
        try
        {
            foreach (var item in _allItems)
            {
                item.IsSelected = false;
            }
        }
        finally
        {
            _itemSelectionSync = false;
        }

        UpdateItemSelectionState();
    }

    public void GoToPrevItemPage()
    {
        if (_itemPage <= 1)
        {
            return;
        }

        _itemPage--;
        RebuildItemView();
    }

    public void GoToNextItemPage()
    {
        if (_itemPage >= _itemPageCount)
        {
            return;
        }

        _itemPage++;
        RebuildItemView();
    }

    private int ItemPageSizeValue =>
        int.TryParse(_itemPageSize.Value, out var size) && size > 0 ? size : 10;

    private void ResetItemPage()
    {
        _itemPage = 1;
        RebuildItemView();
    }

    private HashSet<long> CollectSubtree(long rootId)
    {
        var ids = new HashSet<long>();
        var pending = new Stack<long>();
        pending.Push(rootId);
        while (pending.Count > 0)
        {
            var id = pending.Pop();
            if (!ids.Add(id))
            {
                continue;
            }

            foreach (var child in _cabinetRecords.Where(cabinet => cabinet.ParentId == id))
            {
                pending.Push(child.Id);
            }
        }

        return ids;
    }

    private void ExpandAncestors(long? cabinetId)
    {
        var byId = _cabinetRecords.ToDictionary(cabinet => cabinet.Id);
        var current = cabinetId;
        while (current is long id && byId.TryGetValue(id, out var cabinet))
        {
            _collapsedCabinetIds.Remove(id);
            current = cabinet.ParentId;
        }
    }

    private Dictionary<long, string> BuildCabinetPaths()
    {
        var byId = _cabinetRecords.ToDictionary(cabinet => cabinet.Id);
        var paths = new Dictionary<long, string>();
        foreach (var cabinet in _cabinetRecords)
        {
            paths[cabinet.Id] = BuildPath(cabinet.Id);
        }

        return paths;

        string BuildPath(long id)
        {
            if (paths.TryGetValue(id, out var cached))
            {
                return cached;
            }

            if (!byId.TryGetValue(id, out var current))
            {
                return "";
            }

            var path = current.ParentId is long parentId && byId.ContainsKey(parentId)
                ? $"{BuildPath(parentId)} / {current.Name}"
                : current.Name;
            paths[id] = path;
            return path;
        }
    }

    private string CabinetPath(long cabinetId) =>
        _cabinetPaths.TryGetValue(cabinetId, out var path) ? path : "";

    /// <summary>按前序展开重建左栏树；折叠状态只影响这里，不动数据与选中。</summary>
    private void RebuildCabinetTree()
    {
        _cabinetPaths = BuildCabinetPaths();
        var childrenByParent = _cabinetRecords
            .GroupBy(cabinet => cabinet.ParentId ?? 0)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(cabinet => cabinet.SortOrder)
                    .ThenBy(cabinet => cabinet.Id)
                    .ToList());
        var rows = new List<CabinetViewModel>();
        var options = new List<CabinetOption>();

        void Walk(long parentId, int depth)
        {
            if (!childrenByParent.TryGetValue(parentId, out var children))
            {
                return;
            }

            foreach (var cabinet in children)
            {
                var hasChildren = childrenByParent.ContainsKey(cabinet.Id);
                var expanded = !_collapsedCabinetIds.Contains(cabinet.Id);
                rows.Add(new CabinetViewModel(
                    cabinet,
                    _allItems.Count(item => item.CabinetId == cabinet.Id),
                    depth,
                    hasChildren,
                    expanded,
                    CabinetPath(cabinet.Id))
                {
                    IsSelected = cabinet.Id == _selectedCabinetId,
                    ChildCount = hasChildren ? childrenByParent[cabinet.Id].Count : 0
                });
                options.Add(new CabinetOption(cabinet.Id, CabinetPath(cabinet.Id)));
                if (hasChildren && expanded)
                {
                    Walk(cabinet.Id, depth + 1);
                }
            }
        }

        Walk(0, 0);

        Cabinets = new ObservableCollection<CabinetViewModel>(rows);
        OnPropertyChanged(nameof(Cabinets));
        _allCabinetOptions = options;
        OnPropertyChanged(nameof(AllCabinetOptions));
    }

    private static bool MatchesCategory(ItemViewModel item, string value) =>
        value.Length == 0
            ? true
            : value == UncategorizedFilterValue
                ? item.Category.Length == 0
                : string.Equals(item.Category, value, StringComparison.CurrentCultureIgnoreCase);

    private List<ItemViewModel> FilterAndSort(IEnumerable<ItemViewModel> scope)
    {
        IEnumerable<ItemViewModel> query = scope;
        if (_itemSearch.Length > 0)
        {
            query = query.Where(item => item.SearchText.Contains(
                _itemSearch, StringComparison.CurrentCultureIgnoreCase));
        }

        query = query.Where(item => MatchesCategory(item, _itemCategoryFilter.Value));

        if (_itemSpotFilter.Value.Length > 0)
        {
            query = query.Where(item => string.Equals(
                item.Spot, _itemSpotFilter.Value, StringComparison.CurrentCultureIgnoreCase));
        }

        if (_itemStatusFilter.Value.Length > 0)
        {
            query = query.Where(item => string.Equals(
                item.StatusText, _itemStatusFilter.Value, StringComparison.CurrentCultureIgnoreCase));
        }

        var matched = query.ToList();
        return _itemSort.Value switch
        {
            "name" => matched
                .OrderBy(item => item.Name, ItemTextComparer)
                .ThenByDescending(item => item.UpdatedAt)
                .ToList(),
            "category" => matched
                .OrderBy(item => item.CategoryText, ItemTextComparer)
                .ThenBy(item => item.Name, ItemTextComparer)
                .ToList(),
            _ => matched
                .OrderByDescending(item => item.UpdatedAt)
                .ThenBy(item => item.Name, ItemTextComparer)
                .ToList()
        };
    }

    /// <summary>新建/移动物品后保证它在列表里可见：切到所属柜、重置会排除它的筛选，并把页码定位到它。</summary>
    private void EnsureItemVisible(ItemViewModel item)
    {
        if (_selectedCabinetId != 0 && item.CabinetId != _selectedCabinetId)
        {
            _selectedCabinetId = item.CabinetId;
            RebuildCabinetTree();
        }

        if (_itemSearch.Length > 0
            && !item.SearchText.Contains(_itemSearch, StringComparison.CurrentCultureIgnoreCase))
        {
            _itemSearch = "";
            OnPropertyChanged(nameof(ItemSearch));
        }

        if (!MatchesCategory(item, _itemCategoryFilter.Value))
        {
            _itemCategoryFilter = ItemCategoryFilters.FirstOrDefault(option => option.Value.Length == 0)
                ?? new ItemFilterOption("", "全部分类");
            OnPropertyChanged(nameof(SelectedCategoryFilter));
        }

        if (_itemSpotFilter.Value.Length > 0
            && !string.Equals(item.Spot, _itemSpotFilter.Value, StringComparison.CurrentCultureIgnoreCase))
        {
            _itemSpotFilter = ItemSpotFilters.FirstOrDefault(option => option.Value.Length == 0)
                ?? new ItemFilterOption("", "全部位置");
            OnPropertyChanged(nameof(SelectedSpotFilter));
        }

        if (_itemStatusFilter.Value.Length > 0
            && !string.Equals(item.StatusText, _itemStatusFilter.Value, StringComparison.CurrentCultureIgnoreCase))
        {
            _itemStatusFilter = ItemStatusFilters.FirstOrDefault(option => option.Value.Length == 0)
                ?? new ItemFilterOption("", "全部状态");
            OnPropertyChanged(nameof(SelectedStatusFilter));
        }

        var scope = _selectedCabinetId == 0
            ? _allItems
            : _allItems.Where(candidate => candidate.CabinetId == _selectedCabinetId).ToList();
        var ordered = FilterAndSort(scope);
        var index = ordered.FindIndex(candidate => candidate.Id == item.Id);
        _itemPage = index < 0 ? 1 : index / ItemPageSizeValue + 1;
        RebuildItemView();
    }

    private void ReloadItems()
    {
        foreach (var item in _allItems)
        {
            item.PropertyChanged -= Item_PropertyChanged;
        }

        _cabinetRecords = _items.LoadCabinets();
        _cabinetPaths = BuildCabinetPaths();
        _allItems = _items.Load()
            .Select(item => new ItemViewModel(item, CabinetPath(item.CabinetId)))
            .ToList();
        foreach (var item in _allItems)
        {
            item.PropertyChanged += Item_PropertyChanged;
        }

        if (_selectedCabinetId != 0 && _cabinetRecords.All(cabinet => cabinet.Id != _selectedCabinetId))
        {
            _selectedCabinetId = 0;
        }

        ItemAllCount = _allItems.Count;
        CabinetCount = _cabinetRecords.Count;
        HasCabinets = CabinetCount > 0;

        // 整体替换集合而不是 Clear 后逐条添加：模态编辑窗打开时主窗口被禁用，
        // 就地清空会让 ItemsControl 残留旧容器，出现重复的文件柜行。
        RebuildCabinetTree();

        RebuildItemView();
    }

    private void Item_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ItemViewModel.IsSelected) && !_itemSelectionSync)
        {
            UpdateItemSelectionState();
        }
    }

    private void UpdateItemSelectionState()
    {
        var count = _allItems.Count(item => item.IsSelected);
        if (count != _itemSelectedCount)
        {
            _itemSelectedCount = count;
            OnPropertyChanged(nameof(ItemSelectedCount));
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(ItemFooterText));
        }

        OnPropertyChanged(nameof(ArePageItemsSelected));
    }

    private void RefreshItemFilterOptions(IReadOnlyList<ItemViewModel> scope)
    {
        var categories = scope
            .Select(item => item.Category)
            .Where(category => category.Length > 0)
            .Distinct(ItemTextComparer)
            .OrderBy(category => category, ItemTextComparer)
            .ToList();
        var hasUncategorized = scope.Any(item => item.Category.Length == 0);
        var spots = scope
            .Select(item => item.Spot)
            .Where(spot => spot.Length > 0)
            .Distinct(ItemTextComparer)
            .OrderBy(spot => spot, ItemTextComparer)
            .ToList();

        _itemFilterSync = true;
        try
        {
            ItemCategoryFilters.Clear();
            ItemCategoryFilters.Add(new ItemFilterOption("", "全部分类"));
            foreach (var category in categories)
            {
                ItemCategoryFilters.Add(new ItemFilterOption(category, category));
            }

            if (hasUncategorized)
            {
                ItemCategoryFilters.Add(new ItemFilterOption(UncategorizedFilterValue, "未分类"));
            }

            _itemCategoryFilter = ItemCategoryFilters.FirstOrDefault(
                    option => option.Value == _itemCategoryFilter.Value)
                ?? ItemCategoryFilters[0];
            OnPropertyChanged(nameof(SelectedCategoryFilter));

            ItemSpotFilters.Clear();
            ItemSpotFilters.Add(new ItemFilterOption("", "全部位置"));
            foreach (var spot in spots)
            {
                ItemSpotFilters.Add(new ItemFilterOption(spot, spot));
            }

            _itemSpotFilter = ItemSpotFilters.FirstOrDefault(
                    option => option.Value == _itemSpotFilter.Value)
                ?? ItemSpotFilters[0];
            OnPropertyChanged(nameof(SelectedSpotFilter));
        }
        finally
        {
            _itemFilterSync = false;
        }
    }

    private void RebuildItemView()
    {
        var selected = _cabinetRecords.FirstOrDefault(cabinet => cabinet.Id == _selectedCabinetId);
        IsItemCabinetMode = selected is not null;

        if (!HasCabinets)
        {
            VisibleItems.Clear();
            SubCabinets.Clear();
            SubCabinetTiles.Clear();
            CabinetItemsVisible = false;
            _itemFilteredCount = 0;
            _itemPage = 1;
            _itemPageCount = 1;
            RefreshItemFilterOptions([]);
            SelectedCabinetName = "全部物品";
            SelectedCabinetBrush = UiPalette.Get("#3B7BEA");
            SelectedCabinetCountText = "共 0 件";
            ItemEmptyTitle = "还没有文件柜";
            ItemEmptyHint = "先建一个文件柜，比如：工作台、样品柜、文件柜";
            UpdateItemSelectionState();
            NotifyItemPageState();
            return;
        }

        var scope = selected is null
            ? _allItems
            : _allItems.Where(item => item.CabinetId == selected.Id).ToList();
        RefreshItemFilterOptions(scope);

        SubCabinets.Clear();
        SubCabinetTiles.Clear();
        if (selected is not null)
        {
            foreach (var child in _cabinetRecords
                         .Where(cabinet => cabinet.ParentId == selected.Id)
                         .OrderBy(cabinet => cabinet.SortOrder)
                         .ThenBy(cabinet => cabinet.Id))
            {
                var childCount = _cabinetRecords.Count(cabinet => cabinet.ParentId == child.Id);
                var tile = new CabinetViewModel(
                    child,
                    _allItems.Count(item => item.CabinetId == child.Id),
                    0,
                    childCount > 0,
                    true,
                    CabinetPath(child.Id))
                {
                    ChildCount = childCount
                };
                SubCabinets.Add(tile);
                SubCabinetTiles.Add(tile);
            }

            SubCabinetTiles.Add(new CabinetViewModel(
                new Cabinet { Id = 0, Name = "", Color = "#7F8EA6" }, 0));
        }

        var matched = FilterAndSort(scope);

        _itemFilteredCount = matched.Count;
        var pageSize = ItemPageSizeValue;
        _itemPageCount = Math.Max(1, (_itemFilteredCount + pageSize - 1) / pageSize);
        _itemPage = Math.Clamp(_itemPage, 1, _itemPageCount);

        VisibleItems.Clear();
        foreach (var item in matched.Skip((_itemPage - 1) * pageSize).Take(pageSize))
        {
            VisibleItems.Add(item);
        }

        CabinetItemsVisible = _itemFilteredCount > 0;
        SelectedCabinetName = selected is null
            ? "全部物品"
            : CabinetPath(selected.Id) is { Length: > 0 } path ? path : selected.Name;
        SelectedCabinetBrush = UiPalette.Get(selected?.Color ?? "#3B7BEA");
        SelectedCabinetCountText = $"共 {_itemFilteredCount} 件";

        if (_itemFilteredCount == 0)
        {
            var hasFilters = _itemSearch.Length > 0
                             || _itemCategoryFilter.Value.Length > 0
                             || _itemSpotFilter.Value.Length > 0
                             || _itemStatusFilter.Value.Length > 0;
            if (scope.Count == 0)
            {
                ItemEmptyTitle = selected is null ? "还没有登记物品" : "这个文件柜还是空的";
                ItemEmptyHint = selected is null
                    ? "点右上角「新增物品」，选一个文件柜放进去。"
                    : "点右上角「新增物品」，或先建一个子文件柜分类存放。";
            }
            else if (hasFilters)
            {
                ItemEmptyTitle = "没有匹配的物品";
                ItemEmptyHint = "换个关键词或放宽筛选条件试试。";
            }
            else
            {
                ItemEmptyTitle = "还没有登记物品";
                ItemEmptyHint = "点右上角「新增物品」，开始登记柜内物品。";
            }
        }

        UpdateItemSelectionState();
        NotifyItemPageState();
    }

    private void NotifyItemPageState()
    {
        OnPropertyChanged(nameof(ItemFooterText));
        OnPropertyChanged(nameof(ItemPageText));
        OnPropertyChanged(nameof(CanGoPrevItemPage));
        OnPropertyChanged(nameof(CanGoNextItemPage));
    }

    private void BuildPriorityStats(IReadOnlyList<TaskItem> tasks)
    {
        PriorityStats.Clear();
        var total = Math.Max(1, tasks.Count);
        foreach (var priority in new[]
                 {
                     TaskPriorityInfo.UrgentAndHigh,
                     TaskPriority.Urgent,
                     TaskPriority.High,
                     TaskPriority.Normal
                 })
        {
            var count = tasks.Count(task => (task.Priority & TaskPriorityInfo.UrgentAndHigh) == priority);
            PriorityStats.Add(new PriorityStatViewModel
            {
                Label = TaskPriorityInfo.Label(priority),
                CountText = $"{count} 项",
                Ratio = (double)count / total,
                Brush = UiPalette.Get(TaskPriorityInfo.Color(priority))
            });
        }
    }

    private void BuildDueList(Board board, IReadOnlySet<long> doneStageIds)
    {
        DueTasks.Clear();
        var items = board.Tasks
            .Where(task => !IsCompleted(task, doneStageIds) && task.EndAt is not null)
            .OrderBy(task => task.EndAt)
            .Take(8)
            .ToList();

        foreach (var task in items)
        {
            var due = DueDisplay.Describe(task.EndAt);
            DueTasks.Add(new DueItemViewModel
            {
                Id = task.Id,
                Title = task.Title,
                Meta = TaskMeta(board, task),
                DueText = due.Text,
                DueBrush = UiPalette.Get(due.Color),
                PriorityBrush = UiPalette.Get(TaskPriorityInfo.Color(task.Priority))
            });
        }
    }

    private void BuildPanel(Board board, IReadOnlySet<long> doneStageIds, IReadOnlyList<TaskItem> urgent)
    {
        PanelUrgent.Clear();
        foreach (var task in urgent)
        {
            var due = DueDisplay.Describe(task.EndAt);
            PanelUrgent.Add(new PanelTaskViewModel
            {
                Id = task.Id,
                Title = task.Title,
                StageId = task.StageId,
                Meta = TaskMeta(board, task),
                DueText = string.IsNullOrEmpty(due.Text) ? "未设结束" : due.Text,
                DueBrush = UiPalette.Get(string.IsNullOrEmpty(due.Text) ? "#66748A" : due.Color),
                CardColor = task.CardColor,
                HasCardColor = !string.IsNullOrWhiteSpace(task.CardColor),
                CardSurfaceBrush = PanelCardSurface(task),
                CardWireBrush = PanelCardWire(task),
                CardHoverWireBrush = PanelCardWire(task, 0xD0)
            });
        }

        PanelDoing.Clear();
        var doingStage = board.Stages.FirstOrDefault(stage => !stage.IsLocked && !stage.IsDone);
        if (doingStage is not null)
        {
            foreach (var task in board.Tasks.Where(task => task.StageId == doingStage.Id))
            {
                PanelDoing.Add(new PanelTaskViewModel
                {
                    Id = task.Id,
                    Title = task.Title,
                    StageId = task.StageId,
                    Meta = TaskMeta(board, task, includeStage: false),
                    Progress = task.Progress,
                    ProgressText = $"{task.Progress:0.#}%",
                    CardColor = task.CardColor,
                    HasCardColor = !string.IsNullOrWhiteSpace(task.CardColor),
                    CardSurfaceBrush = PanelCardSurface(task),
                    CardWireBrush = PanelCardWire(task),
                    CardHoverWireBrush = PanelCardWire(task, 0xD0)
                });
            }
        }

        PanelToday.Clear();
        var today = DateTimeOffset.Now.Date;
        var dueToday = board.Tasks
            .Where(task => !IsCompleted(task, doneStageIds)
                           && task.EndAt is not null
                           && task.EndAt.Value.ToLocalTime().Date <= today)
            .OrderBy(task => task.EndAt)
            .ToList();
        foreach (var task in dueToday)
        {
            var due = DueDisplay.Describe(task.EndAt);
            PanelToday.Add(new PanelTaskViewModel
            {
                Id = task.Id,
                Title = task.Title,
                StageId = task.StageId,
                Meta = TaskMeta(board, task),
                DueText = due.Text,
                DueBrush = UiPalette.Get(due.Color),
                CardColor = task.CardColor,
                HasCardColor = !string.IsNullOrWhiteSpace(task.CardColor),
                CardSurfaceBrush = PanelCardSurface(task),
                CardWireBrush = PanelCardWire(task),
                CardHoverWireBrush = PanelCardWire(task, 0xD0)
            });
        }
    }

    // 边条任务行跟随卡片颜色：浅底 + 同色描边，与看板卡片一致
    private static Brush PanelCardSurface(TaskItem task) =>
        string.IsNullOrWhiteSpace(task.CardColor) ? UiPalette.Get("#00FFFFFF") : UiPalette.Soft(task.CardColor!, 0x1F);

    private static Brush PanelCardWire(TaskItem task, byte alpha = 0x8C) =>
        string.IsNullOrWhiteSpace(task.CardColor) ? UiPalette.Get("#00FFFFFF") : UiPalette.Soft(task.CardColor!, alpha);

    private static string TaskMeta(Board board, TaskItem task, bool includeStage = true)
    {
        var lane = board.Lanes.FirstOrDefault(item => item.Id == task.LaneId)?.Name ?? "";
        var stage = board.Stages.FirstOrDefault(item => item.Id == task.StageId)?.Name ?? "";
        var meta = includeStage ? $"{lane} · {stage}" : lane;
        return string.IsNullOrWhiteSpace(task.Owner) ? meta : $"{meta} · {task.Owner}";
    }

    private void BuildWeekBars(IReadOnlyList<TaskItem> tasks, IReadOnlySet<long> doneStageIds)
    {
        WeekBars.Clear();
        var today = DateTime.Today;
        var labels = new[] { "日", "一", "二", "三", "四", "五", "六" };
        var counts = new int[7];
        for (var offset = 0; offset < 7; offset++)
        {
            var day = today.AddDays(offset - 6);
            counts[offset] = tasks.Count(task =>
                IsCompleted(task, doneStageIds)
                && (task.CompletedAt?.ToLocalTime().Date ?? task.UpdatedAt.ToLocalTime().Date) == day);
        }

        var max = Math.Max(1, counts.Max());
        for (var offset = 0; offset < 7; offset++)
        {
            var day = today.AddDays(offset - 6);
            WeekBars.Add(new WeekBarViewModel
            {
                Label = offset == 6 ? "今" : labels[(int)day.DayOfWeek],
                CountText = counts[offset].ToString(CultureInfo.InvariantCulture),
                Ratio = counts[offset] == 0 ? 0.04 : Math.Max(0.12, (double)counts[offset] / max)
            });
        }

        WeekSummary = $"近 7 天完成 {counts.Sum()} 项";
    }

    private void BuildCalendar(IReadOnlyList<TaskItem> tasks, IReadOnlySet<long> doneStageIds)
    {
        _calendarByDate = CompletionCalendar.GroupByCompletionDate(tasks, doneStageIds);
        if (_calendarSelected.Year != _calendarMonth.Year || _calendarSelected.Month != _calendarMonth.Month)
        {
            _calendarSelected = _calendarMonth;
        }

        RebuildCalendar();
    }

    /// <summary>切到上/下一个月；目标月份包含今天时默认选中今天，否则选中当月 1 号。</summary>
    public void ShiftCalendarMonth(int delta)
    {
        var month = _calendarMonth.AddMonths(delta);
        _calendarMonth = new DateTime(month.Year, month.Month, 1);
        var today = DateTime.Today;
        _calendarSelected = today.Year == _calendarMonth.Year && today.Month == _calendarMonth.Month
            ? today
            : _calendarMonth;
        RebuildCalendar();
    }

    public void GoCalendarToday()
    {
        var today = DateTime.Today;
        _calendarMonth = new DateTime(today.Year, today.Month, 1);
        _calendarSelected = today;
        RebuildCalendar();
    }

    /// <summary>选中某天；跨月时自动切换到该日期所在月份。</summary>
    public void SelectCalendarDate(DateTime date)
    {
        var target = date.Date;
        _calendarSelected = target;
        if (target.Year == _calendarMonth.Year && target.Month == _calendarMonth.Month)
        {
            foreach (var day in CalendarDays)
            {
                day.IsSelected = day.Date == target;
            }

            UpdateCalendarSelection();
            return;
        }

        _calendarMonth = new DateTime(target.Year, target.Month, 1);
        RebuildCalendar();
    }

    private void RebuildCalendar()
    {
        var today = DateTime.Today;
        CalendarDays.Clear();
        var monthTotal = 0;
        foreach (var date in CompletionCalendar.MonthGrid(_calendarMonth))
        {
            var count = _calendarByDate.TryGetValue(date, out var tasks) ? tasks.Count : 0;
            var inMonth = date.Year == _calendarMonth.Year && date.Month == _calendarMonth.Month;
            if (inMonth)
            {
                monthTotal += count;
            }

            CalendarDays.Add(new CalendarDayViewModel
            {
                Date = date,
                DayText = date.Day.ToString(CultureInfo.InvariantCulture),
                IsCurrentMonth = inMonth,
                IsToday = date == today,
                Count = count,
                IsSelected = date == _calendarSelected
            });
        }

        CalendarTitle = $"{_calendarMonth:yyyy 年 M 月}";
        CalendarMonthSummary = $"本月完成 {monthTotal} 项";
        UpdateCalendarSelection();
    }

    private void UpdateCalendarSelection()
    {
        CalendarTasks.Clear();
        if (_calendarByDate.TryGetValue(_calendarSelected, out var tasks))
        {
            foreach (var task in tasks)
            {
                CalendarTasks.Add(new CompletedTaskViewModel
                {
                    Id = task.Id,
                    Title = task.Title,
                    Meta = _board is null ? "" : TaskMeta(_board, task),
                    TimeText = CompletionCalendar.CompletionMoment(task).ToString("HH:mm", CultureInfo.InvariantCulture),
                    DotBrush = UiPalette.Get(TaskPriorityInfo.Color(task.Priority))
                });
            }
        }

        var weekday = "日一二三四五六"[(int)_calendarSelected.DayOfWeek];
        CalendarSelectedTitle = $"{_calendarSelected:M 月 d 日} · 周{weekday}";
        CalendarSelectedSummary = CalendarTasks.Count == 0
            ? "没有完成记录"
            : $"完成 {CalendarTasks.Count} 项";
    }

    public void SetRecordKindFilter(string kind)
    {
        _recordKindFilter = kind is "stage" or "progress" or "people" ? kind : "all";
        LoadRecords();
    }

    public void SetRecordTaskFilter(string taskId)
    {
        _recordTaskFilter = taskId ?? "";
        LoadRecords();
    }

    private void LoadRecords()
    {
        var logs = _repository.LoadRecentLogs();

        // 任务筛选下拉：取当前记录里出现过的任务
        RecordTaskOptions.Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var taskFilterValid = false;
        foreach (var entry in logs)
        {
            if (seen.Add(entry.Log.TaskId))
            {
                RecordTaskOptions.Add(new RecordTaskOption(entry.Log.TaskId, entry.TaskTitle));
            }

            if (entry.Log.TaskId == _recordTaskFilter)
            {
                taskFilterValid = true;
            }
        }

        if (!taskFilterValid)
        {
            _recordTaskFilter = "";
        }

        var filtered = logs.Where(entry => MatchesRecordFilter(entry.Log)).ToList();

        // 同一任务同分钟连续变更合并为一条，如「进度：39% → 100%」
        var merged = new List<MergedLog>();
        for (var i = filtered.Count - 1; i >= 0; i--)
        {
            var incoming = filtered[i];
            if (merged.Count > 0 && TryMergeLog(merged[^1], incoming) is { } combined)
            {
                merged[^1] = combined;
                continue;
            }

            merged.Add(new MergedLog(
                incoming.Log.TaskId,
                incoming.Log.OccurredAt,
                incoming.Log.Kind,
                incoming.Log.Text,
                incoming.Log.Detail,
                incoming.TaskTitle,
                incoming.LaneName));
        }
        merged.Reverse();

        Records.Clear();
        var groups = new List<(DateTime Day, List<RecordItemViewModel> Items)>();
        var index = new Dictionary<DateTime, int>();

        foreach (var entry in merged)
        {
            var local = entry.OccurredAt.ToLocalTime();
            var day = local.Date;
            if (!index.TryGetValue(day, out var position))
            {
                position = groups.Count;
                index[day] = position;
                groups.Add((day, []));
            }

            groups[position].Items.Add(new RecordItemViewModel
            {
                TaskId = entry.TaskId,
                TimeText = local.ToString("HH:mm", CultureInfo.InvariantCulture),
                Text = entry.Text,
                SourceText = $"{entry.LaneName} · {entry.TaskTitle}",
                Detail = entry.Detail,
                HasDetail = !string.IsNullOrWhiteSpace(entry.Detail),
                DotBrush = UiPalette.Get(entry.Kind switch
                {
                    TaskLogKind.Created => "#3B7BEA",
                    TaskLogKind.Stage => "#B87400",
                    TaskLogKind.Done => "#15855F",
                    _ => "#66748A"
                })
            });
        }

        var today = DateTime.Today;
        foreach (var (day, items) in groups)
        {
            Records.Add(new RecordDayViewModel
            {
                Label = day == today
                    ? "今天"
                    : day == today.AddDays(-1)
                        ? "昨天"
                        : day.ToString("MM月dd日", CultureInfo.InvariantCulture),
                Items = items
            });
        }

        RecordCountText = $"共 {merged.Count} 条流程记录";
    }

    private bool MatchesRecordFilter(TaskLog log)
    {
        if (_recordTaskFilter.Length > 0 && log.TaskId != _recordTaskFilter)
        {
            return false;
        }

        if (_recordKindFilter == "all")
        {
            return true;
        }

        return RecordKindOf(log) == _recordKindFilter;
    }

    private static string RecordKindOf(TaskLog log)
    {
        if (log.Kind is TaskLogKind.Stage or TaskLogKind.Done || log.Text.StartsWith("泳道：", StringComparison.Ordinal)
            || log.Text.StartsWith("分组：", StringComparison.Ordinal))
        {
            return "stage";
        }

        if (log.Text.StartsWith("进度：", StringComparison.Ordinal))
        {
            return "progress";
        }

        if (log.Text.StartsWith("参与人：", StringComparison.Ordinal) || log.Text.StartsWith("负责人：", StringComparison.Ordinal))
        {
            return "people";
        }

        return "other";
    }

    private static MergedLog? TryMergeLog(MergedLog target, TaskLogView incoming)
    {
        if (target.TaskId != incoming.Log.TaskId
            || target.Kind != incoming.Log.Kind
            || target.OccurredAt.ToLocalTime().Minute != incoming.Log.OccurredAt.ToLocalTime().Minute
            || target.Detail is not null
            || incoming.Log.Detail is not null)
        {
            return null;
        }

        var oldSplit = target.Text.Split('：', 2);
        var newSplit = incoming.Log.Text.Split('：', 2);
        if (oldSplit.Length != 2 || newSplit.Length != 2 || oldSplit[0] != newSplit[0])
        {
            return null;
        }

        var oldRange = oldSplit[1].Split(" → ", 2);
        var newRange = newSplit[1].Split(" → ", 2);
        if (oldRange.Length != 2 || newRange.Length != 2 || oldRange[1] != newRange[0])
        {
            return null;
        }

        return target with { Text = $"{oldSplit[0]}：{oldRange[0]} → {newRange[1]}", OccurredAt = incoming.Log.OccurredAt };
    }

    private static bool IsCompleted(TaskItem task, IReadOnlySet<long> doneStageIds) =>
        task.CompletedAt is not null || doneStageIds.Contains(task.StageId);
}

public sealed record RecordTaskOption(string Id, string Title);

internal sealed record MergedLog(
    string TaskId,
    DateTimeOffset OccurredAt,
    string Kind,
    string Text,
    string? Detail,
    string TaskTitle,
    string LaneName);

public sealed class PluginItemViewModel : ObservableObject
{
    // 插件图标底色：按 id 稳定取一组渐变，同一插件每次启动配色一致
    private static readonly (string From, string To)[] TileGradients =
    [
        ("#5B9BFF", "#2F6FEB"),
        ("#3ED0B2", "#0F9B8E"),
        ("#A48BFF", "#7357E8"),
        ("#F6B45C", "#D98324"),
        ("#F584A9", "#D9497F"),
        ("#63CE86", "#23945A"),
    ];

    public PluginItemViewModel(Plugins.PluginManagedItem item)
    {
        Id = item.Id;
        Title = item.Title;
        Version = item.Version;
        Description = item.Description;
        Glyph = item.Glyph;
        Icon = item.Icon;
        Kind = item.Kind;
        Directory = item.Directory;
        _enabled = item.Enabled;
        TileBrush = BuildTileBrush(item.Id);
        Haystack = string.Join('\n',
            item.Title,
            item.Description,
            item.Id,
            KindText);
    }

    /// <summary>由 ViewModel 在 settings 写入后同步标志，避免触发回环。</summary>
    public void SetEnabledSilently(bool value)
    {
        if (_enabled == value)
        {
            return;
        }

        _enabled = value;
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(IsDisabled));
        OnPropertyChanged(nameof(ActionText));
        OnPropertyChanged(nameof(ToggleText));
        OnPropertyChanged(nameof(CanOpen));
    }

    public string Id { get; }
    public string Title { get; }
    public string Version { get; }
    public string Description { get; }
    public string Glyph { get; }
    public ImageSource? Icon { get; }
    public string Kind { get; }
    public string Directory { get; }
    public Brush TileBrush { get; }
    public string KindText => Kind == "interactive" ? "互动" : "独立";
    public string ActionText => _enabled ? "打开" : "启用";
    public string ToggleText => _enabled ? "停用" : "启用";
    public bool IsDisabled => !_enabled;
    public string Haystack { get; }
    public bool HasIcon => Icon is not null;
    public bool HasVersion => Version.Length > 0;
    public bool HasDescription => Description.Length > 0;

    public event EventHandler? UpdateStateChanged;

    private bool _hasUpdate;
    public bool HasUpdate => _hasUpdate;

    private string _updateVersion = "";
    public string UpdateVersion => _updateVersion;

    private bool _isUpdatePending;
    public bool IsUpdatePending => _isUpdatePending;

    private bool _isBusy;
    public bool IsBusy => _isBusy;

    private double _progress;
    public double Progress => _progress;

    private string _installStateText = "";
    public string InstallStateText => _installStateText;

    public bool NeedsUpdate => _hasUpdate && !_isUpdatePending;
    public string UpdateBadgeText => _isUpdatePending ? "待下次启动更新" : $"可更新 v{_updateVersion}";
    public string CompactUpdateText => _isUpdatePending ? "待重启" : "可更新";
    public string UpdateActionText => _isUpdatePending ? "重启后生效" : "更新";
    public bool CanUpdate => _hasUpdate && !_isUpdatePending && !_isBusy;
    public bool CanAction => !_isBusy;
    public bool CanOpen => _enabled && !_isBusy;
    public bool HasStateText => _installStateText.Length > 0;
    public bool ShowProgress => _isBusy;

    public void SetUpdate(PluginCatalogEntry? entry)
    {
        var newer = entry is not null && PluginCatalogParser.IsNewer(entry.Version, Version);
        var version = newer ? entry!.Version : "";
        if (_hasUpdate == newer && string.Equals(_updateVersion, version, StringComparison.Ordinal))
        {
            return;
        }

        _hasUpdate = newer;
        _updateVersion = version;
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateVersion));
        OnPropertyChanged(nameof(NeedsUpdate));
        OnPropertyChanged(nameof(UpdateBadgeText));
        OnPropertyChanged(nameof(CompactUpdateText));
        OnPropertyChanged(nameof(UpdateActionText));
        OnPropertyChanged(nameof(CanUpdate));
        UpdateStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetUpdateState(bool busy, double progress, string stateText, bool pending)
    {
        var busyChanged = _isBusy != busy;
        var pendingChanged = _isUpdatePending != pending;
        _isBusy = busy;
        _progress = Math.Clamp(progress, 0, 1);
        _installStateText = stateText ?? "";
        _isUpdatePending = pending;
        if (busyChanged)
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(ShowProgress));
            OnPropertyChanged(nameof(CanUpdate));
            OnPropertyChanged(nameof(CanAction));
            OnPropertyChanged(nameof(CanOpen));
        }

        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(InstallStateText));
        OnPropertyChanged(nameof(HasStateText));
        if (pendingChanged)
        {
            OnPropertyChanged(nameof(IsUpdatePending));
            OnPropertyChanged(nameof(NeedsUpdate));
            OnPropertyChanged(nameof(UpdateBadgeText));
            OnPropertyChanged(nameof(CompactUpdateText));
            OnPropertyChanged(nameof(UpdateActionText));
            OnPropertyChanged(nameof(CanUpdate));
            UpdateStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool Matches(string query) =>
        query.Length == 0 || Haystack.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled != value)
            {
                _enabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsDisabled));
                OnPropertyChanged(nameof(ActionText));
                OnPropertyChanged(nameof(ToggleText));
                OnPropertyChanged(nameof(CanOpen));
                _enabledChanged?.Invoke(Id, value);
            }
        }
    }

    private Action<string, bool>? _enabledChanged;
    internal void BindEnabledChanged(Action<string, bool> callback) => _enabledChanged = callback;

    internal static Brush BuildTileBrush(string id)
    {
        var hash = 17;
        foreach (var ch in id)
        {
            hash = unchecked(hash * 31 + ch);
        }

        var (from, to) = TileGradients[(hash & 0x7FFFFFFF) % TileGradients.Length];
        var brush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(from),
            (Color)ColorConverter.ConvertFromString(to),
            new Point(0, 0),
            new Point(1, 1));
        brush.Freeze();
        return brush;
    }
}

public sealed class OwnerFilterOption(string id, string name) : ObservableObject
{
    public string Id { get; } = id;

    private string _name = name;
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }
}

public sealed class StageFilterOption(string id, string name) : ObservableObject
{
    public string Id { get; } = id;

    private string _name = name;
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }
}

public sealed class PersonViewModel
{
    public PersonViewModel(Person person, int taskCount, int archivedTaskCount = 0)
    {
        Id = person.Id;
        Name = person.Name;
        Color = person.Color;
        Note = person.Note;
        Title = person.Title;
        Department = person.Department;
        Phone = person.Phone;
        Email = person.Email;
        AvatarPath = person.AvatarPath;
        ColorBrush = UiPalette.Get(person.Color);
        SoftBrush = UiPalette.Soft(person.Color);
        Initial = string.IsNullOrEmpty(person.Name) ? "?" : person.Name[..1];
        TaskCount = taskCount;
        ArchivedTaskCount = archivedTaskCount;

        AvatarImage = PersonAvatarStore.Load(person.AvatarPath);
        AvatarBrush = AvatarImage is null
            ? null
            : new ImageBrush(AvatarImage) { Stretch = Stretch.UniformToFill };
        AvatarBackground = (Brush?)AvatarBrush ?? ColorBrush;

        PositionText = string.Join(" · ",
            new[] { Title, Department }.Where(value => !string.IsNullOrWhiteSpace(value)));
        ContactText = string.Join(" · ",
            new[] { Phone, Email }.Where(value => !string.IsNullOrWhiteSpace(value)));
        ContactGlyph = string.IsNullOrWhiteSpace(Phone) ? "\uE715" : "\uE717";
        ProfileText = PositionText.Length > 0 ? PositionText : Note ?? "";
        SearchHaystack = string.Join('\n', Name, Title, Department, Phone, Email, Note);
    }

    public string Id { get; }
    public string Name { get; }
    public string Color { get; }
    public string? Note { get; }
    public string? Title { get; }
    public string? Department { get; }
    public string? Phone { get; }
    public string? Email { get; }
    /// <summary>数据库里的头像文件名。</summary>
    public string? AvatarPath { get; }
    public ImageSource? AvatarImage { get; }
    public Brush? AvatarBrush { get; }
    /// <summary>有头像时是图片画刷，否则回落到颜色圆底。</summary>
    public Brush AvatarBackground { get; }
    public bool HasAvatar => AvatarImage is not null;
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    public Brush ColorBrush { get; }
    public Brush SoftBrush { get; }
    public string Initial { get; }
    public int TaskCount { get; }
    /// <summary>已归档任务里引用此人的任务数（删除时会与在板任务一并清空引用）。</summary>
    public int ArchivedTaskCount { get; }
    public string TaskCountText => $"{TaskCount} 个任务";
    /// <summary>职位与部门，用于卡片第二行。</summary>
    public string PositionText { get; }
    public bool HasPosition => PositionText.Length > 0;
    /// <summary>手机与邮箱拼成一行，用于卡片联系方式行。</summary>
    public string ContactText { get; }
    public bool HasContact => ContactText.Length > 0;
    /// <summary>Segoe MDL2 字形：有手机显示电话，否则显示邮件。</summary>
    public string ContactGlyph { get; }
    /// <summary>选人列表里的次要说明：优先职位，其次备注。</summary>
    public string ProfileText { get; }
    public bool HasProfileText => ProfileText.Length > 0;
    public string SearchHaystack { get; }
}

public sealed class LaneRowViewModel(long id, string laneName, string colorHex, int stageCount, bool showLabel)
{
    public long Id { get; } = id;
    public string LaneName { get; } = laneName;
    public string ColorHex { get; } = colorHex;
    public Brush ColorBrush { get; } = UiPalette.Get(colorHex);
    public Brush BandBrush { get; } = UiPalette.Soft(colorHex, 0x0A);
    public Brush BandBorderBrush { get; } = UiPalette.Soft(colorHex, 0x1C);
    public int StageCount { get; } = Math.Max(1, stageCount);
    public bool ShowLabel { get; } = showLabel;
    public double Progress { get; set; }
    public string ProgressText { get; set; } = "0%";
    public string DetailText { get; set; } = "";
    public List<StageCellViewModel> Cells { get; } = [];
}
