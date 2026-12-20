using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Buoy.App.Controls;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Windows;

public partial class TaskEditorWindow : Window
{
    private readonly BoardViewModel _viewModel;
    private readonly bool _createMode;
    private TaskCardViewModel _task;
    private TaskCardViewModel? _createdTask;
    private readonly DispatcherTimer _savedTimer;
    private readonly DispatcherTimer _fileHintTimer;
    private readonly ObservableCollection<TagChipViewModel> _tags = [];
    private const string XamlNotePrefix = RichTextDocument.XamlPrefix;
    private const string SavedHintDefault = "修改自动保存 · Esc 关闭";
    private const double DefaultFontSize = 12.5;
    private const double RingSize = 50;
    private const double RingThickness = 4.5;
    private const string EditorBoundsSetting = "editor.bounds.v3";
    private const string LegacyEditorBoundsSetting = "editor.bounds.v2";
    private const double LegacyEditorHeightGrowth = 60;
    private static readonly SolidColorBrush TableLineBrush = BrushFrom("#E2E8F0");
    private static readonly SolidColorBrush TableHeadBrush = BrushFrom("#F3F6FA");
    private static readonly SolidColorBrush TablePickHotBrush = BrushFrom("#D6E8FF");
    private static readonly SolidColorBrush TablePickHotBorder = BrushFrom("#3B7BEA");
    private const double TableCellPadV = 5;
    private const double TableCellPadH = 8;
    private const double TableBorderHitSlop = 4;
    private readonly List<Button> _tablePickButtons = [];
    private TableBorderDrag? _tableDrag;
    private string _snapshot = "";
    private bool _ready;
    private bool _loadingDetail;
    private bool _syncingFontSize;
    private bool _needsReason;
    private string? _ownerId;
    private List<string> _memberIds = [];
    private bool _pickerMembersMode;
    private string? _cardColor;
    private TaskPriority _priority;
    private long _stageId;
    private string? _subtaskRenamingId;
    private TextBox? _subtaskRenameBox;
    private Rect? _normalBounds;

    private static readonly (string Hex, string Label)[] CardColorOptions =
    [
        ("", "默认白色"),
        ("#FF5D6C", "玫红"),
        ("#FF7A5C", "珊瑚"),
        ("#F5A524", "橙"),
        ("#F7C948", "琥珀"),
        ("#8FD14F", "青柠"),
        ("#33D69F", "薄荷"),
        ("#22C3B4", "青碧"),
        ("#38BDF8", "天蓝"),
        ("#7FB0FF", "浅蓝"),
        ("#4C8DFF", "蓝"),
        ("#7C6CFF", "靛蓝"),
        ("#B07CFF", "紫"),
        ("#E879F9", "洋红"),
        ("#F472B6", "粉"),
        ("#7F8EA6", "灰蓝")
    ];

    /// <summary>
    /// 新建任务：先打开空白详情，填写主题后才写入数据库；
    /// 主题为空直接关闭则不产生任何记录。
    /// </summary>
    public static TaskEditorWindow CreateNew(BoardViewModel viewModel, long laneId, long stageId)
    {
        var lane = viewModel.Lanes.FirstOrDefault(item => item.Id == laneId)
                   ?? viewModel.Lanes.FirstOrDefault();
        var stage = viewModel.Stages.FirstOrDefault(item => item.Id == stageId)
                    ?? viewModel.Stages.FirstOrDefault();
        var now = DateTimeOffset.Now;
        var draft = new TaskCardViewModel(
            new TaskItem
            {
                Id = "",
                Title = "",
                LaneId = lane?.Id ?? 0,
                StageId = stage?.Id ?? 0,
                Priority = TaskPriority.Normal,
                CreatedAt = now,
                UpdatedAt = now
            },
            lane?.LaneName ?? "",
            stage?.Name ?? "",
            stage?.IsDone == true,
            stage?.ColorHex,
            stage?.IsStart == true);

        return new TaskEditorWindow(viewModel, draft, createMode: true);
    }

    public TaskEditorWindow(BoardViewModel viewModel, TaskCardViewModel task)
        : this(viewModel, task, createMode: false)
    {
    }

    private TaskEditorWindow(BoardViewModel viewModel, TaskCardViewModel task, bool createMode)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _task = task;
        _createMode = createMode;
        RestoreWindowBounds();

        _savedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        _savedTimer.Tick += (_, _) => ResetSavedHint();

        _fileHintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _fileHintTimer.Tick += (_, _) =>
        {
            _fileHintTimer.Stop();
            FileHintText.Text = "";
        };

        // 单分组时不显示分组下拉，泳道即全部信息
        if (viewModel.Lanes.Count <= 1)
        {
            LaneField.Visibility = Visibility.Collapsed;
        }

        LaneBox.ItemsSource = viewModel.Lanes
            .Select(lane => new LocationOption(lane.Id, lane.LaneName))
            .ToList();

        TitleBox.Text = task.Title;
        CreatedText.Text = $"创建于 {task.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
        BreadcrumbLane.Text = task.LaneName;
        StartField.Date = task.StartAt?.ToLocalTime().Date;
        EndField.Date = task.EndAt?.ToLocalTime().Date;
        _ownerId = task.OwnerId;
        _memberIds = task.MemberIds.ToList();
        _priority = task.Priority;
        _stageId = task.StageId;
        _cardColor = task.CardColor;
        BuildCardColorSwatches();
        ApplyCardColorTheme();
        TagList.ItemsSource = _tags;
        foreach (var tag in TaskTags.Normalize(task.Tags))
        {
            _tags.Add(new TagChipViewModel(tag));
        }

        LoadDetail(task.Note);
        ProgressSlider.Value = Math.Clamp(task.Progress, 0, 100);
        UpdateProgressRing(ProgressSlider.Value);

        BuildStatusOptions();
        SyncStageChip();
        UpdatePriorityChips();

        LaneBox.SelectedValue = task.LaneId;

        _ready = true;
        _snapshot = FormState();
        UpdateLocation();
        UpdateOwnerChip();
        UpdateMemberChips();
        UpdateDetailPlaceholder();
        UpdateWordCount();
        RefreshLogs();
        RefreshAttachments();

        if (_createMode)
        {
            // 覆盖按“已有任务”填充的文案：主题为空时关闭不会留下记录
            Title = "新建任务";
            BreadcrumbTail.Text = "新建任务";
            CreatedText.Text = "填写主题后自动保存";
            SaveHint.Text = "填写主题后自动保存 · Esc 关闭";
            DeleteButton.Visibility = Visibility.Collapsed;
            TitlePlaceholder.Visibility = Visibility.Visible;
        }

        // 链接原文件：切回窗口时刷新大小与有效性，原文件改名或移走后立刻能看出来。
        Activated += (_, _) =>
        {
            RefreshAttachments();
            RefreshLogs();
        };

        DataObject.AddPastingHandler(SubtaskInput, SubtaskInput_Pasting);
        DataObject.AddPastingHandler(DetailBox, DetailBox_Pasting);
        DetailBox.PreviewKeyDown += DetailBox_PreviewKeyDown;

        // 表格操作条跟随光标与滚动位置
        DetailBox.SelectionChanged += (_, _) =>
        {
            UpdateTableBar();
            SyncFontSizeBox();
        };
        DetailBox.SizeChanged += (_, _) => UpdateTableBar();
        DetailBox.LostKeyboardFocus += (_, _) => TableBar.Visibility = Visibility.Collapsed;

        // 表格边界拖拽调整列宽/行高
        DetailBox.PreviewMouseMove += DetailBox_PreviewMouseMove;
        DetailBox.PreviewMouseLeftButtonDown += DetailBox_PreviewMouseLeftButtonDown;
        DetailBox.PreviewMouseLeftButtonUp += DetailBox_PreviewMouseLeftButtonUp;
        DetailBox.LostMouseCapture += (_, _) => _tableDrag = null;
        DetailBox.MouseLeave += (_, _) =>
        {
            if (_tableDrag is null)
            {
                DetailBox.Cursor = Cursors.IBeam;
            }
        };

        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
            if (DetailBox.Template.FindName("PART_ContentHost", DetailBox) is ScrollViewer scroller)
            {
                scroller.ScrollChanged += (_, _) => UpdateTableBar();
            }
        };
    }

    public event Action<TaskEdit>? Saved;

    /// <summary>新任务首次写入数据库后触发，参数是创建出来的任务快照。</summary>
    public event Action<TaskCardViewModel>? Created;

    /// <summary>新建模式下已经落库的任务；未填写主题关闭时为 null。</summary>
    public TaskCardViewModel? CreatedTask => _createdTask;

    /// <summary>点击「任务进展」并要求打开独立进展窗口，参数为任务 Id。</summary>
    public event Action<string>? ProgressRequested;

    public bool Deleted { get; private set; }

    // ===== 窗口尺寸与位置记忆 =====

    private void RestoreWindowBounds()
    {
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, work.Width - 72);
        Height = Math.Min(Height, work.Height - 96);

        var raw = _viewModel.GetSetting(EditorBoundsSetting);
        var legacy = false;
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = _viewModel.GetSetting(LegacyEditorBoundsSetting);
            legacy = !string.IsNullOrWhiteSpace(raw);
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var parts = raw.Split(',');
        if (parts.Length != 4
            || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var left)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var top)
            || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var width)
            || !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var height))
        {
            return;
        }

        Width = Math.Clamp(width, MinWidth, Math.Max(MinWidth, work.Width));
        Height = Math.Clamp(
            height + (legacy ? LegacyEditorHeightGrowth : 0),
            MinHeight,
            Math.Max(MinHeight, work.Height));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - Width));
        Top = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - Height));
    }

    private void SaveWindowBounds()
    {
        var bounds = _normalBounds ?? new Rect(Left, Top, Width, Height);
        _viewModel.SetSetting(
            EditorBoundsSetting,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{bounds.Left:0},{bounds.Top:0},{bounds.Width:0},{bounds.Height:0}"));
    }

    private void RefreshLogs()
    {
        var logs = _viewModel.GetTaskLogs(_task.Id);
        ProgressCountText.Text = logs.Count.ToString(CultureInfo.InvariantCulture);
    }

    private string FormState()
    {
        return string.Join("|",
            TitleBox.Text.Trim(),
            TaskPriorityInfo.Key(_priority),
            LaneBox.SelectedValue,
            _stageId,
            FormatDate(StartField.Date),
            FormatDate(EndField.Date),
            _ownerId ?? "",
            string.Join(",", _memberIds),
            _cardColor ?? "",
            string.Join("，", _tags.Select(tag => tag.Text)),
            Math.Round(ProgressSlider.Value).ToString(CultureInfo.InvariantCulture),
            DetailSignature(),
            ChangeNoteBox.Text.Trim());
    }

    private void UpdateSaveState()
    {
        if (!_ready)
        {
            return;
        }

        // 「关闭」始终可用；错误走红框 + toast，保存由自动保存兜底
        var error = ValidateForm();
        if (error is { } invalid)
        {
            ShowError(invalid.Message, invalid.Target);
        }
        else
        {
            UiHint.ClearErrors(this);
        }
    }

    private (string Message, UIElement Target)? ValidateForm()
    {
        if (TitleBox.Text.Trim().Length == 0)
        {
            // 新建任务还没填主题时允许直接关闭：等同于放弃，不写库
            if (_createMode && _createdTask is null)
            {
                return null;
            }

            return ("任务主题不能为空", TitleBox);
        }

        if (StartField.Date is { } start && EndField.Date is { } end && start > end)
        {
            return ("开始时间不能晚于结束时间", EndField);
        }

        if (LaneBox.SelectedValue is not long || _stageId <= 0)
        {
            return ("请选择分组与状态", LaneBox);
        }

        if (_needsReason && ChangeNoteBox.Text.Trim().Length == 0)
        {
            return ($"进入「{CurrentStageName()}」需要填写原因", ChangeNoteBox);
        }

        return null;
    }

    private void Field_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TitlePlaceholder is not null)
        {
            TitlePlaceholder.Visibility = _createMode && TitleBox.Text.Length == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        UpdateSaveState();
    }

    private void StartDate_Changed(object? sender, EventArgs e) => UpdateSaveState();

    private void EndDate_Changed(object? sender, EventArgs e) => UpdateSaveState();

    private static string FormatDate(DateTime? date) =>
        date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    private void UpdateLocation()
    {
        if (!_ready)
        {
            return;
        }

        var laneName = (LaneBox.SelectedItem as LocationOption)?.Name ?? _task.LaneName;
        var stage = CurrentStage();
        BreadcrumbLane.Text = laneName;

        var laneChanged = LaneBox.SelectedValue is long laneId && laneId != _task.LaneId;
        var stageChanged = _stageId != _task.StageId;
        _needsReason = stageChanged && stage?.RequiresReason == true;
        ChangeNotePanel.Visibility = laneChanged || stageChanged ? Visibility.Visible : Visibility.Collapsed;
        ChangeNoteLabel.Text = _needsReason ? "进入该泳道的原因（必填）" : "变更说明（选填）";
        ChangeNoteHint.Text = _needsReason
            ? "这条泳道要求说明停留原因，会记入流程"
            : "为什么换状态或泳道？会记入流程";
        if (ChangeNotePanel.Visibility == Visibility.Collapsed && ChangeNoteBox.Text.Length > 0)
        {
            ChangeNoteBox.Clear();
        }

        // 有子任务或进入完成泳道时进度由规则决定，滑杆只展示不可拖
        SyncProgressUi();
        RefreshSubtasksUi();

        SyncStageChip();
        UpdateSaveState();
    }

    private StageHeaderViewModel? CurrentStage() =>
        _viewModel.Stages.FirstOrDefault(stage => stage.Id == _stageId);

    private string CurrentStageName() => CurrentStage()?.Name ?? _task.StageName;

    private void FocusChangeNote()
    {
        if (_needsReason && ChangeNotePanel.Visibility == Visibility.Visible)
        {
            ChangeNotePanel.BringIntoView();
            ChangeNoteBox.Focus();
        }
    }

    private void Location_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateLocation();
        FocusChangeNote();
    }

    private void ProgressSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateProgressRing(e.NewValue);
        UpdateSaveState();
    }

    private void UpdateProgressRing(double value)
    {
        var percent = Math.Clamp(value, 0, 100);
        if (ProgressText is not null)
        {
            ProgressText.Text = $"{percent:0}%";
        }

        if (ProgressArc is null)
        {
            return;
        }

        if (percent <= 0.1)
        {
            ProgressArc.Data = null;
            return;
        }

        var radius = (RingSize - RingThickness) / 2.0;
        var center = new Point(RingSize / 2.0, RingSize / 2.0);
        if (percent >= 99.9)
        {
            ProgressArc.Data = new EllipseGeometry(center, radius, radius);
            return;
        }

        var sweep = 359.99 * percent / 100.0;
        var start = PointOnCircle(center, radius, -90);
        var end = PointOnCircle(center, radius, -90 + sweep);
        var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment(
            end,
            new Size(radius, radius),
            0,
            sweep > 180,
            SweepDirection.Clockwise,
            true));
        ProgressArc.Data = new PathGeometry([figure]);
    }

    private static Point PointOnCircle(Point center, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }

    // ===== 子任务 =====

    private bool IsSubtaskReadonly => CurrentStage()?.IsDone == true;

    /// <summary>新建任务尚未落库（主题为空）时先不显示子任务区。</summary>
    private bool SubtaskAreaAvailable => !(_createMode && _createdTask is null);

    private void SyncProgressUi()
    {
        var stageDone = CurrentStage()?.IsDone == true;
        var hasSubtasks = _task.HasSubtasks;
        var total = _task.SubtaskTotal;
        var done = stageDone ? total : _task.SubtaskDoneCount;
        var auto = stageDone || hasSubtasks;

        ProgressSlider.IsEnabled = !auto;
        if (stageDone)
        {
            if (ProgressSlider.Value < 100)
            {
                ProgressSlider.Value = 100;
            }
        }
        else if (hasSubtasks)
        {
            var derived = Math.Clamp(_task.Progress, 0, 100);
            if (Math.Abs(ProgressSlider.Value - derived) > 0.001)
            {
                ProgressSlider.Value = derived;
            }
        }

        UpdateProgressRing(ProgressSlider.Value);

        if (hasSubtasks)
        {
            SubtaskAutoNote.Visibility = Visibility.Visible;
            SubtaskAutoText.Text = $"由子任务自动计算（{done} / {total}）";
        }
        else
        {
            SubtaskAutoNote.Visibility = Visibility.Collapsed;
        }

        var highlight = hasSubtasks && done == total && !stageDone;
        ProgressArc.Stroke = (Brush)FindResource(highlight ? "SuccessBrush" : "AccentBrush");
        ProgressText.Foreground = (Brush)FindResource(highlight ? "SuccessBrush" : "AccentTextBrush");
    }

    private void RefreshSubtasksUi()
    {
        if (!SubtaskAreaAvailable)
        {
            _subtaskRenamingId = null;
            _subtaskRenameBox = null;
            SubtaskSection.Visibility = Visibility.Collapsed;
            return;
        }

        SubtaskSection.Visibility = Visibility.Visible;
        var stageDone = IsSubtaskReadonly;
        if (stageDone)
        {
            _subtaskRenamingId = null;
            _subtaskRenameBox = null;
        }

        var items = _task.Subtasks;
        var total = items.Count;
        var done = stageDone ? total : items.Count(item => item.IsDone);
        var allDone = total > 0 && done == total;
        var editing = !stageDone;

        SubtaskHead.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        SubtaskListScroll.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        SubtaskCountText.Text = $"{done} / {total}";
        SubtaskCountPill.Background = (Brush)FindResource(allDone ? "SuccessSoftBrush" : "AccentSoftBrush");
        SubtaskCountPill.BorderBrush = (Brush)FindResource(allDone ? "SuccessLineBrush" : "AccentLineBrush");
        SubtaskCountText.Foreground = (Brush)FindResource(allDone ? "SuccessBrush" : "AccentTextBrush");

        SubtaskAddRow.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        SubtaskAddRow.BorderThickness = total > 0 ? new Thickness(0, 1, 0, 0) : new Thickness(0);
        SubtaskAddRow.Padding = total > 0 ? new Thickness(12, 8, 12, 9) : new Thickness(12, 10, 12, 10);
        if (editing)
        {
            SubtaskInputPlaceholder.Text = total > 0 ? "添加子任务，回车保存" : "添加子任务…";
            SubtaskInputPlaceholder.Visibility = SubtaskInput.Text.Length == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        SubtaskReadonly.Visibility = stageDone ? Visibility.Visible : Visibility.Collapsed;
        SubtaskReadonly.BorderThickness = total > 0 ? new Thickness(0, 1, 0, 0) : new Thickness(0);

        SubtaskHint.Visibility = total == 0 && !stageDone && _task.Progress > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        RebuildSubtaskRows(items, editing, stageDone);
    }

    private void RebuildSubtaskRows(IReadOnlyList<SubtaskItem> items, bool editing, bool stageDone)
    {
        _subtaskRenameBox = null;
        if (_subtaskRenamingId is not null && items.All(item => item.Id != _subtaskRenamingId))
        {
            _subtaskRenamingId = null;
        }

        SubtaskList.Children.Clear();
        var textBrush = (Brush)FindResource("TextBrush");
        var faintBrush = (Brush)FindResource("FaintTextBrush");
        var rowStyle = editing ? TryFindResource("SubtaskRow") as Style : null;
        var checkStyle = TryFindResource("SubtaskCheck") as Style;
        var deleteStyle = TryFindResource("SubtaskDelete") as Style;
        var inputStyle = TryFindResource("SubtaskInlineInput") as Style;

        foreach (var item in items)
        {
            var done = stageDone || item.IsDone;
            var row = new Border { Tag = item.Id };
            if (rowStyle is not null)
            {
                row.Style = rowStyle;
            }
            else
            {
                row.Background = Brushes.Transparent;
            }

            if (editing)
            {
                row.MouseLeftButtonDown += SubtaskRow_MouseLeftButtonDown;
            }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var check = new ToggleButton
            {
                Style = checkStyle,
                Tag = item.Id,
                IsChecked = done,
                IsEnabled = !stageDone,
                ToolTip = done ? "取消完成" : "标记完成",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            AutomationProperties.SetName(check, done ? "取消完成子任务" : "标记完成子任务");
            check.Click += SubtaskCheck_Click;
            grid.Children.Add(check);

            if (editing && _subtaskRenamingId == item.Id)
            {
                var box = new TextBox
                {
                    Style = inputStyle,
                    Text = item.Title,
                    MaxLength = SubtaskItem.MaxTitleLength,
                    VerticalAlignment = VerticalAlignment.Center
                };
                box.LostKeyboardFocus += SubtaskRenameBox_LostKeyboardFocus;
                Grid.SetColumn(box, 1);
                grid.Children.Add(box);
                _subtaskRenameBox = box;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (ReferenceEquals(_subtaskRenameBox, box))
                    {
                        box.Focus();
                        box.SelectAll();
                    }
                }));
            }
            else
            {
                var text = new TextBlock
                {
                    Text = item.Title,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = done ? faintBrush : textBrush,
                    TextDecorations = done ? TextDecorations.Strikethrough : null
                };
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
            }

            if (editing)
            {
                var delete = new Button
                {
                    Style = deleteStyle,
                    Tag = item.Id,
                    ToolTip = "删除子任务",
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 0, 0)
                };
                AutomationProperties.SetName(delete, "删除子任务");
                delete.Click += SubtaskDelete_Click;
                Grid.SetColumn(delete, 2);
                grid.Children.Add(delete);
            }

            row.Child = grid;
            SubtaskList.Children.Add(row);
        }
    }

    private void ApplyFreshTask(TaskCardViewModel? fresh)
    {
        if (fresh is not null)
        {
            _task = fresh;
            if (_subtaskRenamingId is not null && _task.Subtasks.All(item => item.Id != _subtaskRenamingId))
            {
                _subtaskRenamingId = null;
                _subtaskRenameBox = null;
            }
        }

        SyncProgressUi();
        RefreshSubtasksUi();
    }

    private void RefreshTaskFromViewModel()
    {
        if (_task.Id.Length == 0)
        {
            return;
        }

        if (_viewModel.FindTask(_task.Id) is { } fresh)
        {
            ApplyFreshTask(fresh);
        }
    }

    private bool AddSubtaskFromText(string raw)
    {
        if (!SubtaskAreaAvailable || IsSubtaskReadonly)
        {
            return false;
        }

        var title = raw.Trim();
        if (title.Length == 0)
        {
            return false;
        }

        var fresh = _viewModel.AddSubtask(_task.Id, title);
        ApplyFreshTask(fresh);
        return true;
    }

    private void SubtaskInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SubtaskInputPlaceholder is null)
        {
            return;
        }

        SubtaskInputPlaceholder.Visibility = SubtaskInput.Text.Length == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SubtaskInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        if (AddSubtaskFromText(SubtaskInput.Text))
        {
            SubtaskInput.Clear();
        }

        SubtaskInput.Focus();
    }

    private void SubtaskInput_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!SubtaskAreaAvailable || IsSubtaskReadonly)
        {
            e.CancelCommand();
            return;
        }

        if (e.DataObject.GetData(DataFormats.UnicodeText) is not string text
            || (text.IndexOf('\r') < 0 && text.IndexOf('\n') < 0))
        {
            return;
        }

        // 多行粘贴按行拆成多条，和逐条回车添加一致
        e.CancelCommand();
        var added = false;
        foreach (var part in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (AddSubtaskFromText(part))
            {
                added = true;
            }
        }

        if (added)
        {
            SubtaskInput.Clear();
        }
    }

    private void SubtaskCheck_Click(object sender, RoutedEventArgs e)
    {
        if (IsSubtaskReadonly || sender is not ToggleButton { Tag: string id } toggle)
        {
            return;
        }

        var fresh = _viewModel.SetSubtaskDone(_task.Id, id, toggle.IsChecked == true);
        ApplyFreshTask(fresh);
    }

    private void SubtaskDelete_Click(object sender, RoutedEventArgs e)
    {
        if (IsSubtaskReadonly || sender is not FrameworkElement { Tag: string id })
        {
            return;
        }

        var fresh = _viewModel.DeleteSubtask(_task.Id, id);
        ApplyFreshTask(fresh);
    }

    private void SubtaskRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || IsSubtaskReadonly || sender is not Border { Tag: string id })
        {
            return;
        }

        if (IsInsideButton(e.OriginalSource as DependencyObject))
        {
            return;
        }

        e.Handled = true;
        BeginSubtaskRename(id);
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or TextBoxBase)
            {
                return true;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private void BeginSubtaskRename(string id)
    {
        if (IsSubtaskReadonly)
        {
            return;
        }

        if (_subtaskRenamingId is not null && _subtaskRenamingId != id)
        {
            CommitSubtaskRename();
        }

        if (_subtaskRenamingId == id && _subtaskRenameBox is not null)
        {
            return;
        }

        _subtaskRenamingId = id;
        RefreshSubtasksUi();
    }

    private void CommitSubtaskRename()
    {
        var box = _subtaskRenameBox;
        if (box is null || _subtaskRenamingId is not { } id)
        {
            return;
        }

        var current = _task.Subtasks.FirstOrDefault(item => item.Id == id);
        var text = box.Text.Trim();
        _subtaskRenamingId = null;
        _subtaskRenameBox = null;
        if (current is null || text.Length == 0 || string.Equals(text, current.Title, StringComparison.Ordinal))
        {
            RefreshSubtasksUi();
            return;
        }

        var fresh = _viewModel.RenameSubtask(_task.Id, id, text);
        ApplyFreshTask(fresh);
    }

    private void CancelSubtaskRename()
    {
        if (_subtaskRenameBox is null && _subtaskRenamingId is null)
        {
            return;
        }

        _subtaskRenamingId = null;
        _subtaskRenameBox = null;
        RefreshSubtasksUi();
    }

    private void SubtaskRenameBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_subtaskRenameBox is not null && ReferenceEquals(sender, _subtaskRenameBox))
        {
            CommitSubtaskRename();
        }
    }

    // ===== 顶部胶囊：状态 / 紧急 / 重要 =====

    private void BuildStatusOptions()
    {
        if (StatusOptions is null)
        {
            return;
        }

        StatusOptions.Children.Clear();
        foreach (var stage in _viewModel.Stages)
        {
            var row = new Button
            {
                Style = (Style)FindResource("PickRow"),
                Tag = stage.Id,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.Children.Add(new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = stage.ColorBrush,
                VerticalAlignment = VerticalAlignment.Center
            });

            var name = new TextBlock
            {
                Text = stage.Name,
                FontSize = 11.5,
                Margin = new Thickness(8, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(name, 1);
            grid.Children.Add(name);

            if (stage.Id == _stageId)
            {
                var check = new TextBlock
                {
                    Text = "\uE73E",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 10,
                    Foreground = (Brush)FindResource("AccentTextBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(check, 2);
                grid.Children.Add(check);
            }

            row.Content = grid;
            row.Click += StatusOption_Click;
            StatusOptions.Children.Add(row);
        }
    }

    private void StatusChip_Click(object sender, RoutedEventArgs e)
    {
        BuildStatusOptions();
        StatusPopup.PlacementTarget = StatusChip;
        StatusPopup.IsOpen = true;
    }

    private void StatusOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: long stageId })
        {
            return;
        }

        StatusPopup.IsOpen = false;
        _stageId = stageId;
        SyncStageChip();
        UpdateLocation();
        FocusChangeNote();
    }

    private void SyncStageChip()
    {
        if (StatusText is null || StatusDot is null)
        {
            return;
        }

        var stage = CurrentStage();
        if (stage is null)
        {
            return;
        }

        StatusDot.Fill = stage.ColorBrush;
        StatusText.Text = stage.Name;
    }

    private void UrgentChip_Click(object sender, RoutedEventArgs e)
    {
        _priority = TogglePriority(_priority, TaskPriority.Urgent);
        UpdatePriorityChips();
        UpdateSaveState();
    }

    private void ImportantChip_Click(object sender, RoutedEventArgs e)
    {
        _priority = TogglePriority(_priority, TaskPriority.High);
        UpdatePriorityChips();
        UpdateSaveState();
    }

    private static TaskPriority TogglePriority(TaskPriority current, TaskPriority flag) =>
        TaskPriorityInfo.Matches(current, flag) ? current & ~flag : current | flag;

    private void UpdatePriorityChips()
    {
        if (UrgentChip is null || ImportantChip is null)
        {
            return;
        }

        ApplyPriorityChip(UrgentChip, TaskPriorityInfo.HasUrgent(_priority), "DangerSoftBrush", "DangerLineBrush", "DangerBrush");
        ApplyPriorityChip(ImportantChip, TaskPriorityInfo.HasHigh(_priority), "WarningSoftBrush", "WarningLineBrush", "WarningBrush");
    }

    private void ApplyPriorityChip(Button chip, bool active, string softKey, string lineKey, string textKey)
    {
        chip.Background = (Brush)FindResource(active ? softKey : "SurfaceAltBrush");
        chip.BorderBrush = (Brush)FindResource(active ? lineKey : "BorderSoftBrush");
        chip.Foreground = (Brush)FindResource(active ? textKey : "MutedBrush");
    }

    private void LoadDetail(string? content)
    {
        // 载入富文本过程中 TextRange.Load 会边合并段落边触发 TextChanged，
        // 此时列表里可能短暂存在 Paragraph，任何枚举都会中断加载，先屏蔽中间态。
        _loadingDetail = true;
        try
        {
            DetailBox.Document.Blocks.Clear();
            if (string.IsNullOrWhiteSpace(content))
            {
                DetailBox.Document.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
                return;
            }

            var range = new TextRange(DetailBox.Document.ContentStart, DetailBox.Document.ContentEnd);
            if (content.StartsWith(XamlNotePrefix, StringComparison.Ordinal))
            {
                try
                {
                    using var stream = new MemoryStream(Convert.FromBase64String(content[XamlNotePrefix.Length..]));
                    range.Load(stream, DataFormats.XamlPackage);
                    return;
                }
                catch (Exception ex)
                {
                    CrashLogger.Write(ex);
                    DetailBox.Document.Blocks.Clear();
                }
            }

            if (content.StartsWith("{\\rtf", StringComparison.Ordinal))
            {
                try
                {
                    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
                    range.Load(stream, DataFormats.Rtf);
                    return;
                }
                catch
                {
                    DetailBox.Document.Blocks.Clear();
                }
            }

            foreach (var line in content.Replace("\r\n", "\n").Split('\n'))
            {
                DetailBox.Document.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0, 0, 0, 4) });
            }
        }
        finally
        {
            _loadingDetail = false;
            UpdateDetailPlaceholder();
            UpdateWordCount();
            SyncFontSizeBox();
            // 等文档完成首次布局后再决定是否需要横向滚动
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(SyncDocumentWidth));
        }
    }

    private string SaveDetail()
    {
        if (DetailEmpty())
        {
            return "";
        }

        var range = new TextRange(DetailBox.Document.ContentStart, DetailBox.Document.ContentEnd);
        using var stream = new MemoryStream();
        range.Save(stream, DataFormats.XamlPackage);
        return XamlNotePrefix + Convert.ToBase64String(stream.ToArray());
    }

    // XamlPackage 包内含时间戳，字节每次保存都不同，不能用于脏检查
    private string DetailSignature() => RichTextDocument.Signature(DetailBox.Document);

    private bool DetailEmpty() => RichTextDocument.IsEmpty(DetailBox.Document);

    private void UpdateDetailPlaceholder() =>
        DetailPlaceholder.Visibility = DetailEmpty() ? Visibility.Visible : Visibility.Collapsed;

    private void Detail_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingDetail)
        {
            return;
        }

        UpdateDetailPlaceholder();
        UpdateWordCount();
        UpdateTableBar();
        SyncDocumentWidth();
        UpdateSaveState();
    }

    private void UpdateWordCount()
    {
        if (WordCountText is null || DetailBox?.Document is null)
        {
            return;
        }

        var text = new TextRange(DetailBox.Document.ContentStart, DetailBox.Document.ContentEnd).Text;
        var count = text.Replace("\r", "").Replace("\n", "").Trim().Length;
        WordCountText.Text = $"字数：{count}";
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => RunCommand(ApplicationCommands.Undo);

    private void Redo_Click(object sender, RoutedEventArgs e) => RunCommand(ApplicationCommands.Redo);

    private void Strike_Click(object sender, RoutedEventArgs e)
    {
        DetailBox.Focus();
        var selection = DetailBox.Selection;
        var current = selection.GetPropertyValue(Inline.TextDecorationsProperty);
        var decorated = current is TextDecorationCollection { Count: > 0 };
        selection.ApplyPropertyValue(
            Inline.TextDecorationsProperty,
            decorated ? null : TextDecorations.Strikethrough);
        UpdateSaveState();
    }

    private void FontSizeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingFontSize || _loadingDetail)
        {
            return;
        }

        if (FontSizeBox.SelectedItem is not ComboBoxItem { Tag: string raw }
            || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
        {
            return;
        }

        ApplyFontSize(size);
    }

    private void ApplyFontSize(double size)
    {
        DetailBox.Focus();
        DetailBox.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, size);
        UpdateSaveState();
        SyncFontSizeBox();
    }

    private void SyncFontSizeBox()
    {
        if (_syncingFontSize || FontSizeBox is null || DetailBox is null)
        {
            return;
        }

        _syncingFontSize = true;
        try
        {
            var value = DetailBox.Selection.GetPropertyValue(TextElement.FontSizeProperty);
            ComboBoxItem? match = null;
            if (value is double size && !double.IsNaN(size) && !double.IsInfinity(size))
            {
                foreach (var item in FontSizeBox.Items)
                {
                    if (item is ComboBoxItem { Tag: string raw }
                        && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var option)
                        && Math.Abs(option - size) < 0.01)
                    {
                        match = (ComboBoxItem)item;
                        break;
                    }
                }
            }

            FontSizeBox.SelectedItem = match;
        }
        finally
        {
            _syncingFontSize = false;
        }
    }

    private void Bold_Click(object sender, RoutedEventArgs e) => RunCommand(EditingCommands.ToggleBold);

    private void Italic_Click(object sender, RoutedEventArgs e) => RunCommand(EditingCommands.ToggleItalic);

    private void Underline_Click(object sender, RoutedEventArgs e) => RunCommand(EditingCommands.ToggleUnderline);

    private void Bullets_Click(object sender, RoutedEventArgs e) => RunCommand(EditingCommands.ToggleBullets);

    private void Numbering_Click(object sender, RoutedEventArgs e) => RunCommand(EditingCommands.ToggleNumbering);

    private void RunCommand(RoutedUICommand command)
    {
        DetailBox.Focus();
        command.Execute(null, DetailBox);
        UpdateDetailPlaceholder();
        UpdateSaveState();
    }

    private void ClearFormat_Click(object sender, RoutedEventArgs e)
    {
        var selection = DetailBox.Selection;
        selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Normal);
        selection.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Normal);
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, null);
        selection.ApplyPropertyValue(TextElement.FontSizeProperty, DefaultFontSize);
        selection.ApplyPropertyValue(TextElement.ForegroundProperty,
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3D4A5C")));
        selection.ApplyPropertyValue(TextElement.BackgroundProperty, null);
        DetailBox.Focus();
        SyncFontSizeBox();
        UpdateSaveState();
    }

    private void OpenTextColor_Click(object sender, RoutedEventArgs e) => TextColorPopup.IsOpen = true;

    private void OpenHighlight_Click(object sender, RoutedEventArgs e) => HighlightPopup.IsOpen = true;

    private void OpenTable_Click(object sender, RoutedEventArgs e)
    {
        if (TablePickGrid.Children.Count == 0)
        {
            BuildTablePicker();
        }

        TablePopup.IsOpen = true;
    }

    private void TextColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex })
        {
            ApplyTextColor(hex);
        }
    }

    private void ApplyTextColor(string hex)
    {
        var brush = BrushFrom(hex);
        if (DetailBox.Selection.IsEmpty)
        {
            // 没有选中文字时，给光标所在段落整体上色（之后再输入的文字也生效）。
            if (DetailBox.CaretPosition.Paragraph is { } paragraph)
            {
                paragraph.Foreground = brush;
            }
        }
        else
        {
            DetailBox.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, brush);
        }

        TextColorBar.Background = brush;
        TextColorPopup.IsOpen = false;
        DetailBox.Focus();
        UpdateSaveState();
    }

    private void TextColorCustom_Click(object sender, RoutedEventArgs e)
    {
        TextColorPopup.IsOpen = false;
        var picker = new ColorPickerWindow("#3D4A5C", new ColorPickerOptions
        {
            Title = "自定义文字颜色",
            PreviewTitle = "文字颜色预览",
            PreviewSubtitle = "应用到选中的文字",
            PreviewGlyph = "A"
        }) { Owner = this };
        if (picker.ShowDialog() == true && picker.SelectedColor is { } hex)
        {
            ApplyTextColor(hex);
        }
    }

    private void Highlight_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
        {
            ApplyHighlight(tag);
        }
    }

    private void ApplyHighlight(string? tag)
    {
        var brush = tag is null or "none" ? null : BrushFrom(tag);
        if (DetailBox.Selection.IsEmpty)
        {
            // 没有选中文字时，给光标所在段落整体加底色（之后再输入的文字也生效）。
            if (DetailBox.CaretPosition.Paragraph is { } paragraph)
            {
                paragraph.Background = brush;
            }
        }
        else
        {
            DetailBox.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, brush);
        }

        HighlightColorBar.Background = brush ?? Brushes.Transparent;
        HighlightPopup.IsOpen = false;
        DetailBox.Focus();
        UpdateSaveState();
    }

    private void HighlightCustom_Click(object sender, RoutedEventArgs e)
    {
        HighlightPopup.IsOpen = false;
        var picker = new ColorPickerWindow("#FFF2B3", new ColorPickerOptions
        {
            Title = "自定义文字底色",
            PreviewTitle = "文字底色预览",
            PreviewSubtitle = "应用到选中的文字",
            PreviewGlyph = "ab"
        }) { Owner = this };
        if (picker.ShowDialog() == true && picker.SelectedColor is { } hex)
        {
            ApplyHighlight(hex);
        }
    }

    private void BuildTablePicker()
    {
        for (var rows = 1; rows <= 8; rows++)
        {
            for (var cols = 1; cols <= 8; cols++)
            {
                var rowsCopy = rows;
                var colsCopy = cols;
                var button = new Button
                {
                    Style = (Style)FindResource("PickCell"),
                    Tag = $"{rows},{cols}",
                    ToolTip = $"插入 {rows} 行 × {cols} 列"
                };
                button.MouseEnter += (_, _) => HighlightTablePick(rowsCopy, colsCopy);
                button.Click += InsertTableSize_Click;
                TablePickGrid.Children.Add(button);
                _tablePickButtons.Add(button);
            }
        }

        TablePickGrid.MouseLeave += (_, _) => ClearTablePick();
    }

    // 鼠标经过选择器时，把左上角到当前格子的整块行列加深提示
    private void HighlightTablePick(int rows, int cols)
    {
        foreach (var button in _tablePickButtons)
        {
            var parts = ((string)button.Tag).Split(',');
            var hot = int.Parse(parts[0], CultureInfo.InvariantCulture) <= rows &&
                      int.Parse(parts[1], CultureInfo.InvariantCulture) <= cols;
            if (hot)
            {
                button.Background = TablePickHotBrush;
                button.BorderBrush = TablePickHotBorder;
            }
            else
            {
                ResetTablePickCell(button);
            }
        }

        TableSizeText.Text = $"{rows} × {cols}";
    }

    private void ClearTablePick()
    {
        foreach (var button in _tablePickButtons)
        {
            ResetTablePickCell(button);
        }

        TableSizeText.Text = "选择行列数";
    }

    private static void ResetTablePickCell(Button button)
    {
        button.ClearValue(Control.BackgroundProperty);
        button.ClearValue(Control.BorderBrushProperty);
    }

    private void InsertTableSize_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var parts = tag.Split(',');
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], out var rows) ||
            !int.TryParse(parts[1], out var cols))
        {
            return;
        }

        ClearTablePick();
        InsertTable(rows, cols);
    }

    // WPF 的 TableRow 没有 Height 属性，用行内段落的固定行高来实现“行高”。
    private static void SetRowHeight(TableRow row, double? height)
    {
        foreach (var cell in row.Cells)
        {
            foreach (var paragraph in cell.Blocks.OfType<Paragraph>())
            {
                if (height is { } value)
                {
                    paragraph.LineHeight = Math.Max(1, value - TableCellPadV * 2);
                    paragraph.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                }
                else
                {
                    paragraph.ClearValue(Block.LineHeightProperty);
                    paragraph.ClearValue(Block.LineStackingStrategyProperty);
                }
            }
        }
    }

    private static double? GetRowHeight(TableRow row)
    {
        foreach (var cell in row.Cells)
        {
            foreach (var paragraph in cell.Blocks.OfType<Paragraph>())
            {
                if (paragraph.LineStackingStrategy == LineStackingStrategy.BlockLineHeight &&
                    !double.IsNaN(paragraph.LineHeight))
                {
                    return paragraph.LineHeight + TableCellPadV * 2;
                }
            }
        }

        return null;
    }

    // ===== 表格边界拖拽调整列宽/行高 =====

    private void DetailBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(DetailBox);
        if (_tableDrag is { } drag)
        {
            ApplyTableDrag(drag, point);
            e.Handled = true;
            return;
        }

        DetailBox.Cursor = HitTestTableBorder(point)?.Cursor ?? Cursors.IBeam;
    }

    private void DetailBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_tableDrag is not null)
        {
            return;
        }

        var point = e.GetPosition(DetailBox);
        if (HitTestTableBorder(point) is not { } hit)
        {
            return;
        }

        CellLocation? anchor = null;
        if (CellAt(DetailBox.GetPositionFromPoint(point, true)) is { } anchorCell)
        {
            anchor = LocateCell(anchorCell);
        }

        // 行高在拖动过程中会变化，起始值必须在按下时固定，避免逐次累积
        var startSize = hit.Row is { } row && GetRowHeight(row) is { } explicitHeight
            ? explicitHeight
            : hit.Size;

        // 先把所有自动列按当前实际宽度固化，拖某一列时其他列不再跟着重新分配
        if (hit.Column is not null && anchor is { } anchorLocation)
        {
            FreezeColumns(anchorLocation.Table, anchorLocation.Row);
        }

        _tableDrag = new TableBorderDrag(hit.Table, hit.Column, hit.Row, point, startSize);
        DetailBox.Cursor = hit.Cursor;
        DetailBox.CaptureMouse();
        e.Handled = true;
    }

    private void DetailBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_tableDrag is null)
        {
            return;
        }

        _tableDrag = null;
        if (DetailBox.IsMouseCaptured)
        {
            DetailBox.ReleaseMouseCapture();
        }

        DetailBox.Cursor = HitTestTableBorder(e.GetPosition(DetailBox))?.Cursor ?? Cursors.IBeam;
        SyncDocumentWidth();
        UpdateTableBar();
        UpdateSaveState();
        e.Handled = true;
    }

    private void ApplyTableDrag(TableBorderDrag drag, Point point)
    {
        if (drag.Column is { } column)
        {
            var width = Math.Clamp(drag.StartSize + (point.X - drag.Origin.X), 20, 600);
            if (Math.Abs(width - drag.LastSize) < 0.5)
            {
                return;
            }

            drag.LastSize = width;
            column.Width = new GridLength(Math.Round(width));
            SyncDocumentWidth();
        }
        else if (drag.Row is { } row)
        {
            var height = Math.Clamp(drag.StartSize + (point.Y - drag.Origin.Y), 16, 300);
            if (Math.Abs(height - drag.LastSize) < 0.5)
            {
                return;
            }

            drag.LastSize = height;
            SetRowHeight(row, Math.Round(height));
        }
    }

    private TableBorderHit? HitTestTableBorder(Point point)
    {
        if (_loadingDetail)
        {
            return null;
        }

        var position = DetailBox.GetPositionFromPoint(point, true);
        if (CellAt(position) is not { } cell || LocateCell(cell) is not { } location)
        {
            return null;
        }

        var table = location.Table;
        var row = location.Row;
        var (rowTop, rowBottom) = RowBounds(row);
        if (double.IsNaN(rowTop) || double.IsNaN(rowBottom) || rowBottom <= rowTop)
        {
            return null;
        }

        var bestDistance = TableBorderHitSlop + 1;
        TableBorderHit? best = null;

        var cellLeft = CellLeft(row.Cells[location.CellIndex]);
        if (!double.IsNaN(cellLeft))
        {
            // 右边界：调整当前列
            var cellRight = location.CellIndex + 1 < row.Cells.Count
                ? CellLeft(row.Cells[location.CellIndex + 1])
                : LastColumnRight(ColumnAt(table, location.CellIndex), cellLeft);
            if (!double.IsNaN(cellRight) && cellRight - cellLeft >= 1)
            {
                var distance = Math.Abs(point.X - cellRight);
                if (distance < bestDistance && ColumnAt(table, location.CellIndex) is { } column)
                {
                    bestDistance = distance;
                    best = new TableBorderHit(table, column, null, cellRight - cellLeft, Cursors.SizeWE);
                }
            }

            // 左边界：调整左侧一列（第一列左边界是表格外沿，不处理）
            if (location.CellIndex > 0)
            {
                var previousLeft = CellLeft(row.Cells[location.CellIndex - 1]);
                if (!double.IsNaN(previousLeft) && cellLeft - previousLeft >= 1)
                {
                    var distance = Math.Abs(point.X - cellLeft);
                    if (distance < bestDistance && ColumnAt(table, location.CellIndex - 1) is { } column)
                    {
                        bestDistance = distance;
                        best = new TableBorderHit(table, column, null, cellLeft - previousLeft, Cursors.SizeWE);
                    }
                }
            }
        }

        // 下边界：调整当前行
        var bottomDistance = Math.Abs(point.Y - rowBottom);
        if (bottomDistance < bestDistance)
        {
            bestDistance = bottomDistance;
            best = new TableBorderHit(table, null, row, rowBottom - rowTop, Cursors.SizeNS);
        }

        // 上边界：调整上一行
        if (PreviousRow(location) is { } previousRow)
        {
            var (previousTop, previousBottom) = RowBounds(previousRow);
            if (!double.IsNaN(previousTop) && previousBottom > previousTop)
            {
                var distance = Math.Abs(point.Y - rowTop);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = new TableBorderHit(table, null, previousRow, previousBottom - previousTop, Cursors.SizeNS);
                }
            }
        }

        return bestDistance <= TableBorderHitSlop ? best : null;
    }

    private static TableCell? CellAt(TextPointer? position)
    {
        TextElement? node = position?.Paragraph;
        while (node is not null && node is not TableCell)
        {
            node = node.Parent as TextElement;
        }

        return node as TableCell;
    }

    private static double CellLeft(TableCell cell)
    {
        var rect = CellFirstRect(cell);
        return rect.IsEmpty ? double.NaN : rect.Left - TableCellPadH - 1;
    }

    private static Rect CellFirstRect(TableCell cell)
    {
        foreach (var block in cell.Blocks)
        {
            var rect = block.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (!rect.IsEmpty)
            {
                return rect;
            }
        }

        return Rect.Empty;
    }

    private static Rect CellLastRect(TableCell cell)
    {
        var last = Rect.Empty;
        foreach (var block in cell.Blocks)
        {
            var rect = block.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            if (!rect.IsEmpty)
            {
                last = rect;
            }
        }

        return last;
    }

    private static (double Top, double Bottom) RowBounds(TableRow row)
    {
        double top = double.NaN;
        double textBottom = double.NaN;
        var paragraphs = 0;
        foreach (var cell in row.Cells)
        {
            var first = CellFirstRect(cell);
            if (!first.IsEmpty)
            {
                top = double.IsNaN(top) ? first.Top : Math.Min(top, first.Top);
            }

            var last = CellLastRect(cell);
            if (!last.IsEmpty)
            {
                textBottom = double.IsNaN(textBottom) ? last.Bottom : Math.Max(textBottom, last.Bottom);
            }

            paragraphs = Math.Max(paragraphs, cell.Blocks.OfType<Paragraph>().Count());
        }

        if (double.IsNaN(top))
        {
            return (double.NaN, double.NaN);
        }

        var borderTop = top - TableCellPadV - 1;
        // 固定行高时按“行高 + 上下内边距/边框”推算行底，避免行距留白让命中区偏移
        if (GetRowHeight(row) is { } lineHeight && paragraphs <= 1)
        {
            return (borderTop, borderTop + lineHeight + 2);
        }

        return double.IsNaN(textBottom)
            ? (double.NaN, double.NaN)
            : (borderTop, textBottom + TableCellPadV + 1);
    }

    private static TableColumn? ColumnAt(Table table, int index) =>
        index >= 0 && index < table.Columns.Count ? table.Columns[index] : null;

    private static TableRow? PreviousRow(CellLocation location)
    {
        if (location.RowIndex > 0)
        {
            return location.Group.Rows[location.RowIndex - 1];
        }

        var groups = location.Table.RowGroups;
        for (var index = 1; index < groups.Count; index++)
        {
            if (ReferenceEquals(groups[index], location.Group))
            {
                var previous = groups[index - 1];
                return previous.Rows.Count > 0 ? previous.Rows[previous.Rows.Count - 1] : null;
            }
        }

        return null;
    }

    private double LastColumnRight(TableColumn? column, double cellLeft) =>
        column is { Width.IsAbsolute: true }
            ? cellLeft + column.Width.Value
            : TableRightEdge();

    private void DetailBox_SizeChanged(object sender, SizeChangedEventArgs e) => SyncDocumentWidth();

    // 表格比可视宽度大时放宽文档页宽，由 RichTextBox 的横向滚动条兜住超出的列
    private void SyncDocumentWidth()
    {
        if (_loadingDetail || DetailBox?.Document is not { } document)
        {
            return;
        }

        var padding = document.PagePadding.Left + document.PagePadding.Right;
        var widest = 0.0;
        foreach (var block in document.Blocks)
        {
            if (block is Table table && TableTotalWidth(table) is { } width)
            {
                widest = Math.Max(widest, width);
            }
        }

        var viewport = DetailBox.ActualWidth - DetailBox.Padding.Left - DetailBox.Padding.Right - VerticalScrollBarWidth();
        if (widest <= 0 || widest + padding <= viewport + 0.5)
        {
            if (!double.IsNaN(document.PageWidth))
            {
                document.PageWidth = double.NaN;
            }

            return;
        }

        var target = Math.Ceiling(widest + padding);
        if (double.IsNaN(document.PageWidth) || Math.Abs(document.PageWidth - target) > 0.5)
        {
            document.PageWidth = target;
        }
    }

    private static double? TableTotalWidth(Table table)
    {
        if (table.Columns.Count == 0)
        {
            return null;
        }

        var total = 0.0;
        foreach (var column in table.Columns)
        {
            if (!column.Width.IsAbsolute)
            {
                return null;
            }

            total += column.Width.Value;
        }

        return total;
    }

    private void FreezeColumns(Table table, TableRow row)
    {
        // 自动列会按页宽平分剩余宽度，先按当前实际宽度固化成显式宽度，拖动时边界才跟手
        if (table.Columns.Count == 0 || row.Cells.Count != table.Columns.Count)
        {
            return;
        }

        var lefts = new double[row.Cells.Count];
        for (var index = 0; index < row.Cells.Count; index++)
        {
            lefts[index] = CellLeft(row.Cells[index]);
            if (double.IsNaN(lefts[index]))
            {
                return;
            }
        }

        var right = TableRightEdge();
        if (double.IsNaN(right))
        {
            return;
        }

        for (var index = 0; index < table.Columns.Count; index++)
        {
            if (!table.Columns[index].Width.IsAuto)
            {
                continue;
            }

            var width = (index + 1 < lefts.Length ? lefts[index + 1] : right) - lefts[index];
            if (width >= 1)
            {
                table.Columns[index].Width = new GridLength(width);
            }
        }
    }

    private double TableRightEdge()
    {
        // 表格按文档页宽铺满，页宽 = 控件去掉内边距、文档页内边距和可见滚动条
        var pagePadding = DetailBox.Document.PagePadding.Right;
        return DetailBox.ActualWidth - DetailBox.Padding.Right - pagePadding - VerticalScrollBarWidth();
    }

    private double VerticalScrollBarWidth()
    {
        if (DetailBox.Template.FindName("PART_ContentHost", DetailBox) is not ScrollViewer scroller ||
            scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible)
        {
            return 0;
        }

        var bar = FindVerticalScrollBar(scroller);
        return bar?.ActualWidth > 0 ? bar.ActualWidth : SystemParameters.VerticalScrollBarWidth;
    }

    private static ScrollBar? FindVerticalScrollBar(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is ScrollBar { Orientation: Orientation.Vertical } bar)
            {
                return bar;
            }

            if (FindVerticalScrollBar(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private void InsertTable(int rows, int cols)
    {
        var table = BuildTable(rows, cols);
        var paragraph = DetailBox.CaretPosition.Paragraph;
        if (paragraph is not null && DetailBox.Document.Blocks.Contains(paragraph))
        {
            DetailBox.Document.Blocks.InsertAfter(paragraph, table);
        }
        else
        {
            DetailBox.Document.Blocks.Add(table);
        }

        var tail = new Paragraph { Margin = new Thickness(0) };
        DetailBox.Document.Blocks.InsertAfter(table, tail);

        var firstBody = table.RowGroups.Skip(1).SelectMany(group => group.Rows).FirstOrDefault();
        var firstCell = firstBody?.Cells.FirstOrDefault() ?? table.RowGroups[0].Rows[0].Cells[0];
        DetailBox.CaretPosition = CellStart(firstCell) ?? tail.ContentStart;
        TablePopup.IsOpen = false;
        DetailBox.Focus();
        UpdateSaveState();
        // 新表格尚未完成布局，等一帧再定位操作条
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateTableBar));
    }

    private static Table BuildTable(int rows, int cols)
    {
        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 6, 0, 10)
        };
        for (var col = 0; col < cols; col++)
        {
            table.Columns.Add(new TableColumn());
        }

        var headGroup = new TableRowGroup();
        table.RowGroups.Add(headGroup);
        var headRow = new TableRow();
        for (var col = 0; col < cols; col++)
        {
            headRow.Cells.Add(new TableCell(new Paragraph(new Run($"列 {col + 1}")) { Margin = new Thickness(0) })
            {
                Background = TableHeadBrush,
                BorderBrush = TableLineBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 5, 8, 5),
                FontWeight = FontWeights.SemiBold
            });
        }

        headGroup.Rows.Add(headRow);

        if (rows > 1)
        {
            var bodyGroup = new TableRowGroup();
            table.RowGroups.Add(bodyGroup);
            for (var row = 1; row < rows; row++)
            {
                var tableRow = new TableRow();
                for (var col = 0; col < cols; col++)
                {
                    tableRow.Cells.Add(NewBodyCell());
                }

                bodyGroup.Rows.Add(tableRow);
            }
        }

        return table;
    }

    private static TableCell NewBodyCell() =>
        new(new Paragraph { Margin = new Thickness(0) })
        {
            BorderBrush = TableLineBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5)
        };

    private void UpdateTableBar()
    {
        if (TableBar is null)
        {
            return;
        }

        if (_loadingDetail || CurrentCell() is not { } cell || LocateCell(cell) is not { } location)
        {
            TableBar.Visibility = Visibility.Collapsed;
            return;
        }

        var start = location.Table.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        var end = location.Table.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        if (start.IsEmpty && end.IsEmpty)
        {
            TableBar.Visibility = Visibility.Collapsed;
            return;
        }

        TableBar.Visibility = Visibility.Visible;
        TableBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = TableBar.DesiredSize;
        var maxX = Math.Max(2, DetailBox.ActualWidth - size.Width - 8);
        var x = Math.Clamp(start.IsEmpty ? 2 : start.Left, 2, maxX);
        var y = start.IsEmpty ? double.NaN : start.Top - size.Height - 4;
        if (double.IsNaN(y) || y < 2)
        {
            var tableFits = !start.IsEmpty && !end.IsEmpty &&
                            start.Top >= 0 &&
                            end.Bottom + 6 + size.Height <= DetailBox.ActualHeight;
            y = tableFits ? end.Bottom + 6 : 2;
        }

        y = Math.Clamp(y, 2, Math.Max(2, DetailBox.ActualHeight - size.Height - 4));
        TableBar.Margin = new Thickness(x, y, 0, 0);
    }

    private void TableOp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string op } ||
            CurrentCell() is not { } cell ||
            LocateCell(cell) is not { } location)
        {
            return;
        }

        switch (op)
        {
            case "rowAfter":
                AddTableRow(location);
                break;
            case "colAfter":
                AddTableColumn(location);
                break;
            case "rowDelete":
                DeleteTableRow(location);
                break;
            case "colDelete":
                DeleteTableColumn(location);
                break;
            case "tableDelete":
                RemoveBlock(location.Table);
                break;
        }

        UpdateTableBar();
        SyncDocumentWidth();
        DetailBox.Focus();
        UpdateSaveState();
    }

    private void AddTableRow(CellLocation location)
    {
        var cells = Math.Max(1, location.Row.Cells.Count);
        var row = new TableRow();
        var index = location.CellIndex;
        var isHeader = ReferenceEquals(location.Group, location.Table.RowGroups[0]);

        for (var col = 0; col < cells; col++)
        {
            var template = !isHeader && col < location.Row.Cells.Count ? location.Row.Cells[col] : null;
            row.Cells.Add(template is null ? NewBodyCell() : CloneCell(template));
        }

        if (isHeader)
        {
            // 表头下面的新行应属于表体：有表体就插到表体最前面，没有就补一个表体分组。
            var body = location.Table.RowGroups.Count > 1 ? location.Table.RowGroups[1] : null;
            if (body is null)
            {
                body = new TableRowGroup();
                location.Table.RowGroups.Add(body);
            }

            body.Rows.Insert(0, row);
        }
        else
        {
            location.Group.Rows.Insert(location.Group.Rows.IndexOf(location.Row) + 1, row);
        }

        DetailBox.CaretPosition = CellStart(row.Cells[Math.Min(index, cells - 1)]) ?? DetailBox.CaretPosition;
    }

    private void AddTableColumn(CellLocation location)
    {
        var index = Math.Min(location.CellIndex + 1, location.Table.Columns.Count);
        var column = new TableColumn();
        if (location.CellIndex < location.Table.Columns.Count &&
            location.Table.Columns[location.CellIndex].Width.IsAbsolute)
        {
            column.Width = location.Table.Columns[location.CellIndex].Width;
        }

        location.Table.Columns.Insert(index, column);
        foreach (var row in location.Table.RowGroups.SelectMany(group => group.Rows))
        {
            var insertAt = Math.Min(index, row.Cells.Count);
            var source = row.Cells.Count == 0
                ? null
                : row.Cells[Math.Clamp(insertAt - 1, 0, row.Cells.Count - 1)];
            row.Cells.Insert(insertAt, source is null ? NewBodyCell() : CloneCell(source));
        }

        var caretIndex = Math.Min(index, location.Row.Cells.Count - 1);
        DetailBox.CaretPosition = CellStart(location.Row.Cells[caretIndex]) ?? DetailBox.CaretPosition;
    }

    private static TableCell CloneCell(TableCell source) =>
        new(new Paragraph { Margin = new Thickness(0) })
        {
            Background = source.Background,
            BorderBrush = source.BorderBrush,
            BorderThickness = source.BorderThickness,
            Padding = source.Padding,
            FontWeight = source.FontWeight,
            FontSize = source.FontSize,
            Foreground = source.Foreground
        };

    private void DeleteTableRow(CellLocation location)
    {
        var index = location.Group.Rows.IndexOf(location.Row);
        location.Group.Rows.Remove(location.Row);
        if (location.Group.Rows.Count == 0)
        {
            location.Table.RowGroups.Remove(location.Group);
        }

        var nextRow = location.Table.RowGroups.SelectMany(group => group.Rows).FirstOrDefault();
        if (nextRow is null)
        {
            RemoveBlock(location.Table);
            return;
        }

        var rows = location.Table.RowGroups.SelectMany(group => group.Rows).ToList();
        var targetRow = rows[Math.Min(index, rows.Count - 1)];
        var caretCell = targetRow.Cells[Math.Min(location.CellIndex, targetRow.Cells.Count - 1)];
        DetailBox.CaretPosition = CellStart(caretCell) ?? DetailBox.CaretPosition;
    }

    private void DeleteTableColumn(CellLocation location)
    {
        foreach (var row in location.Table.RowGroups.SelectMany(group => group.Rows))
        {
            if (location.CellIndex < row.Cells.Count)
            {
                row.Cells.RemoveAt(location.CellIndex);
            }
        }

        if (location.CellIndex < location.Table.Columns.Count)
        {
            location.Table.Columns.RemoveAt(location.CellIndex);
        }

        var nextRow = location.Table.RowGroups
            .SelectMany(group => group.Rows)
            .FirstOrDefault(row => row.Cells.Count > 0);
        if (nextRow is null)
        {
            RemoveBlock(location.Table);
            return;
        }

        var caretCell = nextRow.Cells[Math.Min(location.CellIndex, nextRow.Cells.Count - 1)];
        DetailBox.CaretPosition = CellStart(caretCell) ?? DetailBox.CaretPosition;
    }

    private TableCell? CurrentCell()
    {
        TextElement? node = DetailBox.CaretPosition.Paragraph;
        while (node is not null && node is not TableCell)
        {
            node = node.Parent as TextElement;
        }

        return node as TableCell;
    }

    private CellLocation? LocateCell(TableCell cell)
    {
        foreach (var table in RichTextDocument.DescendantBlocks(DetailBox.Document.Blocks).OfType<Table>())
        {
            foreach (var group in table.RowGroups)
            {
                for (var rowIndex = 0; rowIndex < group.Rows.Count; rowIndex++)
                {
                    var row = group.Rows[rowIndex];
                    for (var cellIndex = 0; cellIndex < row.Cells.Count; cellIndex++)
                    {
                        if (ReferenceEquals(row.Cells[cellIndex], cell))
                        {
                            return new CellLocation(table, group, row, rowIndex, cellIndex);
                        }
                    }
                }
            }
        }

        return null;
    }

    private static TextPointer? CellStart(TableCell cell) =>
        (cell.Blocks.FirstBlock as Paragraph)?.ContentStart;

    private void RemoveBlock(Block block) => RemoveBlock(DetailBox.Document.Blocks, block);

    private static bool RemoveBlock(BlockCollection blocks, Block target)
    {
        if (blocks.Contains(target))
        {
            blocks.Remove(target);
            return true;
        }

        foreach (var block in blocks)
        {
            IEnumerable<BlockCollection>? collections = block switch
            {
                Section section => new[] { section.Blocks },
                List list => list.ListItems.Select(item => item.Blocks),
                Table table => table.RowGroups
                    .SelectMany(group => group.Rows)
                    .SelectMany(row => row.Cells)
                    .Select(cell => cell.Blocks),
                _ => null
            };

            if (collections is null)
            {
                continue;
            }

            foreach (var collection in collections)
            {
                if (RemoveBlock(collection, target))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static SolidColorBrush BrushFrom(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private sealed record CellLocation(Table Table, TableRowGroup Group, TableRow Row, int RowIndex, int CellIndex);

    private sealed record TableBorderHit(Table Table, TableColumn? Column, TableRow? Row, double Size, Cursor Cursor);

    private sealed class TableBorderDrag(
        Table table,
        TableColumn? column,
        TableRow? row,
        Point origin,
        double startSize)
    {
        public Table Table { get; } = table;

        public TableColumn? Column { get; } = column;

        public TableRow? Row { get; } = row;

        public Point Origin { get; } = origin;

        public double StartSize { get; } = startSize;

        public double LastSize { get; set; } = startSize;
    }

    // ===== 文件（附件） =====

    private void RefreshAttachments()
    {
        if (FileList is null)
        {
            return;
        }

        var attachments = _viewModel.GetTaskAttachments(_task.Id);
        FileList.ItemsSource = attachments;
        var count = attachments.Count;
        FileCountText.Text = count.ToString(CultureInfo.InvariantCulture);
        AttachmentBar.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count == 0)
        {
            _fileHintTimer.Stop();
            FileHintText.Text = string.Empty;
        }
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } menu })
        {
            menu.PlacementTarget = (FrameworkElement)sender;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void AddFilesMenu_Click(object sender, RoutedEventArgs e) => PickFiles();

    private void AddFolderMenu_Click(object sender, RoutedEventArgs e) => PickFolder();

    private void PickFiles()
    {
        if (!EnsureCreated())
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "添加文件",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            AddFiles(dialog.FileNames);
        }
    }

    private void PickFolder()
    {
        if (!EnsureCreated())
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "添加文件夹",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            AddFiles(dialog.FolderNames);
        }
    }

    private void AddFiles(IEnumerable<string> paths)
    {
        var added = 0;
        Exception? firstError = null;
        string? firstMessage = null;

        foreach (var path in paths)
        {
            try
            {
                _viewModel.AddTaskAttachment(_task.Id, path);
                added++;
            }
            catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException)
            {
                firstError ??= ex;
                firstMessage ??= ex.Message;
            }
            catch (Exception ex)
            {
                firstError ??= ex;
                var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                firstMessage ??= Directory.Exists(path)
                    ? $"「{name}」添加失败，请确认文件夹可以访问。"
                    : $"「{name}」添加失败，请确认文件没有被其他程序占用。";
            }
        }

        if (added > 0)
        {
            RefreshAttachments();
            RefreshLogs();
            ShowFileHint($"已添加 {added} 个附件（链接本地路径）");
        }

        if (firstError is not null)
        {
            var technical = firstError is FileNotFoundException or InvalidOperationException
                ? null
                : firstError;
            new ErrorDialog(firstMessage!, technical).ShowDialog();
        }
    }

    private void DetailBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        var data = ReadClipboardData();
        if (data is not null && TryPasteImages(data))
        {
            e.Handled = true;
        }
    }

    private void DetailBox_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (TryPasteImages(e.DataObject))
        {
            e.CancelCommand();
        }
    }

    private static IDataObject? ReadClipboardData()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return Clipboard.GetDataObject();
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                if (attempt < 2)
                {
                    System.Threading.Thread.Sleep(40);
                }
            }
        }

        return null;
    }

    private bool TryPasteImages(IDataObject data)
    {
        try
        {
            if (HasTextOrRichContent(data))
            {
                return false;
            }

            var images = new List<(BitmapSource Image, string Tooltip)>();
            if (data.GetDataPresent(DataFormats.FileDrop)
                && data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                foreach (var path in paths)
                {
                    if (File.Exists(path)
                        && TaskAttachmentViewModel.IsImage(path)
                        && TryLoadImage(path, out var bitmap))
                    {
                        images.Add((bitmap, Path.GetFileName(path)));
                    }
                }

                if (images.Count > 0)
                {
                    InsertPastedImages(images);
                    return true;
                }
            }

            if (TryReadClipboardImage(data, out var pasted))
            {
                InsertPastedImages([(pasted, "粘贴的图片")]);
                return true;
            }

            return false;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    }

    private static bool HasTextOrRichContent(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.XamlPackage))
        {
            return true;
        }

        if (data.GetDataPresent(DataFormats.UnicodeText)
            && data.GetData(DataFormats.UnicodeText) is string text
            && text.Trim().Length > 0)
        {
            return true;
        }

        return data.GetDataPresent(DataFormats.Text)
            && data.GetData(DataFormats.Text) is string ansi
            && ansi.Trim().Length > 0;
    }

    private static bool TryReadClipboardImage(IDataObject data, out BitmapSource image)
    {
        foreach (var format in new[] { "PNG", "image/png" })
        {
            if (!data.GetDataPresent(format))
            {
                continue;
            }

            try
            {
                using var stream = data.GetData(format) switch
                {
                    Stream source => source,
                    byte[] bytes => new MemoryStream(bytes),
                    _ => null
                };
                if (stream is null)
                {
                    continue;
                }

                if (stream.CanSeek)
                {
                    stream.Position = 0;
                }

                var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count > 0)
                {
                    image = PrepareImage(decoder.Frames[0]);
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or ArgumentException
                                           or System.Runtime.InteropServices.COMException)
            {
                // 部分程序会放一个空的 PNG 占位，继续尝试系统位图
            }
        }

        if (data.GetDataPresent(DataFormats.Bitmap)
            && data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
        {
            image = PrepareImage(bitmap);
            return true;
        }

        if (data.GetDataPresent(DataFormats.Bitmap) || data.GetDataPresent(DataFormats.Dib))
        {
            try
            {
                var fromClipboard = Clipboard.GetImage();
                if (fromClipboard is not null)
                {
                    image = PrepareImage(fromClipboard);
                    return true;
                }
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // 剪贴板暂时被其它程序占用，按无法读取处理
            }
        }

        image = null!;
        return false;
    }

    private static BitmapSource PrepareImage(BitmapSource image)
    {
        if (image.CanFreeze && !image.IsFrozen)
        {
            image.Freeze();
        }

        return image;
    }

    private void InsertPastedImages(IReadOnlyList<(BitmapSource Image, string Tooltip)> images)
    {
        if (images.Count == 0)
        {
            return;
        }

        if (DetailEmpty())
        {
            DetailBox.Document.Blocks.Clear();
            var empty = new Paragraph { Margin = new Thickness(0) };
            DetailBox.Document.Blocks.Add(empty);
            DetailBox.CaretPosition = empty.ContentStart;
        }
        else if (!DetailBox.Selection.IsEmpty)
        {
            DetailBox.Selection.Text = string.Empty;
        }

        var insertAt = DetailBox.CaretPosition;
        if (insertAt.Paragraph is null)
        {
            var tail = new Paragraph { Margin = new Thickness(0) };
            DetailBox.Document.Blocks.Add(tail);
            insertAt = tail.ContentStart;
        }

        InlineUIContainer? last = null;
        foreach (var (bitmap, tooltip) in images)
        {
            if (last is not null)
            {
                var lineBreak = new LineBreak(insertAt);
                insertAt = lineBreak.ContentEnd;
            }

            var image = new Image
            {
                Source = bitmap,
                MaxWidth = 520,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = tooltip
            };
            last = new InlineUIContainer(image, insertAt);
            insertAt = last.ElementEnd;
        }

        if (last is not null)
        {
            DetailBox.CaretPosition = last.ElementEnd;
        }

        UpdateDetailPlaceholder();
        UpdateWordCount();
        SyncDocumentWidth();
        UpdateSaveState();
        DetailBox.Focus();
    }

    private static bool TryLoadImage(string path, out BitmapSource bitmap)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            bitmap = image;
            return true;
        }
        catch (Exception)
        {
            bitmap = null!;
            return false;
        }
    }

    private void ShowFileHint(string text)
    {
        FileHintText.Text = text;
        _fileHintTimer.Stop();
        _fileHintTimer.Start();
    }

    private void DetailBox_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Effects = DragDropEffects.Copy;
        FileDropOverlay.Visibility = Visibility.Visible;
        e.Handled = true;
    }

    private void DetailBox_PreviewDragLeave(object sender, DragEventArgs e) =>
        FileDropOverlay.Visibility = Visibility.Collapsed;

    private void DetailBox_PreviewDrop(object sender, DragEventArgs e)
    {
        FileDropOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            AddFiles(files);
        }

        e.Handled = true;
    }

    private static TaskAttachmentViewModel? AttachmentOf(object sender) =>
        (sender as FrameworkElement)?.DataContext as TaskAttachmentViewModel;

    private void FileRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || sender is not FrameworkElement element)
        {
            return;
        }

        OpenAttachment(element.DataContext as TaskAttachmentViewModel);
        e.Handled = true;
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e) => OpenAttachment(AttachmentOf(sender));

    private void OpenAttachment(TaskAttachmentViewModel? attachment)
    {
        if (attachment is null)
        {
            return;
        }

        if (!attachment.Exists)
        {
            var kind = attachment.IsFolder ? "文件夹" : "文件";
            new ErrorDialog(
                $"「{attachment.FileName}」这个{kind}已不在原位置，可能被移动、重命名或删除。\n\n" +
                "链接方式下不会保留副本，请移除这条记录后重新添加。").ShowDialog();
            return;
        }

        if (TaskAttachmentViewModel.IsImage(attachment.FileName)
            && TryLoadImage(attachment.FullPath, out var image))
        {
            // 图片用浮标内置预览打开：本机默认看图程序（商店应用）可能启动不了，
            // 内置预览不依赖系统关联，任何机器都能直接看到图片。
            var preview = new ImagePreviewWindow(attachment.FullPath, image) { Owner = this };
            preview.Show();
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(attachment.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            CrashLogger.Write(ex);
            new ErrorDialog(
                attachment.IsFolder ? "打开文件夹失败，请检查该路径是否仍然可以访问。" : "打开文件失败，请检查系统里有没有能打开这种文件的程序。",
                ex).ShowDialog();
        }
    }

    private async void RevealFile_Click(object sender, RoutedEventArgs e)
    {
        if (AttachmentOf(sender) is not { } attachment)
        {
            return;
        }

        if (!attachment.Exists)
        {
            var kind = attachment.IsFolder ? "文件夹" : "文件";
            new ErrorDialog(
                $"「{attachment.FileName}」这个{kind}已不在原位置，可能被移动、重命名或删除。\n\n" +
                "请移除这条记录后重新添加。").ShowDialog();
            return;
        }

        try
        {
            await ExplorerReveal.RevealAsync(attachment.FullPath);
        }
        catch (Exception ex)
        {
            new ErrorDialog("打开文件夹失败，请稍后再试。", ex).ShowDialog();
        }
    }

    private void RemoveFile_Click(object sender, RoutedEventArgs e)
    {
        if (AttachmentOf(sender) is not { } attachment)
        {
            return;
        }

        var confirmed = ConfirmDialog.Ask(
            this,
            "移除文件链接",
            $"从任务中移除「{attachment.FileName}」？\n\n只移除链接，不会删除原{(attachment.IsFolder ? "文件夹" : "文件")}。",
            "移除");
        if (!confirmed)
        {
            return;
        }

        _viewModel.RemoveTaskAttachment(attachment);
        RefreshAttachments();
        RefreshLogs();
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Save()
    {
        if (ValidateForm() is { } error)
        {
            ShowError(error.Message, error.Target);
            error.Target.Focus();
            return;
        }

        CommitSilently();
        Close();
    }

    private bool CommitSilently()
    {
        // 新建任务：主题为空时不落库，直接关闭等于放弃
        if (_createMode && _createdTask is null)
        {
            if (TitleBox.Text.Trim().Length == 0)
            {
                return false;
            }

            if (ValidateForm() is { } invalid)
            {
                ShowError(invalid.Message, invalid.Target);
                return false;
            }

            var created = _viewModel.CreateTask(BuildEdit());
            if (created is null)
            {
                ShowError("任务创建失败，请重试", TitleBox);
                return false;
            }

            _createdTask = created;
            _task = created;
            SyncProgressUi();
            RefreshSubtasksUi();
            _snapshot = FormState();
            Title = created.Title;
            BreadcrumbTail.Text = "任务详情";
            SaveHint.Text = SavedHintDefault;
            DeleteButton.Visibility = Visibility.Visible;
            TitlePlaceholder.Visibility = Visibility.Collapsed;
            CreatedText.Text = $"创建于 {created.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
            RefreshLogs();
            RefreshAttachments();
            Created?.Invoke(created);
            ShowSavedHint();
            return true;
        }

        if (FormState() == _snapshot)
        {
            return false;
        }

        var edit = BuildEdit();
        _snapshot = FormState();
        Saved?.Invoke(edit);
        RefreshLogs();
        RefreshTaskFromViewModel();
        ShowSavedHint();
        return true;
    }

    private TaskEdit BuildEdit()
    {
        var stage = CurrentStage();
        var note = SaveDetail();
        var changeNote = ChangeNoteBox.Text.Trim();
        return new TaskEdit(
            TitleBox.Text.Trim(),
            stage?.IsDone == true ? 100 : Math.Round(ProgressSlider.Value),
            note.Length == 0 ? null : note,
            _priority,
            (long)LaneBox.SelectedValue!,
            _stageId,
            ToStartOfDay(StartField.Date),
            ToEndOfDay(EndField.Date),
            _ownerId,
            _memberIds,
            changeNote.Length == 0 ? null : changeNote,
            _tags.Select(tag => tag.Text).ToList(),
            _cardColor);
    }

    private void BuildCardColorSwatches()
    {
        CardColorPanel.Children.Clear();
        var ghost = TryFindResource("GhostButton") as Style;
        foreach (var (hex, label) in CardColorOptions)
        {
            var selected = string.IsNullOrEmpty(hex)
                ? string.IsNullOrEmpty(_cardColor)
                : string.Equals(_cardColor, hex, StringComparison.OrdinalIgnoreCase);
            AddCardColorSwatch(ghost, hex, label, selected);
        }

        // 自定义色不在预设里时补一个选中色块，让当前选择有落点
        if (!string.IsNullOrEmpty(_cardColor) &&
            !CardColorOptions.Any(option => string.Equals(option.Hex, _cardColor, StringComparison.OrdinalIgnoreCase)) &&
            ThemeColor.TryParseHex(_cardColor, out var custom))
        {
            var hex = ThemeColor.Normalize(custom);
            AddCardColorSwatch(ghost, hex, $"自定义颜色 {hex}", true);
        }

        AddCustomColorSwatch(ghost);
    }

    private void AddCardColorSwatch(Style? ghost, string hex, string label, bool selected)
    {
        var swatch = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(8),
            Background = BrushFrom(string.IsNullOrEmpty(hex) ? "#FFFFFFFF" : hex),
            BorderBrush = BrushFrom(selected ? "#FF3B7BEA" : "#331B2430"),
            BorderThickness = new Thickness(selected ? 2 : 1)
        };
        var button = new Button
        {
            Style = ghost,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 3, 3),
            Focusable = false,
            ToolTip = label,
            Tag = hex,
            Content = swatch
        };
        button.Click += CardColor_Click;
        CardColorPanel.Children.Add(button);
    }

    private void AddCustomColorSwatch(Style? ghost)
    {
        var rainbow = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5)
        };
        var stops = new[]
        {
            ("#FF5D6C", 0.0), ("#F5A524", 0.17), ("#F7C948", 0.33), ("#33D69F", 0.5),
            ("#38BDF8", 0.67), ("#4C8DFF", 0.83), ("#B07CFF", 1.0)
        };
        foreach (var (hex, offset) in stops)
        {
            rainbow.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(hex), offset));
        }

        var ring = new Border
        {
            Width = 17,
            Height = 17,
            CornerRadius = new CornerRadius(8.5),
            Background = rainbow,
            Child = new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var button = new Button
        {
            Style = ghost,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 3, 3),
            Focusable = false,
            ToolTip = "自定义颜色…",
            Content = ring
        };
        button.Click += CustomColor_Click;
        CardColorPanel.Children.Add(button);
    }

    private void CustomColor_Click(object sender, RoutedEventArgs e)
    {
        var picker = new ColorPickerWindow(_cardColor, new ColorPickerOptions
        {
            Title = "自定义卡片颜色",
            PreviewTitle = "卡片颜色预览",
            PreviewSubtitle = "铺同色浅底 + 同色描边"
        }) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedColor is not { } hex)
        {
            return;
        }

        _cardColor = hex;
        BuildCardColorSwatches();
        ApplyCardColorTheme();
        UpdateSaveState();
    }

    private void CardColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string hex })
        {
            return;
        }

        _cardColor = string.IsNullOrEmpty(hex) ? null : hex.ToUpperInvariant();
        BuildCardColorSwatches();
        ApplyCardColorTheme();
        UpdateSaveState();
    }

    // 详情窗口沿用卡片颜色：外壳浅色底 + 同色描边
    private void ApplyCardColorTheme()
    {
        if (string.IsNullOrWhiteSpace(_cardColor))
        {
            Shell.Background = (Brush)FindResource("SurfaceBrush");
            Shell.BorderBrush = (Brush)FindResource("BorderSoftBrush");
            return;
        }

        // 窗口是 AllowsTransparency，必须用不透明预混色，否则会透出桌面
        var surface = (FindResource("SurfaceBrush") as SolidColorBrush)?.Color ?? Colors.White;
        Shell.Background = UiPalette.TintOn(_cardColor, 0x1F, surface);
        Shell.BorderBrush = UiPalette.TintOn(_cardColor, 0x66, surface);
    }

    private void ShowSavedHint()
    {
        SaveHint.Text = $"已自动保存 {DateTime.Now:HH:mm}";
        SaveHint.Foreground = (Brush)FindResource("SuccessBrush");
        _savedTimer.Stop();
        _savedTimer.Start();
    }

    private void ResetSavedHint()
    {
        _savedTimer.Stop();
        SaveHint.Text = SavedHintDefault;
        SaveHint.Foreground = (Brush)FindResource("HintTextBrush");
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_ready || Deleted || FormState() == _snapshot || ValidateForm() is not null)
        {
            return;
        }

        CommitSilently();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        SaveWindowBounds();

        if (!_ready || Deleted)
        {
            return;
        }

        // 新建任务：填了内容却忘了主题。关闭前提醒一次，确认放弃则不落库直接关闭。
        if (_createMode && _createdTask is null &&
            TitleBox.Text.Trim().Length == 0 && FormState() != _snapshot)
        {
            if (!ConfirmDiscardUntitledDraft())
            {
                e.Cancel = true;
            }

            return;
        }

        if (FormState() == _snapshot)
        {
            return;
        }

        if (ValidateForm() is { } error)
        {
            ShowError($"{error.Message}，关闭已阻止——请先修正", error.Target);
            error.Target.Focus();
            e.Cancel = true;
            return;
        }

        CommitSilently();
    }

    private bool ConfirmDiscardUntitledDraft()
    {
        var discard = ConfirmDialog.Ask(
            this,
            "任务主题还没填",
            "这次填写的内容还没有主题，关闭后不会保存，也不会生成任务。\n\n" +
            "填上任务主题才会自动保存。仍要关闭吗？",
            "不保存，关闭",
            danger: true,
            cancelText: "返回填写");
        if (discard)
        {
            return true;
        }

        ShowError("请先填写任务主题，填好后会自动保存", TitleBox);
        TitleBox.Focus();
        return false;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var detail = _task.HasSubtasks
            ? "任务描述、子任务、附件链接与进展记录会一并删除，且无法恢复。"
            : "任务描述、附件链接与进展记录会一并删除，且无法恢复。";
        var confirmed = ConfirmDialog.Ask(
            this,
            "删除任务",
            $"删除「{TitleBox.Text.Trim()}」？\n\n{detail}",
            "删除任务",
            danger: true);
        if (!confirmed)
        {
            return;
        }

        Deleted = true;
        Close();
    }

    private void OpenProgress_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCreated())
        {
            return;
        }

        ProgressRequested?.Invoke(_task.Id);
    }

    /// <summary>新建模式下，进展 / 附件等操作前先把任务落库；主题为空则提示先填主题。</summary>
    private bool EnsureCreated()
    {
        if (!_createMode || _createdTask is not null)
        {
            return true;
        }

        if (TitleBox.Text.Trim().Length == 0)
        {
            ShowError("请先填写任务主题", TitleBox);
            TitleBox.Focus();
            return false;
        }

        return CommitSilently();
    }

    private void TagInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter || e.Key == Key.OemComma)
        {
            AddTag();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Back && TagInput.Text.Length == 0 && _tags.Count > 0)
        {
            _tags.RemoveAt(_tags.Count - 1);
            UpdateSaveState();
            e.Handled = true;
        }
    }

    private void AddTag()
    {
        var parts = TaskTags.Normalize([TagInput.Text]);
        if (parts.Count == 0)
        {
            TagInput.Clear();
            return;
        }

        var added = false;
        foreach (var text in parts)
        {
            if (_tags.Count >= TaskTags.MaxCount)
            {
                ShowError($"标签最多 {TaskTags.MaxCount} 个", TagInput);
                break;
            }

            if (_tags.Any(tag => string.Equals(tag.Text, text, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _tags.Add(new TagChipViewModel(text));
            added = true;
        }

        TagInput.Clear();
        if (added)
        {
            UpdateSaveState();
        }
    }

    private void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string text })
        {
            return;
        }

        var chip = _tags.FirstOrDefault(tag => tag.Text == text);
        if (chip is null)
        {
            return;
        }

        _tags.Remove(chip);
        UpdateSaveState();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }

        if (_normalBounds is null && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void ToggleMaximize()
    {
        if (_normalBounds is null)
        {
            _normalBounds = new Rect(Left, Top, Width, Height);
            var work = SystemParameters.WorkArea;
            Left = work.Left;
            Top = work.Top;
            Width = work.Width;
            Height = work.Height;
            return;
        }

        RestoreFromMaximized();
    }

    private void RestoreFromMaximized()
    {
        if (_normalBounds is not { } bounds)
        {
            return;
        }

        _normalBounds = null;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_subtaskRenameBox is not null && ReferenceEquals(Keyboard.FocusedElement, _subtaskRenameBox))
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                CommitSubtaskRename();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelSubtaskRename();
            }

            return;
        }

        if (StartField.IsPopupOpen || EndField.IsPopupOpen)
        {
            if (e.Key == Key.Escape)
            {
                StartField.ClosePopup();
                EndField.ClosePopup();
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter)
        {
            return;
        }

        if (Keyboard.FocusedElement is TextBox box && (box.AcceptsReturn || box == TagInput || box == SubtaskInput))
        {
            return;
        }

        if (Keyboard.FocusedElement is RichTextBox)
        {
            return;
        }

        if (Keyboard.FocusedElement is ComboBox)
        {
            return;
        }

        Save();
        e.Handled = true;
    }

    // ===== 人物卡 =====

    private PersonViewModel? FindPerson(string? id) =>
        id is null ? null : _viewModel.Persons.FirstOrDefault(p => p.Id == id);

    // 圆形头像：有图片用图片，否则用首字圆底；负责人/参与人共用
    private FrameworkElement BuildPersonAvatar(PersonViewModel? person, bool placeholder = false)
    {
        var border = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = placeholder || person is null
                ? (Brush)FindResource("SurfaceAltBrush")
                : person.AvatarBackground,
            BorderBrush = placeholder || person is null
                ? (Brush)FindResource("BorderSoftBrush")
                : null,
            BorderThickness = new Thickness(placeholder || person is null ? 1 : 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        if (person?.HasAvatar == true)
        {
            return border;
        }

        border.Child = new TextBlock
        {
            Text = person?.Initial ?? "?",
            FontSize = 9,
            FontWeight = FontWeights.SemiBold,
            Foreground = placeholder || person is null
                ? (Brush)FindResource("MutedBrush")
                : Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        return border;
    }

    private void UpdateOwnerChip()
    {
        var person = FindPerson(_ownerId);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(BuildPersonAvatar(person, placeholder: person is null));
        panel.Children.Add(new TextBlock
        {
            Text = person?.Name ?? "未指派",
            FontSize = 11.5,
            Margin = new Thickness(7, 0, 0, 0),
            Foreground = person is null
                ? (Brush)FindResource("HintTextBrush")
                : (Brush)FindResource("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        OwnerChip.Content = panel;
        OwnerClear.Visibility = person is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateMemberChips()
    {
        MemberChips.Children.Clear();
        foreach (var id in _memberIds)
        {
            var person = FindPerson(id);
            if (person is null)
            {
                continue;
            }

            var remove = new Button
            {
                Content = "×",
                Style = (Style)FindResource("GhostButton"),
                FontSize = 10,
                Width = 14,
                Height = 14,
                Padding = new Thickness(0),
                Margin = new Thickness(4, 0, 0, 0),
                Tag = person.Id,
                ToolTip = "移除参与人"
            };
            remove.Click += MemberChipRemove_Click;

            var chip = new Border
            {
                Background = (Brush)FindResource("SurfaceBrush"),
                BorderBrush = (Brush)FindResource("BorderSoftBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 4, 6, 4),
                Margin = new Thickness(0, 0, 6, 4),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        BuildPersonAvatar(person),
                        new TextBlock
                        {
                            Text = person.Name,
                            FontSize = 11,
                            Margin = new Thickness(6, 0, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        remove
                    }
                }
            };
            MemberChips.Children.Add(chip);
        }

        var add = new Button
        {
            Content = "＋ 添加参与人",
            Style = (Style)FindResource("GhostButton"),
            FontSize = 11,
            Padding = new Thickness(9, 4, 9, 4),
            Cursor = Cursors.Hand
        };
        add.Click += MemberAdd_Click;
        MemberChips.Children.Add(add);
    }

    private void OwnerChip_Click(object sender, RoutedEventArgs e) =>
        OpenPersonPicker(ownerMode: true, (FrameworkElement)sender);

    private void OwnerClear_Click(object sender, RoutedEventArgs e)
    {
        _ownerId = null;
        UpdateOwnerChip();
        UpdateSaveState();
    }

    private void MemberAdd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement anchor)
        {
            OpenPersonPicker(ownerMode: false, anchor);
        }
    }

    private void MemberChipRemove_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            _memberIds.Remove(id);
            UpdateMemberChips();
            UpdateSaveState();
        }
    }

    private void OpenPersonPicker(bool ownerMode, FrameworkElement anchor)
    {
        _pickerMembersMode = !ownerMode;
        PersonPickSearch.Text = "";
        PersonPickSearch.Visibility = _viewModel.Persons.Count > 8 ? Visibility.Visible : Visibility.Collapsed;
        PersonPickDone.Visibility = ownerMode ? Visibility.Collapsed : Visibility.Visible;
        RebuildPersonPicker();
        PersonPicker.PlacementTarget = anchor;
        PersonPicker.Placement = PlacementMode.Bottom;
        PersonPicker.IsOpen = true;
    }

    private void RebuildPersonPicker()
    {
        PersonPickList.Children.Clear();
        var search = PersonPickSearch.Text.Trim();
        var matched = _viewModel.Persons
            .Where(p => search.Length == 0
                        || p.SearchHaystack.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            .ToList();

        if (matched.Count == 0)
        {
            PersonPickList.Children.Add(new TextBlock
            {
                Text = _viewModel.Persons.Count == 0 ? "还没有人物卡，先建一张" : "没有匹配的人物卡",
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 14)
            });
            return;
        }

        foreach (var person in matched)
        {
            var selected = _pickerMembersMode && _memberIds.Contains(person.Id);
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(BuildPersonAvatar(person));
            panel.Children.Add(new TextBlock
            {
                Text = person.Name,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (person.HasProfileText)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = person.ProfileText,
                    FontSize = 9.5,
                    Foreground = (Brush)FindResource("FaintTextBrush"),
                    Margin = new Thickness(7, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 110
                });
            }

            if (selected)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "✓",
                    FontSize = 11,
                    Foreground = (Brush)FindResource("AccentTextBrush"),
                    Margin = new Thickness(0, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
            }

            var row = new Button
            {
                Content = panel,
                Style = (Style)FindResource("PickRow"),
                Tag = person.Id
            };
            row.Click += PersonPickRow_Click;
            PersonPickList.Children.Add(row);
        }
    }

    private void PersonPickRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id })
        {
            return;
        }

        if (!_pickerMembersMode)
        {
            _ownerId = id;
            UpdateOwnerChip();
            UpdateSaveState();
            PersonPicker.IsOpen = false;
            return;
        }

        if (!_memberIds.Remove(id))
        {
            _memberIds.Add(id);
        }

        UpdateMemberChips();
        UpdateSaveState();
        RebuildPersonPicker();
    }

    private void PersonPickSearch_TextChanged(object sender, TextChangedEventArgs e) =>
        RebuildPersonPicker();

    private void PersonPickCreate_Click(object sender, RoutedEventArgs e)
    {
        PersonPicker.IsOpen = false;
        var editor = new PersonEditorWindow(_viewModel, null) { Owner = this };
        editor.ShowDialog();
        if (editor.CreatedPerson is not { } created)
        {
            return;
        }

        if (_pickerMembersMode)
        {
            if (!_memberIds.Contains(created.Id))
            {
                _memberIds.Add(created.Id);
            }

            UpdateMemberChips();
        }
        else
        {
            _ownerId = created.Id;
            UpdateOwnerChip();
        }

        UpdateSaveState();
    }

    private void PersonPickDone_Click(object sender, RoutedEventArgs e) =>
        PersonPicker.IsOpen = false;

    private static DateTimeOffset? ToStartOfDay(DateTime? date)
    {
        if (date is null)
        {
            return null;
        }

        var local = DateTime.SpecifyKind(date.Value.Date, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private static DateTimeOffset? ToEndOfDay(DateTime? date)
    {
        if (date is null)
        {
            return null;
        }

        var local = date.Value.Date.AddHours(23).AddMinutes(59);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private void ShowError(string message, UIElement? target = null) =>
        UiHint.ShowError((target as FrameworkElement) ?? TitleBox, message);

    private sealed record LocationOption(long Id, string Name);
}