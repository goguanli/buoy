using System;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Buoy.App.Controls;
using Buoy.App.Platform;
using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Windows;

public partial class StickyNoteWindow : Window
{
    private const int ResizeBorder = 7;

    private readonly BoardViewModel _viewModel;
    private readonly string _taskId;
    private readonly DispatcherTimer _autoReturnTimer = new() { Interval = TimeSpan.FromMilliseconds(1600) };
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(1.6) };
    private bool _allowClose;
    private bool _dragging;
    private bool _loadingDetail;
    private bool _detailDirty;
    private string _savedDetailSignature = "";
    private Point _dragPoint;
    private HwndSource? _source;

    public StickyNoteWindow(BoardViewModel viewModel, string taskId, StickyNoteState state)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _taskId = taskId;

        Left = state.Left;
        Top = state.Top;
        Width = state.Width;
        Height = state.Height;

        Refresh();
        _viewModel.TasksReloaded += OnTasksReloaded;

        _autoReturnTimer.Tick += (_, _) =>
        {
            _autoReturnTimer.Stop();
            ReturnRequested?.Invoke(this, EventArgs.Empty);
        };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            StatusText.Visibility = Visibility.Collapsed;
        };
    }

    public event EventHandler? ReturnRequested;

    public event EventHandler? LayoutChanged;

    public event Action<string>? OpenTaskRequested;

    public string TaskId => _taskId;

    public StickyNoteState State => new()
    {
        Id = _taskId,
        Left = Left,
        Top = Top,
        Width = Width,
        // 记进展面板是临时展开的，持久化时按收起后的高度保存，重启不会留一块空白。
        Height = LogPanel.Visibility == Visibility.Visible
            ? Math.Max(Height - 44, MinHeight)
            : Height
    };

    public void AllowClose() => _allowClose = true;

    /// <summary>刚贴到桌面时轻微淡入，避免便签生硬地瞬间出现。</summary>
    public void PlayEntrance()
    {
        if (Content is not FrameworkElement root)
        {
            return;
        }

        root.BeginAnimation(OpacityProperty, null);
        root.Opacity = 1;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        root.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop
            });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyToolWindow();
        var handle = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WndProc);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.TasksReloaded -= OnTasksReloaded;
        _autoReturnTimer.Stop();
        _statusTimer.Stop();
        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WmNchittest)
        {
            var hit = HitTestResize(lParam);
            if (hit != 0)
            {
                handled = true;
                return new IntPtr(hit);
            }
        }
        else if (msg == NativeMethods.WmExitSizeMove)
        {
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }

    /// <summary>窗口边框 7 像素内交给系统缩放，便签四边和四角都能拖动改大小。</summary>
    private int HitTestResize(IntPtr lParam)
    {
        var packed = lParam.ToInt32();
        var screen = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
        var point = PointFromScreen(screen);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return 0;
        }

        var left = point.X <= ResizeBorder;
        var right = point.X >= width - ResizeBorder;
        var top = point.Y <= ResizeBorder;
        var bottom = point.Y >= height - ResizeBorder;

        if (top && left) return NativeMethods.HtTopLeft;
        if (top && right) return NativeMethods.HtTopRight;
        if (bottom && left) return NativeMethods.HtBottomLeft;
        if (bottom && right) return NativeMethods.HtBottomRight;
        if (left) return NativeMethods.HtLeft;
        if (right) return NativeMethods.HtRight;
        if (top) return NativeMethods.HtTop;
        if (bottom) return NativeMethods.HtBottom;
        return 0;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2)
        {
            return;
        }

        if (IsInteractiveElement(e.OriginalSource as DependencyObject))
        {
            return;
        }

        e.Handled = true;
        OpenDetailFromSticky();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        SaveDetail();
        base.OnDeactivated(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            return;
        }

        SaveDetail();
        base.OnClosing(e);
    }

    private void OnTasksReloaded(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        var task = _viewModel.FindTask(_taskId);
        if (task is null)
        {
            return;
        }

        var editingDetail = DetailBox.IsKeyboardFocusWithin;
        var sticky = new StickyTaskViewModel(task);
        DataContext = sticky;
        if (!editingDetail && !_detailDirty)
        {
            LoadDetail(sticky.Note);
        }

        ProgressButton.Visibility = sticky.CanComplete ? Visibility.Visible : Visibility.Collapsed;
        CompleteButton.Visibility = sticky.CanComplete ? Visibility.Visible : Visibility.Collapsed;
        if (sticky.IsDone)
        {
            CollapseLog();
            if (Height < 272)
            {
                FitInWorkArea(272);
            }
        }
    }

    private void LoadDetail(string? content)
    {
        // TextRange.Load 会边加载边触发 TextChanged，期间不能把中间态当成用户修改。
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
            if (content.StartsWith(RichTextDocument.XamlPrefix, StringComparison.Ordinal))
            {
                try
                {
                    using var stream = new MemoryStream(Convert.FromBase64String(content[RichTextDocument.XamlPrefix.Length..]));
                    range.Load(stream, DataFormats.XamlPackage);
                }
                catch (Exception ex)
                {
                    CrashLogger.Write(ex);
                    DetailBox.Document.Blocks.Clear();
                    DetailBox.Document.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
                }

                return;
            }

            if (content.StartsWith("{\\rtf", StringComparison.Ordinal))
            {
                try
                {
                    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
                    range.Load(stream, DataFormats.Rtf);
                }
                catch
                {
                    DetailBox.Document.Blocks.Clear();
                    DetailBox.Document.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
                }

                return;
            }

            foreach (var line in content.Replace("\r\n", "\n").Split('\n'))
            {
                DetailBox.Document.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0, 0, 0, 2) });
            }
        }
        finally
        {
            _loadingDetail = false;
            _detailDirty = false;
            _savedDetailSignature = RichTextDocument.Signature(DetailBox.Document);
            UpdateDetailPlaceholder();
        }
    }

    private void SaveDetail()
    {
        if (_loadingDetail || !_detailDirty)
        {
            return;
        }

        _detailDirty = false;
        var signature = RichTextDocument.Signature(DetailBox.Document);
        if (signature == _savedDetailSignature)
        {
            return;
        }

        string? note = null;
        if (!RichTextDocument.IsEmpty(DetailBox.Document))
        {
            var range = new TextRange(DetailBox.Document.ContentStart, DetailBox.Document.ContentEnd);
            using var stream = new MemoryStream();
            range.Save(stream, DataFormats.XamlPackage);
            note = RichTextDocument.XamlPrefix + Convert.ToBase64String(stream.ToArray());
        }

        try
        {
            _viewModel.UpdateTaskNote(_taskId, note);
            _savedDetailSignature = signature;
        }
        catch (Exception ex)
        {
            CrashLogger.Write(ex);
            _detailDirty = true;
        }
    }

    private void UpdateDetailPlaceholder() =>
        DetailPlaceholder.Visibility = RichTextDocument.IsEmpty(DetailBox.Document)
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void DetailBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingDetail)
        {
            return;
        }

        _detailDirty = true;
        UpdateDetailPlaceholder();
    }

    private void DetailBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => SaveDetail();

    /// <summary>工具窗样式：不占任务栏和 Alt+Tab；打开时由 ShowActivated=False 保证不抢焦点。</summary>
    private void ApplyToolWindow()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, style | NativeMethods.WsExToolWindow);
    }

    private void Head_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || IsInsideButton(e.OriginalSource as DependencyObject))
        {
            return;
        }

        _dragging = true;
        _dragPoint = e.GetPosition(this);
        Head.CaptureMouse();
        e.Handled = true;
    }

    private void Head_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var current = e.GetPosition(this);
        var dx = current.X - _dragPoint.X;
        var dy = current.Y - _dragPoint.Y;
        if (Math.Abs(dx) < 0.1 && Math.Abs(dy) < 0.1)
        {
            return;
        }

        Left += dx;
        Top += dy;
    }

    private void Head_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        EndDrag();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Head_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        EndDrag();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EndDrag()
    {
        _dragging = false;
        if (Head.IsMouseCaptured)
        {
            Head.ReleaseMouseCapture();
        }
    }

    private void Progress_Click(object sender, RoutedEventArgs e)
    {
        if (LogPanel.Visibility == Visibility.Visible)
        {
            CollapseLog();
            return;
        }

        ShowLog();
    }

    private void ShowLog()
    {
        if (LogPanel.Visibility == Visibility.Visible)
        {
            return;
        }

        LogPanel.Visibility = Visibility.Visible;
        FitInWorkArea(Math.Min(Height + 44, 460));
        ActivateInput();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>加高时如果会压到任务栏/屏幕底，就把便签整体上移，保证底部按钮可见。</summary>
    private void FitInWorkArea(double targetHeight)
    {
        var work = SystemParameters.WorkArea;
        if (Top + targetHeight > work.Bottom - 6)
        {
            Top = Math.Max(work.Top + 6, work.Bottom - targetHeight - 6);
        }

        Height = targetHeight;
    }

    private void CollapseLog()
    {
        if (LogPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        LogPanel.Visibility = Visibility.Collapsed;
        LogBox.Clear();
        Height = Math.Max(Height - 44, MinHeight);
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ActivateInput()
    {
        if (!IsActive)
        {
            Activate();
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            LogBox.Focus();
            Keyboard.Focus(LogBox);
            LogBox.CaretIndex = LogBox.Text.Length;
        }));
    }

    private void LogBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SubmitLog();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            CollapseLog();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void LogBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LogBox.Text))
        {
            CollapseLog();
        }
    }

    private void SubmitLog()
    {
        var text = LogBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        _viewModel.AddTaskLog(_taskId, text, TaskLogKind.Comment);
        _viewModel.Reload();
        LogBox.Clear();
        StatusText.Text = "已记录进展";
        StatusText.Visibility = Visibility.Visible;
        _statusTimer.Stop();
        _statusTimer.Start();
        LogBox.Focus();
    }

    private void Complete_Click(object sender, RoutedEventArgs e)
    {
        SaveDetail();
        _viewModel.CompleteTask(_taskId);
        StatusText.Text = "已完成，便签即将收回";
        StatusText.Visibility = Visibility.Visible;
        _autoReturnTimer.Stop();
        _autoReturnTimer.Start();
    }

    private void Details_Click(object sender, RoutedEventArgs e) => OpenDetailFromSticky();

    private void OpenDetailFromSticky()
    {
        SaveDetail();
        OpenTaskRequested?.Invoke(_taskId);
    }

    private void ProgressBar_Committed(object sender, RoutedEventArgs e)
    {
        if (sender is not CardProgressBar bar || DataContext is not StickyTaskViewModel sticky || !sticky.CanScrub)
        {
            return;
        }

        var value = bar.Value;
        if (Math.Abs(value - sticky.Progress) < 0.0001)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => _viewModel.SetProgress(_taskId, value)));
    }

    private void Return_Click(object sender, RoutedEventArgs e)
    {
        SaveDetail();
        ReturnRequested?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button)
            {
                return true;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private static bool IsInteractiveElement(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button or CardProgressBar or RichTextBox or TextBox)
            {
                return true;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }
}
