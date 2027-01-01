using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Buoy.App.Controls;
using Buoy.App.Platform;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.App.Windows;

public partial class MainWindow : Window
{
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int maxCount);

    private const uint GaRoot = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private readonly BoardViewModel _viewModel;
    private readonly Dictionary<string, TaskEditorWindow> _openEditors = [];
    private readonly Dictionary<string, TaskProgressWindow> _openProgressWindows = [];
    private bool _allowClose;
    private Point _dragStart;
    private TaskCardViewModel? _dragCandidate;
    private UIElement? _dragSource;
    private Point _dragGrabOffset;
    private DragGhostAdorner? _dragGhost;
    private AdornerLayer? _dragLayer;
    private UIElement? _dragHost;
    private DesktopDropHintWindow? _desktopHint;
    private bool _desktopHintVisible;
    private bool _dragAllowsDesktopDrop;
    private string? _settleTaskId;
    private Point _stageDragStart;
    private StageHeaderViewModel? _stageDragCandidate;
    private FrameworkElement? _stageDragSource;
    private readonly List<StageHeaderSlot> _stageSlots = [];
    private int _stageDragIndex = -1;
    private int _stagePreviewSlot = -1;
    private enum StagePopoverKind
    {
        None,
        Color,
        Menu,
        Add,
        Help
    }

    private StagePopoverKind _stagePopoverKind;
    private long _stagePopoverStageId;
    private long _renamingStageId;
    private string _addStageColor = BoardViewModel.StagePalette[0];
    private Border? _stageCaret;
    private Border? _stageCaretHalo;
    private Border? _stageDropChip;
    private Rect? _normalBounds;
    private const int BoardHotKeyId = 0xB0A7;
    private const string HotKeySettingKey = "board.hotkey";
    private const int ShotHotKeyId = 0xB0A8;
    private const string ShotHotKeySettingKey = "shot.hotkey";
    private const string ShotPluginId = "shot";
    private const string UpdateSkippedVersionKey = "update.skipped-version";
    private HwndSource? _hotKeySource;
    private bool _hotKeyRegistered;
    private bool _capturingHotKey;
    private string _hotKeyText = HotKeyGesture.Default.ToString();
    private string _hotKeyBeforeCapture = HotKeyGesture.Default.ToString();
    private bool _shotHotKeyRegistered;
    private bool _capturingShotHotKey;
    private ShotTrigger _shotTrigger = ShotTrigger.Default;
    private ShotTrigger _shotTriggerBeforeCapture = ShotTrigger.Default;
    private GlobalMouseHook? _shotMouseHook;
    private CancellationTokenSource? _updateCancellation;
    private CancellationTokenSource? _startupUpdateCheckCancellation;
    private UpdateDialog? _updateDialog;
    private bool _updateBusy;
    private bool _updateLaunching;
    private readonly DispatcherTimer _tickerTimer = new()
    {
        Interval = TimeSpan.FromSeconds(8)
    };
    private IReadOnlyList<string> _tickerLines = RemoteContent.Default.Ticker;
    private int _tickerIndex;
    private bool _tickerSwitching;
    private string _feedbackEmail = RemoteContent.Default.FeedbackEmail;
    private string _feedbackLabel = RemoteContent.Default.FeedbackLabel;
    private const int TickerFadeMilliseconds = 200;
    private const int TickerSlideMilliseconds = 220;

    public event Action<string, Point>? TaskStickyRequested;
    public event Action<string>? OpenPluginRequested;
    public event EventHandler? RescanPluginsRequested;
    public event EventHandler? RefreshPluginCatalogRequested;
    public event Action<string>? InstallPluginRequested;
    public event Action<string>? UpdatePluginRequested;

    public PluginBrowserViewModel? PluginBrowserModel => PluginBrowser.Model;

    public MainWindow(BoardViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        DataPathText.Text = BuoyPaths.DatabaseFile;
        _tickerTimer.Tick += TickerTimer_Tick;
        ApplyRemoteContent(RemoteContent.Default);
        SyncAppearance();
        PetTopmostBox.SelectedIndex = _viewModel.PetTopmost ? 0 : 1;
        PluginBrowser.Attach(viewModel);
        PluginBrowser.OpenRequested += id => OpenPluginRequested?.Invoke(id);
        PluginBrowser.RescanRequested += (_, _) => RescanPluginsRequested?.Invoke(this, EventArgs.Empty);
        PluginBrowser.RefreshCatalogRequested += (_, _) => RefreshPluginCatalogRequested?.Invoke(this, EventArgs.Empty);
        PluginBrowser.InstallRequested += id => InstallPluginRequested?.Invoke(id);
        PluginBrowser.UpdateRequested += id => UpdatePluginRequested?.Invoke(id);
        _viewModel.PluginItems.CollectionChanged += OnPluginItemsChanged;
        _viewModel.Stages.CollectionChanged += OnStagesChanged;
        AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(Window_PreviewMouseDown), true);
        SizeChanged += (_, _) => CloseStagePopover();

        // 提前创建窗口句柄：主界面从未显示过时，全局快捷键也要能注册生效
        new WindowInteropHelper(this).EnsureHandle();
    }

    /// <summary>应用远程/缓存/内置的帮助提示与关于信息；版本号始终读取程序集。</summary>
    public void ApplyRemoteContent(RemoteContent content)
    {
        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1.1.0";
        AboutVersionText.Text = $"{content.AboutName} {version}";
        AboutTaglineText.Text = content.AboutTagline;
        AboutDescriptionText.Text = content.AboutDescription;
        AboutExtraText.Text = content.AboutExtra;
        AboutExtraText.Visibility = string.IsNullOrWhiteSpace(content.AboutExtra)
            ? Visibility.Collapsed
            : Visibility.Visible;
        _feedbackLabel = content.FeedbackLabel;
        _feedbackEmail = content.FeedbackEmail;
        var hasEmail = !string.IsNullOrWhiteSpace(_feedbackEmail);
        FeedbackRow.Visibility = hasEmail ? Visibility.Visible : Visibility.Collapsed;
        AboutFeedbackText.Text = hasEmail ? $"{_feedbackLabel}：{_feedbackEmail}" : "";
        ApplyTicker(content.Ticker);
        ApplyHelpTips();
    }

    public void StartStartupUpdateCheck()
    {
        _startupUpdateCheckCancellation?.Cancel();
        _startupUpdateCheckCancellation?.Dispose();
        _startupUpdateCheckCancellation = new CancellationTokenSource();
        _ = CheckStartupUpdateAsync(_startupUpdateCheckCancellation.Token);
    }

    private async Task CheckStartupUpdateAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(true);
            var manifest = await UpdateService
                .CheckAsync(cancellationToken)
                .ConfigureAwait(true);
            if (cancellationToken.IsCancellationRequested || _updateBusy)
            {
                return;
            }

            var skipped = _viewModel.GetSetting(UpdateSkippedVersionKey);
            if (!UpdateService.ShouldNotify(
                    manifest.Version,
                    UpdateService.CurrentVersion,
                    skipped))
            {
                return;
            }

            ShowUpdateDialog(manifest);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // 启动静默检测失败不打扰用户，设置页仍可手动检查更新
        }
    }

    private void ShowUpdateDialog(UpdateManifest manifest)
    {
        if (_updateDialog is not null)
        {
            _updateDialog.Activate();
            return;
        }

        var dialog = new UpdateDialog(manifest);
        _updateDialog = dialog;
        dialog.UpdateRequested += async (_, _) =>
            await StartUpdateFromDialogAsync(dialog, manifest);
        dialog.SkipRequested += (_, _) => SkipUpdateVersion(dialog, manifest);
        dialog.CancelRequested += (_, _) => _updateCancellation?.Cancel();
        dialog.Closed += (_, _) =>
        {
            if (ReferenceEquals(_updateDialog, dialog))
            {
                _updateDialog = null;
            }
        };
        dialog.Show();
    }

    private void SkipUpdateVersion(UpdateDialog dialog, UpdateManifest manifest)
    {
        try
        {
            _viewModel.SetSetting(UpdateSkippedVersionKey, manifest.Version);
        }
        catch (Exception error)
        {
            CrashLogger.Write(error);
            ShowUpdateError("没能保存跳过设置，请稍后再试。", error, dialog);
            return;
        }

        dialog.Close();
    }

    private async Task StartUpdateFromDialogAsync(UpdateDialog dialog, UpdateManifest manifest)
    {
        if (_updateBusy)
        {
            return;
        }

        _updateBusy = true;
        _updateLaunching = false;
        _updateCancellation = new CancellationTokenSource();
        CheckUpdateButton.IsEnabled = false;
        dialog.ShowDownloading();
        try
        {
            var progress = new Progress<double>(value => dialog.SetProgress(Math.Round(value * 100)));
            var setupPath = await DownloadUpdateAsync(
                manifest, progress, _updateCancellation.Token);
            if (!dialog.IsVisible)
            {
                return;
            }

            dialog.ShowInstalling();
            UpdateService.LaunchInstaller(setupPath);
            _updateLaunching = true;
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            if (dialog.IsVisible)
            {
                dialog.EndDownload(cancelled: true);
            }
        }
        catch (UpdateException error)
        {
            if (dialog.IsVisible)
            {
                dialog.EndDownload(cancelled: false, failed: true);
                ShowUpdateError(error.Message, error, dialog);
            }
        }
        catch (Exception error)
        {
            if (dialog.IsVisible)
            {
                dialog.EndDownload(cancelled: false, failed: true);
                ShowUpdateError("更新失败，请检查网络后重试。", error, dialog);
            }
        }
        finally
        {
            _updateCancellation?.Dispose();
            _updateCancellation = null;
            if (!_updateLaunching)
            {
                _updateBusy = false;
                CheckUpdateButton.IsEnabled = true;
            }
        }
    }

    private async Task<string> DownloadUpdateAsync(
        UpdateManifest manifest,
        IProgress<double> progress,
        CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Buoy-update");
        Directory.CreateDirectory(folder);
        var setupPath = Path.Combine(
            folder, $"Buoy-{manifest.Version}-win-x64-setup.exe");
        await UpdateService.DownloadAsync(manifest, setupPath, progress, cancellationToken);
        UpdateService.BackupDatabase(DataPathText.Text);
        return setupPath;
    }

    public void ShowNearEdge()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (_normalBounds is null)
        {
            var work = SystemParameters.WorkArea;
            Width = Math.Min(Width, Math.Max(860, work.Width - 120));
            Height = Math.Min(Height, Math.Max(560, work.Height - 70));
            Left = Math.Max(work.Left + 16, work.Right - Width - 110);
            Top = Math.Clamp(
                work.Top + (work.Height - Height) / 2,
                work.Top + 16,
                Math.Max(work.Top + 16, work.Bottom - Height - 16));
        }

        Show();
        BringToFront(this);
    }

    public void ShowBoardTab()
    {
        MainTabs.SelectedItem = BoardTab;
        ShowNearEdge();
    }

    public void ShowPluginsTab()
    {
        MainTabs.SelectedItem = PluginTab;
        ShowNearEdge();
    }

    public void AllowClose() => _allowClose = true;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        _hotKeySource = HwndSource.FromHwnd(handle);
        if (_hotKeySource is null)
        {
            return;
        }

        // 主面板始终是普通窗口：清除任何来源残留的置顶状态
        NativeMethods.SetTopMost(handle, false);

        _hotKeySource.AddHook(HotKeyWndProc);

        var configured = _viewModel.GetSetting(HotKeySettingKey);
        var gesture = HotKeyGesture.TryParse(configured, out var parsed) ? parsed : HotKeyGesture.Default;
        // 旧版本会把默认的 Ctrl+Alt+B 落盘，升级后统一迁到新的默认 Alt+Space。
        if (gesture == HotKeyGesture.LegacyDefault)
        {
            gesture = HotKeyGesture.Default;
            _viewModel.SetSetting(HotKeySettingKey, gesture.ToString());
        }

        if (!TryRegisterHotKey(gesture) && gesture != HotKeyGesture.Default && TryRegisterHotKey(HotKeyGesture.Default))
        {
            gesture = HotKeyGesture.Default;
        }

        _hotKeyText = gesture.ToString();
        UpdateHotKeyButton();
        if (!_hotKeyRegistered)
        {
            ShowHotKeyHint("快捷键注册失败，可能被其他程序占用", warning: true);
        }

        SyncShotHotKey();
    }

    protected override void OnClosed(EventArgs e)
    {
        _tickerTimer.Stop();
        _startupUpdateCheckCancellation?.Cancel();
        _startupUpdateCheckCancellation?.Dispose();
        _startupUpdateCheckCancellation = null;
        _updateCancellation?.Cancel();
        if (_updateDialog is not null)
        {
            var dialog = _updateDialog;
            _updateDialog = null;
            dialog.CloseForExit();
        }

        _viewModel.PluginItems.CollectionChanged -= OnPluginItemsChanged;
        _viewModel.Stages.CollectionChanged -= OnStagesChanged;
        UnregisterShotTrigger();
        if (_hotKeySource is not null)
        {
            _hotKeySource.RemoveHook(HotKeyWndProc);
            if (_hotKeyRegistered)
            {
                NativeMethods.UnregisterHotKey(_hotKeySource.Handle, BoardHotKeyId);
                _hotKeyRegistered = false;
            }

            _hotKeySource = null;
        }

        base.OnClosed(e);
    }

    private bool TryRegisterHotKey(HotKeyGesture gesture)
    {
        if (_hotKeySource is null)
        {
            return false;
        }

        if (_hotKeyRegistered)
        {
            NativeMethods.UnregisterHotKey(_hotKeySource.Handle, BoardHotKeyId);
            _hotKeyRegistered = false;
        }

        _hotKeyRegistered = NativeMethods.RegisterHotKey(
            _hotKeySource.Handle,
            BoardHotKeyId,
            gesture.Modifiers | HotKeyGesture.NoRepeat,
            gesture.VirtualKey);
        return _hotKeyRegistered;
    }

    private IntPtr HotKeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WmHotKey)
        {
            switch (wParam.ToInt32())
            {
                case BoardHotKeyId:
                    _viewModel.Reload();
                    ShowBoardTab();
                    handled = true;
                    break;
                case ShotHotKeyId:
                    OpenPluginRequested?.Invoke(ShotPluginId);
                    handled = true;
                    break;
            }
        }

        return IntPtr.Zero;
    }

    private void HotKeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_capturingHotKey)
        {
            CancelHotKeyCapture();
            return;
        }

        BeginHotKeyCapture();
    }

    private void BeginHotKeyCapture()
    {
        _hotKeyBeforeCapture = _hotKeyText;
        if (_hotKeyRegistered && _hotKeySource is not null)
        {
            NativeMethods.UnregisterHotKey(_hotKeySource.Handle, BoardHotKeyId);
            _hotKeyRegistered = false;
        }

        _capturingHotKey = true;
        HotKeyText.Text = "请按下新组合键…";
        HotKeyButton.Focus();
        ShowHotKeyHint("至少包含一个修饰键（Ctrl / Alt / Shift / Win），Esc 取消", warning: false);
    }

    private void HotKeyButton_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturingHotKey)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HotKeyGesture.IsModifier(key))
        {
            return;
        }

        e.Handled = true;
        if (key == Key.Escape)
        {
            CancelHotKeyCapture();
            return;
        }

        if (!HotKeyGesture.TryCreate(key, Keyboard.Modifiers, out var gesture))
        {
            ShowHotKeyHint("这个按键不能用作快捷键，请换一个组合", warning: true);
            return;
        }

        if (!_shotTrigger.IsMouseMiddle && _shotTrigger.HotKey == gesture)
        {
            ShowHotKeyHint("与截图快捷键重复，请换一个组合", warning: true);
            return;
        }

        if (!TryRegisterHotKey(gesture))
        {
            ShowHotKeyHint("该组合已被其他程序占用，请换一个", warning: true);
            return;
        }

        _capturingHotKey = false;
        _hotKeyText = gesture.ToString();
        _viewModel.SetSetting(HotKeySettingKey, _hotKeyText);
        UpdateHotKeyButton();
        ShowHotKeyHint($"已更新为 {_hotKeyText}，在任意窗口按下即可打开主界面", warning: false);
    }

    private void HotKeyButton_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_capturingHotKey)
        {
            CancelHotKeyCapture();
        }
    }

    private void CancelHotKeyCapture()
    {
        if (!_capturingHotKey)
        {
            return;
        }

        _capturingHotKey = false;
        _hotKeyText = _hotKeyBeforeCapture;
        if (HotKeyGesture.TryParse(_hotKeyText, out var previous))
        {
            TryRegisterHotKey(previous);
        }

        UpdateHotKeyButton();
        ShowHotKeyHint("已取消修改", warning: false);
    }

    private void UpdateHotKeyButton()
    {
        HotKeyText.Text = _hotKeyText.Replace("+", " + ");
    }

    private void ShowHotKeyHint(string message, bool warning)
    {
        HotKeyHint.Text = message;
        HotKeyHint.Foreground = (Brush)FindResource(warning ? "WarningBrush" : "MutedBrush");
        HotKeyHint.Visibility = Visibility.Visible;
    }

    private void OnPluginItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        SyncShotHotKey();

    /// <summary>
    /// 截图触发方式只在截图插件存在且启用时生效；插件被停用或卸载时立即释放热键和鼠标钩子。
    /// </summary>
    private void SyncShotHotKey()
    {
        var plugin = _viewModel.PluginItems.FirstOrDefault(item =>
            string.Equals(item.Id, ShotPluginId, StringComparison.OrdinalIgnoreCase));
        if (plugin is null)
        {
            ShotHotKeyPanel.Visibility = Visibility.Collapsed;
            UnregisterShotTrigger();
            return;
        }

        ShotHotKeyPanel.Visibility = Visibility.Visible;
        if (!plugin.Enabled)
        {
            UnregisterShotTrigger();
            UpdateShotHotKeyButton();
            ShowShotHotKeyHint("截图插件已停用，启用后截图触发才会生效", warning: true);
            return;
        }

        if (_capturingShotHotKey)
        {
            return;
        }

        var configured = _viewModel.GetSetting(ShotHotKeySettingKey);
        var trigger = ShotTrigger.Resolve(configured, out var migrated);
        if (migrated)
        {
            _viewModel.SetSetting(ShotHotKeySettingKey, trigger.Serialize());
        }

        if (!TryApplyShotTrigger(trigger)
            && trigger != ShotTrigger.KeyboardDefault
            && TryApplyShotTrigger(ShotTrigger.KeyboardDefault))
        {
            trigger = ShotTrigger.KeyboardDefault;
        }

        _shotTrigger = trigger;
        UpdateShotHotKeyButton();
        if (IsShotTriggerActive(trigger))
        {
            HideShotHotKeyHint();
        }
        else
        {
            ShowShotHotKeyHint("截图触发注册失败，可能被其他程序占用，请点击右侧按键换一个", warning: true);
        }
    }

    private bool IsShotTriggerActive(ShotTrigger trigger) =>
        trigger.IsMouseMiddle ? _shotMouseHook is not null : _shotHotKeyRegistered;

    private bool TryApplyShotTrigger(ShotTrigger trigger)
    {
        UnregisterShotTrigger();
        if (trigger.IsMouseMiddle)
        {
            var hook = new GlobalMouseHook();
            hook.MiddleClicked += OnShotMiddleClicked;
            if (!hook.Install())
            {
                hook.Dispose();
                return false;
            }

            _shotMouseHook = hook;
            return true;
        }

        return TryRegisterShotHotKey(trigger.HotKey);
    }

    private void OnShotMiddleClicked() =>
        Dispatcher.BeginInvoke(new Action(() => OpenPluginRequested?.Invoke(ShotPluginId)));

    private void OnShotCaptureMiddleClicked() =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_capturingShotHotKey)
            {
                ApplyCapturedShotTrigger(ShotTrigger.Default);
            }
        }));

    private bool TryRegisterShotHotKey(HotKeyGesture gesture)
    {
        if (_hotKeySource is null)
        {
            return false;
        }

        UnregisterShotHotKey();
        _shotHotKeyRegistered = NativeMethods.RegisterHotKey(
            _hotKeySource.Handle,
            ShotHotKeyId,
            gesture.Modifiers | HotKeyGesture.NoRepeat,
            gesture.VirtualKey);
        return _shotHotKeyRegistered;
    }

    private void UnregisterShotHotKey()
    {
        if (_shotHotKeyRegistered && _hotKeySource is not null)
        {
            NativeMethods.UnregisterHotKey(_hotKeySource.Handle, ShotHotKeyId);
            _shotHotKeyRegistered = false;
        }
    }

    private void UnregisterShotTrigger()
    {
        UnregisterShotHotKey();
        var hook = _shotMouseHook;
        _shotMouseHook = null;
        hook?.Dispose();
    }

    private void InstallShotCaptureMouseHook()
    {
        var hook = new GlobalMouseHook();
        hook.MiddleClicked += OnShotCaptureMiddleClicked;
        if (hook.Install())
        {
            _shotMouseHook = hook;
        }
        else
        {
            hook.Dispose();
        }
    }

    private void ShotHotKeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_capturingShotHotKey)
        {
            CancelShotHotKeyCapture();
            return;
        }

        BeginShotHotKeyCapture();
    }

    private void BeginShotHotKeyCapture()
    {
        _shotTriggerBeforeCapture = _shotTrigger;
        UnregisterShotTrigger();
        _capturingShotHotKey = true;
        InstallShotCaptureMouseHook();
        ShotHotKeyText.Text = "请按键或单击滚轮…";
        ShotHotKeyButton.Focus();
        ShowShotHotKeyHint("单击鼠标滚轮，或按下包含 Ctrl / Alt / Shift / Win 的组合键；Esc 取消", warning: false);
    }

    private void ShotHotKeyButton_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturingShotHotKey)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HotKeyGesture.IsModifier(key))
        {
            return;
        }

        e.Handled = true;
        if (key == Key.Escape)
        {
            CancelShotHotKeyCapture();
            return;
        }

        if (!HotKeyGesture.TryCreate(key, Keyboard.Modifiers, out var gesture))
        {
            ShowShotHotKeyHint("这个按键不能用作快捷键，请换一个组合", warning: true);
            return;
        }

        if (HotKeyGesture.TryParse(_hotKeyText, out var boardGesture) && boardGesture == gesture)
        {
            ShowShotHotKeyHint("与主界面快捷键重复，请换一个组合", warning: true);
            return;
        }

        ApplyCapturedShotTrigger(new ShotTrigger(false, gesture));
    }

    private void ApplyCapturedShotTrigger(ShotTrigger trigger)
    {
        if (!TryApplyShotTrigger(trigger))
        {
            InstallShotCaptureMouseHook();
            ShowShotHotKeyHint(
                trigger.IsMouseMiddle
                    ? "鼠标滚轮触发注册失败，请换一个方式"
                    : "该组合已被其他程序占用，请换一个",
                warning: true);
            return;
        }

        _capturingShotHotKey = false;
        _shotTrigger = trigger;
        _viewModel.SetSetting(ShotHotKeySettingKey, trigger.Serialize());
        UpdateShotHotKeyButton();
        ShowShotHotKeyHint(
            trigger.IsMouseMiddle
                ? "已更新为 鼠标滚轮单击，在任意界面单击滚轮即可截图"
                : $"已更新为 {trigger.DisplayText}，在任意窗口按下即可截图",
            warning: false);
    }

    private void ShotHotKeyButton_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_capturingShotHotKey)
        {
            CancelShotHotKeyCapture();
        }
    }

    private void CancelShotHotKeyCapture()
    {
        if (!_capturingShotHotKey)
        {
            return;
        }

        _capturingShotHotKey = false;
        _shotTrigger = _shotTriggerBeforeCapture;
        TryApplyShotTrigger(_shotTrigger);
        UpdateShotHotKeyButton();
        ShowShotHotKeyHint("已取消修改", warning: false);
    }

    private void UpdateShotHotKeyButton()
    {
        ShotHotKeyText.Text = _shotTrigger.DisplayText;
    }

    private void ShowShotHotKeyHint(string message, bool warning)
    {
        ShotHotKeyHint.Text = message;
        ShotHotKeyHint.Foreground = (Brush)FindResource(warning ? "WarningBrush" : "MutedBrush");
        ShotHotKeyHint.Visibility = Visibility.Visible;
    }

    private void HideShotHotKeyHint() => ShotHotKeyHint.Visibility = Visibility.Collapsed;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        AutoStartCheck.IsChecked = StartupService.IsEnabled();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (_normalBounds is not null)
        {
            RestoreFromMaximized();
        }

        DragMove();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Hide();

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
            MaxButton.Content = "\uE923";
            MaxButton.ToolTip = "还原";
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
        MaxButton.Content = "\uE922";
        MaxButton.ToolTip = "最大化";
    }

    private void BoardClearFilter_Click(object sender, RoutedEventArgs e) =>
        _viewModel.ClearBoardFilter();

    private void CellQuickAdd_AddRequested(object? sender, EventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StageCellViewModel cell })
        {
            OpenNewTaskEditor(cell.LaneId, cell.StageId);
        }
    }

    private void StatsTab_Click(object sender, RoutedEventArgs e) =>
        MainTabs.SelectedItem = StatsTab;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        if (e.Key == Key.Escape && _stagePopoverKind != StagePopoverKind.None)
        {
            CloseStagePopover();
            e.Handled = true;
        }
    }

    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (_renamingStageId != 0 && !IsInsideTextBox(source) && !IsInsideStageTrigger(source))
        {
            FinishActiveStageRenameOnBlur();
        }

        if (_stagePopoverKind == StagePopoverKind.None)
        {
            return;
        }

        if (IsDescendantOf(source, StageColorPopover)
            || IsDescendantOf(source, StageMenuPopover)
            || IsDescendantOf(source, StageAddPopover)
            || IsDescendantOf(source, StageHelpPopover)
            || IsInsideStageTrigger(source))
        {
            return;
        }

        CloseStagePopover();
    }

    private void OnStagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        CloseStagePopover();
        _renamingStageId = 0;
        HideStageRenameErrorBubble();
    }

    private static DependencyObject? GetParent(DependencyObject? source)
    {
        if (source is null)
        {
            return null;
        }

        return source is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(source)
            : LogicalTreeHelper.GetParent(source);
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject ancestor)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, ancestor))
            {
                return true;
            }

            source = GetParent(source);
        }

        return false;
    }

    private static bool IsInsideTextBox(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is TextBoxBase)
            {
                return true;
            }

            source = GetParent(source);
        }

        return false;
    }

    private static bool IsInsideInteractiveControl(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or TextBoxBase)
            {
                return true;
            }

            source = GetParent(source);
        }

        return false;
    }

    private static bool IsInsideStageTrigger(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement { Tag: string tag } && IsStageTriggerTag(tag))
            {
                return true;
            }

            source = GetParent(source);
        }

        return false;
    }

    private static bool IsStageTriggerTag(string tag) => tag is "StageDot" or "StageMore" or "StageAdd" or "StageHelp" or "StageHelpOpen";

    private static bool IsInsideStageName(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is TextBlock { Tag: "StageName" })
            {
                return true;
            }

            if (source is Border)
            {
                return false;
            }

            source = GetParent(source);
        }

        return false;
    }

    private FrameworkElement? FindStageHeaderElement(StageHeaderViewModel stage, string name)
    {
        ContentPresenter? presenter = null;
        if (StageHeaderStrip.ItemContainerGenerator.ContainerFromItem(stage) is ContentPresenter existing)
        {
            presenter = existing;
        }
        else
        {
            StageHeaderStrip.UpdateLayout();
            presenter = StageHeaderStrip.ItemContainerGenerator.ContainerFromItem(stage) as ContentPresenter;
        }

        return presenter?.ContentTemplate?.FindName(name, presenter) as FrameworkElement;
    }

    private void StageHeaderDot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: StageHeaderViewModel stage })
        {
            return;
        }

        var stageId = stage.Id;
        FinishActiveStageRenameOnBlur();
        ToggleStageColorPopover(stageId);
    }

    private void StageHeaderMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: StageHeaderViewModel stage })
        {
            return;
        }

        var stageId = stage.Id;
        FinishActiveStageRenameOnBlur();
        if (_stagePopoverKind == StagePopoverKind.Menu && _stagePopoverStageId == stageId)
        {
            CloseStagePopover();
            return;
        }

        OpenStageMenuPopover(stageId);
    }

    private void StageAddSlot_Click(object sender, RoutedEventArgs e)
    {
        FinishActiveStageRenameOnBlur();
        if (_stagePopoverKind == StagePopoverKind.Add)
        {
            CloseStagePopover();
            return;
        }

        OpenStageAddPopover();
    }

    private void BoardHelpSlot_Click(object sender, RoutedEventArgs e)
    {
        FinishActiveStageRenameOnBlur();
        if (_stagePopoverKind == StagePopoverKind.Help)
        {
            CloseStagePopover();
            return;
        }

        OpenHelpPopover();
    }

    private void OpenHelpPopover()
    {
        CloseStagePopover();
        _stagePopoverKind = StagePopoverKind.Help;
        _stagePopoverStageId = 0;
        BoardHelpSlot.Tag = "StageHelpOpen";
        StageHelpPopover.Visibility = Visibility.Visible;
        PositionStagePopover(StageHelpPopover, BoardHelpSlot, alignRight: true, rightMargin: 0);
    }

    private void ToggleStageColorPopover(long stageId)
    {
        if (_stagePopoverKind == StagePopoverKind.Color && _stagePopoverStageId == stageId)
        {
            CloseStagePopover();
            return;
        }

        var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == stageId);
        if (stage is null || stage.IsLocked)
        {
            return;
        }

        CloseStagePopover();
        _stagePopoverKind = StagePopoverKind.Color;
        _stagePopoverStageId = stageId;
        stage.IsPopoverOpen = true;
        StageColorHexText.Text = stage.ColorHex.ToUpperInvariant();
        FillStageSwatches(
            StageColorSwatches,
            stage.ColorHex,
            color => ApplyStageColor(stageId, color),
            () => PickStageCustomColor(stageId));
        StageColorPopover.Visibility = Visibility.Visible;
        PositionStagePopover(StageColorPopover, stage, alignRight: false);
    }

    private void OpenStageMenuPopover(long stageId)
    {
        var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == stageId);
        if (stage is null || stage.IsLocked)
        {
            return;
        }

        CloseStagePopover();
        _stagePopoverKind = StagePopoverKind.Menu;
        _stagePopoverStageId = stageId;
        stage.IsPopoverOpen = true;
        StageMenuDot.Fill = stage.ColorBrush;
        StageMenuName.Text = stage.Name;
        StageMenuReasonToggle.IsChecked = stage.RequiresReason;
        StageMenuMain.Visibility = Visibility.Visible;
        StageMenuConfirm.Visibility = Visibility.Collapsed;
        StageMenuPopover.Visibility = Visibility.Visible;
        PositionStagePopover(StageMenuPopover, stage, alignRight: false);
    }

    private void CloseStagePopover()
    {
        if (_stagePopoverKind == StagePopoverKind.None)
        {
            return;
        }

        if (_stagePopoverStageId > 0)
        {
            var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == _stagePopoverStageId);
            if (stage is not null)
            {
                stage.IsPopoverOpen = false;
            }
        }

        _stagePopoverKind = StagePopoverKind.None;
        _stagePopoverStageId = 0;
        StageColorPopover.Visibility = Visibility.Collapsed;
        StageMenuPopover.Visibility = Visibility.Collapsed;
        StageAddPopover.Visibility = Visibility.Collapsed;
        StageHelpPopover.Visibility = Visibility.Collapsed;
        BoardHelpSlot.Tag = "StageHelp";
        StageMenuMain.Visibility = Visibility.Visible;
        StageMenuConfirm.Visibility = Visibility.Collapsed;
    }

    private void PositionStagePopover(FrameworkElement popover, StageHeaderViewModel stage, bool alignRight)
    {
        if (FindStageHeaderElement(stage, "StageHeaderBorder") is FrameworkElement anchor)
        {
            PositionStagePopover(popover, anchor, alignRight);
        }
    }

    private void PositionStagePopover(FrameworkElement popover, FrameworkElement anchor, bool alignRight, int rightMargin = 8)
    {
        var width = popover.Width > 0 ? popover.Width : popover.DesiredSize.Width;
        var rect = anchor.TransformToVisual(StagePopoverHost)
            .TransformBounds(new Rect(0, 0, anchor.ActualWidth, anchor.ActualHeight));
        var hostWidth = StagePopoverHost.ActualWidth;
        var left = alignRight ? rect.Right - width : rect.Left;
        left = hostWidth > width + 8 + rightMargin
            ? Math.Clamp(left, 8, hostWidth - width - rightMargin)
            : Math.Max(8, left);
        popover.Measure(new Size(width, double.PositiveInfinity));
        var height = popover.DesiredSize.Height;
        var top = rect.Bottom + 6;
        if (StagePopoverHost.ActualHeight > 0 && height > 0 && top + height > StagePopoverHost.ActualHeight - 8)
        {
            top = Math.Max(8, StagePopoverHost.ActualHeight - height - 8);
        }

        Canvas.SetLeft(popover, left);
        Canvas.SetTop(popover, top);
    }

    private void FillStageSwatches(WrapPanel panel, string currentColor, Action<string> onPick, Action onCustom)
    {
        panel.Children.Clear();
        foreach (var color in BoardViewModel.StagePalette)
        {
            panel.Children.Add(CreateStageSwatch(
                color,
                string.Equals(color, currentColor, StringComparison.OrdinalIgnoreCase),
                () => onPick(color)));
        }

        var customSelected = !BoardViewModel.StagePalette.Any(
            color => string.Equals(color, currentColor, StringComparison.OrdinalIgnoreCase));
        var custom = ColorPickerSwatch.CreateCustom(20, 14, "自定义颜色…", customSelected);
        custom.Margin = new Thickness(0, 0, 4, 4);
        custom.MouseLeftButtonUp += (_, _) => onCustom();
        panel.Children.Add(custom);
    }

    private static Border CreateStageSwatch(string color, bool selected, Action onPick)
    {
        var ring = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            BorderBrush = selected ? UiPalette.Get("#2F6FEB") : Brushes.Transparent,
            BorderThickness = new Thickness(2),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = color,
            Margin = new Thickness(0, 0, 4, 4),
            Child = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                Background = UiPalette.Get(color),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        ring.MouseLeftButtonUp += (_, _) => onPick();
        return ring;
    }

    private static ColorPickerOptions StageColorPickerOptions() => new()
    {
        Title = "自定义泳道颜色",
        PreviewTitle = "泳道颜色预览",
        PreviewSubtitle = "泳道标题与圆点使用同一颜色",
        PreviewGlyph = "道"
    };

    private void ApplyStageColor(long stageId, string color)
    {
        var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == stageId);
        if (stage is null || stage.IsLocked)
        {
            return;
        }

        var name = stage.Name;
        CloseStagePopover();
        if (_viewModel.SetStageColor(stageId, color))
        {
            UiHint.ShowInfo(this, $"泳道「{name}」颜色已更新");
        }
    }

    private void PickStageCustomColor(long stageId)
    {
        var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == stageId);
        if (stage is null || stage.IsLocked)
        {
            return;
        }

        var name = stage.Name;
        var current = stage.ColorHex;
        CloseStagePopover();
        var picker = new ColorPickerWindow(current, StageColorPickerOptions()) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedColor is not { } hex)
        {
            return;
        }

        if (_viewModel.SetStageColor(stageId, hex))
        {
            UiHint.ShowInfo(this, $"泳道「{name}」颜色已更新");
        }
    }

    private void StageMenuReasonToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_stagePopoverKind != StagePopoverKind.Menu || _stagePopoverStageId <= 0)
        {
            return;
        }

        var stageId = _stagePopoverStageId;
        var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == stageId);
        if (stage is null || stage.IsLocked)
        {
            return;
        }

        var name = stage.Name;
        var next = StageMenuReasonToggle.IsChecked == true;
        var changed = _viewModel.SetStageRequiresReason(stageId, next);
        OpenStageMenuPopover(stageId);
        if (changed)
        {
            UiHint.ShowInfo(
                this,
                next
                    ? $"进入「{name}」时需填写原因"
                    : $"进入「{name}」不再要求填写原因");
        }
    }

    private void StageMenuDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_stagePopoverKind != StagePopoverKind.Menu || _stagePopoverStageId <= 0)
        {
            return;
        }

        var stageId = _stagePopoverStageId;
        var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == stageId);
        if (stage is null || stage.IsLocked)
        {
            return;
        }

        var count = _viewModel.StageTaskCount(stageId);
        var startName = StartStageName();
        StageMenuWarnText.Text = count > 0
            ? $"删除后，{count} 项任务会移入起点泳道「{startName}」，并记入各自任务流程。"
            : "这条泳道里没有任务；删除后不可恢复。";
        StageMenuMain.Visibility = Visibility.Collapsed;
        StageMenuConfirm.Visibility = Visibility.Visible;
    }

    private void StageMenuCancelDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_stagePopoverKind != StagePopoverKind.Menu)
        {
            return;
        }

        StageMenuConfirm.Visibility = Visibility.Collapsed;
        StageMenuMain.Visibility = Visibility.Visible;
    }

    private void StageMenuConfirmDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_stagePopoverKind != StagePopoverKind.Menu || _stagePopoverStageId <= 0)
        {
            return;
        }

        var stageId = _stagePopoverStageId;
        var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == stageId);
        if (stage is null || stage.IsLocked)
        {
            return;
        }

        var name = stage.Name;
        var count = _viewModel.StageTaskCount(stageId);
        var startName = StartStageName();
        var error = _viewModel.DeleteStage(stageId);
        if (error is not null)
        {
            UiHint.ShowError(this, error);
            return;
        }

        CloseStagePopover();
        UiHint.ShowInfo(
            this,
            count > 0
                ? $"已删除泳道「{name}」，{count} 项任务移入「{startName}」"
                : $"已删除泳道「{name}」");
    }

    private string StartStageName() =>
        _viewModel.Stages.FirstOrDefault(stage => !stage.IsDone)?.Name ?? "待办";

    private void OpenStageAddPopover()
    {
        if (!_viewModel.CanAddStage)
        {
            return;
        }

        CloseStagePopover();
        _stagePopoverKind = StagePopoverKind.Add;
        _stagePopoverStageId = 0;
        _addStageColor = _viewModel.NextStageColor();
        StageAddReasonToggle.IsChecked = false;
        StageAddNameBox.Text = "";
        StageAddErrorText.Text = "";
        StageAddErrorText.Visibility = Visibility.Collapsed;
        StageAddNameBox.ClearValue(Control.BorderBrushProperty);
        StageAddPopover.Visibility = Visibility.Visible;
        RefreshAddStageColorSwatches();
        SyncStageAddForm();
        PositionStagePopover(StageAddPopover, AddStageSlot, alignRight: true);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_stagePopoverKind != StagePopoverKind.Add)
            {
                return;
            }

            StageAddNameBox.Focus();
            StageAddNameBox.CaretIndex = StageAddNameBox.Text.Length;
        }));
    }

    private void RefreshAddStageColorSwatches() =>
        FillStageSwatches(
            StageAddSwatches,
            _addStageColor,
            color =>
            {
                _addStageColor = color;
                RefreshAddStageColorSwatches();
            },
            PickAddStageCustomColor);

    private void PickAddStageCustomColor()
    {
        if (_stagePopoverKind != StagePopoverKind.Add)
        {
            return;
        }

        var picker = new ColorPickerWindow(_addStageColor, StageColorPickerOptions()) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedColor is not { } hex)
        {
            return;
        }

        _addStageColor = hex.ToUpperInvariant();
        RefreshAddStageColorSwatches();
    }

    private void SyncStageAddForm()
    {
        var raw = StageAddNameBox.Text ?? "";
        var name = raw.Trim();
        string? error = null;
        if (name.Length == 0)
        {
            error = raw.Length > 0 ? "泳道名称不能为空" : null;
        }
        else if (_viewModel.Stages.Any(stage => string.Equals(stage.Name, name, StringComparison.Ordinal)))
        {
            error = $"已有同名泳道「{name}」";
        }

        if (error is null)
        {
            StageAddErrorText.Text = "";
            StageAddErrorText.Visibility = Visibility.Collapsed;
            StageAddNameBox.ClearValue(Control.BorderBrushProperty);
        }
        else
        {
            StageAddErrorText.Text = error;
            StageAddErrorText.Visibility = Visibility.Visible;
            StageAddNameBox.BorderBrush = (Brush)FindResource("DangerBrush");
        }

        StageAddSubmitButton.IsEnabled = error is null && name.Length > 0 && _viewModel.CanAddStage;
    }

    private void StageAddNameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_stagePopoverKind == StagePopoverKind.Add)
        {
            SyncStageAddForm();
        }
    }

    private void StageAddNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _stagePopoverKind != StagePopoverKind.Add)
        {
            return;
        }

        e.Handled = true;
        SubmitStageAdd();
    }

    private void StageAddCancel_Click(object sender, RoutedEventArgs e) => CloseStagePopover();

    private void StageAddSubmit_Click(object sender, RoutedEventArgs e) => SubmitStageAdd();

    private void SubmitStageAdd()
    {
        if (_stagePopoverKind != StagePopoverKind.Add)
        {
            return;
        }

        SyncStageAddForm();
        if (!StageAddSubmitButton.IsEnabled)
        {
            StageAddNameBox.Focus();
            return;
        }

        var name = (StageAddNameBox.Text ?? "").Trim();
        var requiresReason = StageAddReasonToggle.IsChecked == true;
        var error = _viewModel.AddStage(name, _addStageColor, requiresReason);
        if (error is not null)
        {
            StageAddErrorText.Text = error;
            StageAddErrorText.Visibility = Visibility.Visible;
            StageAddNameBox.BorderBrush = (Brush)FindResource("DangerBrush");
            StageAddSubmitButton.IsEnabled = false;
            return;
        }

        CloseStagePopover();
        UiHint.ShowInfo(this, $"已添加泳道「{name}」");
    }

    private void BeginStageRename(StageHeaderViewModel stage)
    {
        if (stage.IsLocked)
        {
            return;
        }

        CloseStagePopover();
        _renamingStageId = stage.Id;
        stage.IsRenaming = true;
        HideStageRenameErrorBubble();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_renamingStageId != stage.Id)
            {
                return;
            }

            StageHeaderStrip.UpdateLayout();
            if (FindStageHeaderElement(stage, "StageRenameBox") is not TextBox box)
            {
                CancelStageRename(stage);
                return;
            }

            box.Text = stage.Name;
            box.Focus();
            box.SelectAll();
        }));
    }

    private void CancelStageRename(StageHeaderViewModel stage)
    {
        if (_renamingStageId != stage.Id)
        {
            return;
        }

        _renamingStageId = 0;
        stage.IsRenaming = false;
        HideStageRenameErrorBubble();
    }

    private void CommitStageRename(StageHeaderViewModel stage, string rawText)
    {
        if (_renamingStageId != stage.Id)
        {
            return;
        }

        var (name, error) = _viewModel.ValidateStageName(rawText, stage.Id);
        var box = FindStageHeaderElement(stage, "StageRenameBox") as TextBox;
        if (error is not null)
        {
            if (box is not null)
            {
                UpdateStageRenameError(stage, box, error);
            }

            return;
        }

        var changed = !string.Equals(name, stage.Name, StringComparison.Ordinal);
        _renamingStageId = 0;
        stage.IsRenaming = false;
        if (box is not null)
        {
            box.ClearValue(Control.BorderBrushProperty);
        }

        HideStageRenameErrorBubble();
        if (!changed)
        {
            return;
        }

        var saveError = _viewModel.RenameStage(stage.Id, name);
        if (saveError is not null)
        {
            UiHint.ShowError(this, saveError);
            return;
        }

        UiHint.ShowInfo(this, $"泳道已改名为「{name}」");
    }

    private void FinishActiveStageRenameOnBlur()
    {
        if (_renamingStageId == 0)
        {
            return;
        }

        var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == _renamingStageId);
        if (stage is null)
        {
            _renamingStageId = 0;
            HideStageRenameErrorBubble();
            return;
        }

        var box = FindStageHeaderElement(stage, "StageRenameBox") as TextBox;
        if (box is null)
        {
            CancelStageRename(stage);
            return;
        }

        var (_, error) = _viewModel.ValidateStageName(box.Text, stage.Id);
        if (error is not null)
        {
            CancelStageRename(stage);
            return;
        }

        CommitStageRename(stage, box.Text);
    }

    private void UpdateStageRenameError(StageHeaderViewModel stage, TextBox box, string? error)
    {
        if (error is null)
        {
            box.ClearValue(Control.BorderBrushProperty);
            HideStageRenameErrorBubble();
            return;
        }

        box.BorderBrush = (Brush)FindResource("DangerBrush");
        StageRenameErrorText.Text = error;
        StageRenameErrorBubble.Visibility = Visibility.Visible;
        if (FindStageHeaderElement(stage, "StageHeaderBorder") is FrameworkElement border)
        {
            var rect = border.TransformToVisual(StagePopoverHost)
                .TransformBounds(new Rect(0, 0, border.ActualWidth, border.ActualHeight));
            var maxLeft = Math.Max(8, StagePopoverHost.ActualWidth - 240);
            Canvas.SetLeft(StageRenameErrorBubble, Math.Min(Math.Max(8, rect.Left), maxLeft));
            Canvas.SetTop(StageRenameErrorBubble, rect.Bottom + 4);
        }
    }

    private void HideStageRenameErrorBubble() =>
        StageRenameErrorBubble.Visibility = Visibility.Collapsed;

    private void StageRename_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox { DataContext: StageHeaderViewModel stage } box || _renamingStageId != stage.Id)
        {
            return;
        }

        var (_, error) = _viewModel.ValidateStageName(box.Text, stage.Id);
        UpdateStageRenameError(stage, box, error);
    }

    private void StageRename_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: StageHeaderViewModel stage } box || _renamingStageId != stage.Id)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitStageRename(stage, box.Text);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelStageRename(stage);
        }
    }

    private void StageRename_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox { DataContext: StageHeaderViewModel stage } box || _renamingStageId != stage.Id)
        {
            return;
        }

        var (_, error) = _viewModel.ValidateStageName(box.Text, stage.Id);
        if (error is not null)
        {
            CancelStageRename(stage);
            return;
        }

        CommitStageRename(stage, box.Text);
    }

    private void PersonInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (_viewModel.AddPerson(PersonInput.Text) is { })
        {
            PersonInput.Clear();
        }

        PersonInput.Focus();
        e.Handled = true;
    }

    private void PersonSearch_TextChanged(object sender, TextChangedEventArgs e) =>
        _viewModel.SetPersonSearch(PersonSearch.Text);

    private void PersonCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PersonViewModel person }
            || IsInsideButton(e.OriginalSource as DependencyObject))
        {
            return;
        }

        OpenPersonEditor(person);
    }

    private void PersonEdit_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: PersonViewModel person })
        {
            OpenPersonEditor(person);
        }
    }

    private void PersonDelete_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: PersonViewModel person })
        {
            return;
        }

        var totalCount = person.TaskCount + person.ArchivedTaskCount;
        var confirm = totalCount == 0
            ? $"删除人物卡「{person.Name}」？"
            : person.ArchivedTaskCount > 0
                ? $"删除人物卡「{person.Name}」？共 {totalCount} 个任务（其中 {person.ArchivedTaskCount} 个已归档）的负责人/参与人引用会一并清空并记入各自流程，任务本身与完成记录保留。"
                : $"删除人物卡「{person.Name}」？{totalCount} 个任务里的负责人/参与人引用会一并清空，并记入各自流程。";
        if (ConfirmDialog.Ask(this, "删除人物卡", confirm, "删除"))
        {
            _viewModel.DeletePerson(person);
        }
    }

    private void OpenPersonEditor(PersonViewModel person)
    {
        var window = new PersonEditorWindow(_viewModel, person) { Owner = this };
        window.ShowDialog();
    }

    private void AllItems_Click(object sender, MouseButtonEventArgs e) => SelectCabinet(0);

    private void CabinetRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CabinetViewModel cabinet }
            || IsInsideButton(e.OriginalSource as DependencyObject))
        {
            return;
        }

        SelectCabinet(cabinet.Id);
    }

    private void CabinetToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: CabinetViewModel cabinet })
        {
            _viewModel.ToggleCabinet(cabinet.Id);
        }
    }

    private void SubCabinetTile_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CabinetViewModel cabinet })
        {
            return;
        }

        e.Handled = true;
        if (cabinet.Id == 0)
        {
            NewSubCabinet_Click(sender, e);
            return;
        }

        SelectCabinet(cabinet.Id);
    }

    private void NewSubCabinet_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCabinet() is not { } parent)
        {
            return;
        }

        var window = new CabinetEditorWindow(_viewModel, null, parent.Id) { Owner = this };
        window.ShowDialog();
    }

    private void SelectCabinet(long cabinetId) => _viewModel.SelectCabinet(cabinetId);

    private void NewCabinet_Click(object sender, RoutedEventArgs e)
    {
        var window = new CabinetEditorWindow(_viewModel, null) { Owner = this };
        window.ShowDialog();
    }

    private void NewItem_Click(object sender, RoutedEventArgs e)
    {
        var cabinetId = SelectedCabinet()?.Id ?? _viewModel.Cabinets.FirstOrDefault()?.Id ?? 0;
        if (cabinetId == 0)
        {
            return;
        }

        var window = new ItemEditorWindow(_viewModel, cabinetId) { Owner = this };
        window.ShowDialog();
    }

    private void CabinetMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void ItemViewList_Click(object sender, RoutedEventArgs e) => _viewModel.SetItemViewMode(true);

    private void ItemViewGrid_Click(object sender, RoutedEventArgs e) => _viewModel.SetItemViewMode(false);

    private void PrevItemPage_Click(object sender, RoutedEventArgs e) => _viewModel.GoToPrevItemPage();

    private void NextItemPage_Click(object sender, RoutedEventArgs e) => _viewModel.GoToNextItemPage();

    private void ClearSelection_Click(object sender, RoutedEventArgs e) => _viewModel.ClearItemSelection();

    private void DeleteSelectedItems_Click(object sender, RoutedEventArgs e)
    {
        var count = _viewModel.ItemSelectedCount;
        if (count == 0)
        {
            return;
        }

        if (ConfirmDialog.Ask(
                this,
                "删除物品",
                $"删除所选 {count} 件物品？登记信息会一并移除，此操作不可撤销。",
                "删除"))
        {
            _viewModel.DeleteSelectedItems();
        }
    }

    private void EditCabinet_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCabinet() is { } cabinet)
        {
            OpenCabinetEditor(cabinet);
        }
    }

    private void DeleteCabinet_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCabinet() is { } cabinet)
        {
            DeleteCabinetWithConfirm(cabinet);
        }
    }

    private void CabinetEdit_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: CabinetViewModel cabinet })
        {
            OpenCabinetEditor(cabinet);
        }
    }

    private void CabinetEditMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CabinetViewModel cabinet })
        {
            OpenCabinetEditor(cabinet);
        }
    }

    private void CabinetDeleteMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CabinetViewModel cabinet })
        {
            DeleteCabinetWithConfirm(cabinet);
        }
    }

    private void OpenCabinetEditor(CabinetViewModel cabinet)
    {
        var window = new CabinetEditorWindow(_viewModel, cabinet) { Owner = this };
        window.ShowDialog();
    }

    private void DeleteCabinetWithConfirm(CabinetViewModel cabinet)
    {
        var (subCabinets, itemCount) = _viewModel.DescendantSummary(cabinet);
        var message = subCabinets > 0
            ? $"删除文件柜「{cabinet.Name}」？其中 {subCabinets} 个子文件柜、共 {itemCount} 件物品会一并删除，此操作不可撤销。"
            : $"删除文件柜「{cabinet.Name}」？柜内 {itemCount} 件物品会一并删除，此操作不可撤销。";
        if (ConfirmDialog.Ask(this, "删除文件柜", message, "删除"))
        {
            _viewModel.DeleteCabinet(cabinet);
        }
    }

    private CabinetViewModel? SelectedCabinet() =>
        _viewModel.Cabinets.FirstOrDefault(cabinet => cabinet.IsSelected);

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

    private void ItemEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemViewModel item })
        {
            var window = new ItemEditorWindow(_viewModel, item) { Owner = this };
            window.ShowDialog();
        }
    }

    private void ItemDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ItemViewModel item })
        {
            return;
        }

        if (ConfirmDialog.Ask(
                this,
                "删除物品",
                $"删除物品「{item.Name}」？登记信息会一并移除。",
                "删除"))
        {
            _viewModel.DeleteItem(item);
        }
    }

    private void SyncAppearance()
    {
        var accent = ThemeService.AccentHex;
        foreach (var child in AccentSwatches.Children)
        {
            if (child is ToggleButton swatch)
            {
                swatch.IsChecked = string.Equals(swatch.Tag as string, accent, StringComparison.OrdinalIgnoreCase);
            }
        }

        AccentHexText.Text = accent;
        GlassCheck.IsChecked = ThemeService.IsGlass;
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string hex })
        {
            ThemeService.SetAccent(_viewModel, hex);
            SyncAppearance();
        }
    }

    private void AccentCustom_Click(object sender, RoutedEventArgs e)
    {
        var initial = ThemeService.AccentHex;
        var picker = new ColorPickerWindow(initial, new ColorPickerOptions
        {
            Title = "自定义主题色",
            Subtitle = "在色盘里点选或输入十六进制，窗口与边条会实时预览",
            PreviewTitle = "主题色预览",
            PreviewSubtitle = "按钮、高亮与边条会使用这个颜色",
            SolidPreview = true,
            ShowReset = true,
            ResetLabel = "恢复默认",
            ResetColor = ThemeColor.DefaultAccent,
            ShowReadabilityHint = true,
            Transform = color => ThemeColor.EnsureReadable(color),
            Preview = hex => ThemeService.TrySetAccent(hex)
        }) { Owner = this };

        if (picker.ShowDialog() == true && picker.SelectedColor is { } hex)
        {
            ThemeService.TrySetAccent(hex);
            ThemeService.PersistAccent(_viewModel);
        }
        else
        {
            ThemeService.TrySetAccent(initial);
        }

        SyncAppearance();
    }

    private void Glass_Click(object sender, RoutedEventArgs e)
    {
        ThemeService.SetGlass(_viewModel, GlassCheck.IsChecked == true);
    }

    // 桌宠显示层级：始终置顶 / 不挡窗口。窗口还在初始化、没接上数据时什么都不做
    private void PetTopmostBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is BoardViewModel viewModel)
        {
            viewModel.PetTopmost = PetTopmostBox.SelectedIndex == 0;
        }
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            StartupService.SetEnabled(AutoStartCheck.IsChecked == true);
        }
        catch (Exception exception)
        {
            AutoStartCheck.IsChecked = StartupService.IsEnabled();
            MessageBox.Show($"设置开机启动失败：{exception.Message}", "小浮标", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ===== 归档 =====

    private void ArchiveDone_Click(object sender, RoutedEventArgs e)
    {
        var count = _viewModel.ArchiveCompletedTasks();
        UiHint.ShowInfo(this, count > 0 ? $"已归档 {count} 项已完成任务" : "没有需要归档的已完成任务");
    }

    private void TaskCardArchive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskCardViewModel task }
            && _viewModel.ArchiveTask(task.Id))
        {
            UiHint.ShowInfo(this, $"已归档「{task.Title}」");
        }

        e.Handled = true;
    }

    private void ArchiveRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            OpenEditorById(id);
        }
    }

    private void ArchiveRestore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ArchivedTaskViewModel row })
        {
            _viewModel.RestoreTask(row.Id);
            UiHint.ShowInfo(this, $"已恢复「{row.Title}」到看板");
        }

        e.Handled = true;
    }

    private void ArchiveDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ArchivedTaskViewModel row })
        {
            return;
        }

        if (ConfirmDialog.Ask(
                this,
                "删除归档任务",
                $"删除「{row.Title}」？\n删除后无法恢复，流程记录与附件关联也会一并移除。",
                "删除"))
        {
            _viewModel.DeleteArchivedTask(row.Id);
            UiHint.ShowInfo(this, $"已删除「{row.Title}」");
        }

        e.Handled = true;
    }

    private void TaskCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskCardViewModel task } element
            || IsInsideButton(e.OriginalSource as DependencyObject)
            || IsInsideProgressBar(e.OriginalSource as DependencyObject))
        {
            return;
        }
        _dragStart = e.GetPosition(this);
        _dragCandidate = task;
        _dragSource = element;
        element.CaptureMouse();
    }

    private static bool IsInsideProgressBar(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is CardProgressBar)
            {
                return true;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private void CardProgress_Committed(object sender, RoutedEventArgs e)
    {
        if (sender is not CardProgressBar bar
            || bar.DataContext is not TaskCardViewModel task)
        {
            return;
        }

        var value = bar.Value;
        if (Math.Abs(value - task.Progress) < 0.0001)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => _viewModel.SetProgress(task.Id, value)));
    }

    private void TaskCard_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element
            || element.DataContext is not TaskCardViewModel task
            || _settleTaskId != task.Id)
        {
            return;
        }

        _settleTaskId = null;
        var scale = EnsureSettleTransform(element);

        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.Opacity = 0.3;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var settle = TimeSpan.FromMilliseconds(240);
        try
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, settle) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, settle) { EasingFunction = ease });
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }
        catch (InvalidOperationException)
        {
            // 动画资源被模板冻结时不能再激活，直接落到最终状态，不影响功能。
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = 1;
        }
    }

    /// <summary>
    /// 模板里的 RenderTransform 可能已被冻结；冻结对象不能直接做动画，
    /// 检测到冻结就换成本地的一份可动画副本（保持 Scale + Translate 两段结构）。
    /// </summary>
    private static ScaleTransform EnsureSettleTransform(FrameworkElement element)
    {
        if (element.RenderTransform is TransformGroup group
            && !group.IsFrozen
            && group.Children.Count >= 2
            && group.Children[0] is ScaleTransform scale
            && !scale.IsFrozen
            && group.Children[1] is TranslateTransform translate
            && !translate.IsFrozen)
        {
            return scale;
        }

        scale = new ScaleTransform(0.93, 0.93);
        group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(new TranslateTransform());
        element.RenderTransform = group;
        return scale;
    }

    /// <summary>拖起后原卡淡出为占位，跟随鼠标的是装饰层里的浮起快照。</summary>
    private static void PlayCardLift(FrameworkElement element, bool lifted)
    {
        var duration = TimeSpan.FromMilliseconds(lifted ? 120 : 160);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(lifted ? 0.35 : 1, duration) { EasingFunction = ease });
        if (!lifted)
        {
            var timer = new DispatcherTimer { Interval = duration };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                element.BeginAnimation(OpacityProperty, null);
                element.Opacity = 1;
            };
            timer.Start();
        }
    }

    private void ShowDragGhost(FrameworkElement source)
    {
        // 装饰对象必须是装饰层的视觉后代：用窗口内容根元素，而不是 Window 自身。
        var host = Content as UIElement ?? this;
        _dragLayer = AdornerLayer.GetAdornerLayer(host);
        if (_dragLayer is null)
        {
            return;
        }

        _dragHost = host;
        _dragGhost = new DragGhostAdorner(host, source);
        _dragLayer.Add(_dragGhost);
        var cursor = GetCursorInWindow(host);
        _dragGhost.MoveTo(cursor.X - _dragGrabOffset.X, cursor.Y - _dragGrabOffset.Y);
        DragDrop.AddGiveFeedbackHandler(source, DragFeedback_Update);
        CompositionTarget.Rendering += GhostRenderingTick;
    }

    private void GhostRenderingTick(object? sender, EventArgs e)
    {
        if (_dragGhost is null)
        {
            return;
        }

        var cursor = GetCursorInWindow(_dragHost ?? this);
        _dragGhost.MoveTo(cursor.X - _dragGrabOffset.X, cursor.Y - _dragGrabOffset.Y);

        // DragLeave 在 WPF 拖动中会误报离开表头，这里按真实光标位置收放落点预览。
        if (_stageSlots.Count > 0 && GetCursorPos(out var native))
        {
            var point = StageHeaderStrip.PointFromScreen(new Point(native.X, native.Y));
            if (point.X < 0 || point.Y < 0 ||
                point.X > StageHeaderStrip.ActualWidth || point.Y > StageHeaderStrip.ActualHeight)
            {
                HideStagePreview();
            }
            else
            {
                ShowStagePreview(ResolveStageSlot(point.X));
            }
        }
    }

    private void DragFeedback_Update(object sender, GiveFeedbackEventArgs e)
    {
        if (_dragGhost is not null)
        {
            var cursor = GetCursorInWindow(_dragHost ?? this);
            _dragGhost.MoveTo(cursor.X - _dragGrabOffset.X, cursor.Y - _dragGrabOffset.Y);
        }

        var onDesktop = _dragAllowsDesktopDrop && TryGetDesktopCursor(out var screenPoint);
        if (onDesktop)
        {
            e.UseDefaultCursors = false;
            Mouse.SetCursor(Cursors.Hand);
            _desktopHint ??= new DesktopDropHintWindow();
            _desktopHint.ShowAt(screenPoint, _dragGhost, _dragGrabOffset);
            _desktopHintVisible = true;
        }
        else
        {
            e.UseDefaultCursors = true;
            if (_desktopHintVisible)
            {
                _desktopHint?.HideHint();
                _desktopHintVisible = false;
            }
        }
    }

    /// <summary>光标是否落在真正的桌面（Progman/WorkerW）上，而不是任务栏或别的窗口。</summary>
    private static bool TryGetDesktopCursor(out Point screenPoint)
    {
        screenPoint = default;
        if (!GetCursorPos(out var native))
        {
            return false;
        }

        screenPoint = new Point(native.X, native.Y);
        var hwnd = WindowFromPoint(native);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var root = GetAncestor(hwnd, GaRoot);
        if (root == IntPtr.Zero)
        {
            root = hwnd;
        }

        var name = new System.Text.StringBuilder(64);
        if (GetClassName(root, name, name.Capacity) == 0)
        {
            return false;
        }

        return name.ToString() is "Progman" or "WorkerW" or "SysListView32";
    }

    private void EndDragGhost(FrameworkElement source)
    {
        DragDrop.RemoveGiveFeedbackHandler(source, DragFeedback_Update);
        _dragAllowsDesktopDrop = false;
        CompositionTarget.Rendering -= GhostRenderingTick;
        if (_dragGhost is not null && _dragLayer is not null)
        {
            _dragGhost.FadeOut(_dragLayer);
        }

        _dragGhost = null;
        _dragLayer = null;
        _dragHost = null;
        if (_desktopHintVisible)
        {
            _desktopHint?.HideHint();
            _desktopHintVisible = false;
        }
    }

    private Point GetCursorInWindow(UIElement reference)
    {
        if (GetCursorPos(out var point))
        {
            return reference.PointFromScreen(new Point(point.X, point.Y));
        }

        return Mouse.GetPosition(reference);
    }

    private void TaskCardComplete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            _viewModel.CompleteTask(id);
        }
    }

    private void TaskCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCandidate is null || _dragSource is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var task = _dragCandidate;
        var source = (FrameworkElement)_dragSource;
        _dragCandidate = null;
        _dragSource = null;
        _dragGrabOffset = e.GetPosition(source);
        source.ReleaseMouseCapture();

        var droppedOnDesktop = false;
        Point dropPoint = default;
        _dragAllowsDesktopDrop = true;
        ShowDragGhost(source);
        PlayCardLift(source, true);
        try
        {
            var effect = DragDrop.DoDragDrop(
                source,
                new DataObject(typeof(TaskCardViewModel), task),
                DragDropEffects.Move);
            if (effect == DragDropEffects.None && TryGetDesktopCursor(out var point))
            {
                droppedOnDesktop = true;
                dropPoint = point;
            }
        }
        finally
        {
            PlayCardLift(source, false);
            EndDragGhost(source);
        }

        if (droppedOnDesktop)
        {
            TaskStickyRequested?.Invoke(task.Id, dropPoint);
        }
    }

    private void TaskCard_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskCardViewModel task } element)
        {
            return;
        }

        if (!ReferenceEquals(task, _dragCandidate))
        {
            element.ReleaseMouseCapture();
            return;
        }

        _dragCandidate = null;
        _dragSource = null;
        element.ReleaseMouseCapture();
        OpenEditor(task);
    }

    private void TaskCard_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _dragCandidate = null;
        _dragSource = null;
    }

    private void StageHeader_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: StageHeaderViewModel stage } element
            || !_viewModel.Stages.Contains(stage))
        {
            return;
        }

        var source = e.OriginalSource as DependencyObject;
        if (IsInsideInteractiveControl(source))
        {
            return;
        }

        if (e.ClickCount == 2 && IsInsideStageName(source))
        {
            if (!stage.IsLocked)
            {
                var stageId = stage.Id;
                FinishActiveStageRenameOnBlur();
                if (_viewModel.Stages.FirstOrDefault(item => item.Id == stageId) is { } fresh)
                {
                    BeginStageRename(fresh);
                }
            }

            e.Handled = true;
            return;
        }

        _stageDragStart = e.GetPosition(this);
        _stageDragCandidate = stage;
        _stageDragSource = element;
        element.CaptureMouse();
    }

    private void StageHeader_MouseMove(object sender, MouseEventArgs e)
    {
        if (_stageDragCandidate is null || _stageDragSource is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _stageDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _stageDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var stage = _stageDragCandidate;
        var source = _stageDragSource;
        _stageDragCandidate = null;
        _stageDragSource = null;
        source.ReleaseMouseCapture();

        CaptureStageHeaderSlots(stage);
        var columnGhost = TryBuildStageColumnGhost(stage);
        _dragGrabOffset = columnGhost?.GrabOffset ?? e.GetPosition(source);
        _dragAllowsDesktopDrop = false;
        ShowDragGhost(columnGhost?.Element ?? source);
        PlayStageLift(source, true);
        if (_stageDragIndex >= 0)
        {
            DimStageCells(_stageSlots[_stageDragIndex].Cells, true);
        }

        try
        {
            DragDrop.DoDragDrop(
                source,
                new DataObject(typeof(StageHeaderViewModel), stage),
                DragDropEffects.Move);
        }
        finally
        {
            PlayStageLift(source, false);
            EndDragGhost(source);
            EndStageDrag();
        }
    }

    private void StageHeader_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _stageDragCandidate = null;
        _stageDragSource = null;
        if (sender is FrameworkElement element)
        {
            element.ReleaseMouseCapture();
        }
    }

    private void StageHeader_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _stageDragCandidate = null;
        _stageDragSource = null;
    }

    /// <summary>拖起表头时记录每列位置：之后表头只会被 RenderTransform 平移，插入点判定始终基于原始布局，不会抖动。</summary>
    private void CaptureStageHeaderSlots(StageHeaderViewModel dragged)
    {
        _stageSlots.Clear();
        _stageDragIndex = -1;
        _stagePreviewSlot = -1;
        StageDropLayer.Children.Clear();
        _stageCaret = null;
        _stageCaretHalo = null;
        _stageDropChip = null;

        var cellsByStage = CollectStageCells();
        for (var i = 0; i < _viewModel.Stages.Count; i++)
        {
            var stage = _viewModel.Stages[i];
            if (StageHeaderStrip.ItemContainerGenerator.ContainerFromItem(stage) is not FrameworkElement container ||
                FindStageHeaderBorder(container) is not Border border ||
                border.ActualWidth <= 0)
            {
                continue;
            }

            var bounds = border.TransformToAncestor(StageHeaderStrip)
                .TransformBounds(new Rect(0, 0, border.ActualWidth, border.ActualHeight));
            var cells = cellsByStage.TryGetValue(stage.Id, out var list) ? list : [];
            _stageSlots.Add(new StageHeaderSlot(stage, border, bounds, cells));
            if (stage.Id == dragged.Id)
            {
                _stageDragIndex = _stageSlots.Count - 1;
            }
        }
    }

    /// <summary>按泳道阶段收集各单元格容器，供整列开缝和拖动快照使用。</summary>
    private Dictionary<long, List<Border>> CollectStageCells()
    {
        var map = new Dictionary<long, List<Border>>();
        foreach (var lane in _viewModel.Lanes)
        {
            if (LaneMatrix.ItemContainerGenerator.ContainerFromItem(lane) is not DependencyObject laneContainer)
            {
                continue;
            }

            foreach (var cell in lane.Cells)
            {
                var presenter = FindCellPresenter(laneContainer, cell);
                if (presenter is null || FindStageHeaderBorder(presenter) is not Border border)
                {
                    continue;
                }

                if (!map.TryGetValue(cell.StageId, out var list))
                {
                    map[cell.StageId] = list = [];
                }

                list.Add(border);
            }
        }

        return map;
    }

    private static DependencyObject? FindCellPresenter(DependencyObject root, StageCellViewModel cell)
    {
        if (root is ContentPresenter presenter && ReferenceEquals(presenter.Content, cell))
        {
            return presenter;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindCellPresenter(VisualTreeHelper.GetChild(root, i), cell) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void StageHeaderStrip_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(StageHeaderViewModel)) is not StageHeaderViewModel dragged ||
            dragged.IsLocked ||
            _stageSlots.Count == 0)
        {
            e.Effects = DragDropEffects.None;
            HideStagePreview();
            e.Handled = true;
            return;
        }

        ShowStagePreview(ResolveStageSlot(e.GetPosition(StageHeaderStrip).X));
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void StageHeaderStrip_Drop(object sender, DragEventArgs e)
    {
        HideStagePreview();
        if (e.Data.GetData(typeof(StageHeaderViewModel)) is not StageHeaderViewModel dragged ||
            dragged.IsLocked ||
            _stageSlots.Count == 0 ||
            _stageDragIndex < 0)
        {
            e.Handled = true;
            return;
        }

        var slot = ResolveStageSlot(e.GetPosition(StageHeaderStrip).X);
        if (slot != _stageDragIndex && slot != _stageDragIndex + 1)
        {
            var target = _stageSlots[Math.Min(slot, _stageSlots.Count - 1)].Stage;
            _viewModel.MoveStage(dragged.Id, target.Id, afterTarget: false);
            PlayStageLanding(dragged.Id);
        }

        e.Handled = true;
    }

    /// <summary>插入槽位：落在第 i 个表头中线左侧就插到它前面；待办/已完成固定在两端。</summary>
    private int ResolveStageSlot(double x)
    {
        var slot = _stageSlots.Count;
        for (var i = 0; i < _stageSlots.Count; i++)
        {
            var bounds = _stageSlots[i].Bounds;
            if (x < bounds.Left + bounds.Width / 2)
            {
                slot = i;
                break;
            }
        }

        return Math.Clamp(slot, 1, Math.Max(1, _stageSlots.Count - 1));
    }

    private void ShowStagePreview(int slot)
    {
        if (_stageSlots.Count == 0 || _stageDragIndex < 0)
        {
            return;
        }

        if (slot == _stageDragIndex || slot == _stageDragIndex + 1 || slot == _stagePreviewSlot)
        {
            if (slot == _stageDragIndex || slot == _stageDragIndex + 1)
            {
                HideStagePreview();
            }

            return;
        }

        _stagePreviewSlot = slot;
        var gap = _stageSlots[_stageDragIndex].Bounds.Width + 8;
        for (var i = 0; i < _stageSlots.Count; i++)
        {
            var dx = 0.0;
            if (slot < _stageDragIndex && i >= slot && i < _stageDragIndex)
            {
                dx = gap;
            }
            else if (slot > _stageDragIndex + 1 && i > _stageDragIndex && i < slot)
            {
                dx = -gap;
            }

            AnimateStageShift(_stageSlots[i].Border, dx);
            foreach (var cell in _stageSlots[i].Cells)
            {
                AnimateStageShift(cell, dx);
            }
        }

        var toLayer = StageHeaderStrip.TransformToAncestor(RootLayer);
        var first = toLayer.TransformBounds(_stageSlots[0].Bounds);
        var centerX = slot < _stageDragIndex
            ? toLayer.TransformBounds(_stageSlots[slot].Bounds).Left + gap / 2
            : toLayer.TransformBounds(_stageSlots[slot - 1].Bounds).Right - gap / 2;

        EnsureStagePreviewVisuals();
        Canvas.SetLeft(_stageCaret!, centerX - 3);
        Canvas.SetTop(_stageCaret!, first.Top - 3);
        _stageCaret!.Height = first.Height + 6;
        _stageCaret.Visibility = Visibility.Visible;

        Canvas.SetLeft(_stageCaretHalo!, centerX - 9);
        Canvas.SetTop(_stageCaretHalo!, first.Top - 8);
        _stageCaretHalo!.Height = first.Height + 16;
        _stageCaretHalo.Visibility = Visibility.Visible;

        _stageDropChip!.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var chipWidth = _stageDropChip.DesiredSize.Width;
        Canvas.SetLeft(_stageDropChip, Math.Clamp(centerX - chipWidth / 2, 4, Math.Max(4, StageDropLayer.ActualWidth - chipWidth - 4)));
        // 整列快照跟随鼠标时会盖住表头下方，把提示气泡放到表头上方
        Canvas.SetTop(_stageDropChip, Math.Max(2, first.Top - _stageDropChip.DesiredSize.Height - 6));
        _stageDropChip.Visibility = Visibility.Visible;
    }

    private void HideStagePreview()
    {
        if (_stagePreviewSlot < 0)
        {
            return;
        }

        _stagePreviewSlot = -1;
        if (_stageCaret is not null)
        {
            _stageCaret.Visibility = Visibility.Collapsed;
            _stageCaretHalo!.Visibility = Visibility.Collapsed;
            _stageDropChip!.Visibility = Visibility.Collapsed;
        }

        foreach (var slot in _stageSlots)
        {
            AnimateStageShift(slot.Border, 0);
            foreach (var cell in slot.Cells)
            {
                AnimateStageShift(cell, 0);
            }
        }
    }

    private static void AnimateStageShift(Border border, double offset)
    {
        if (border.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            border.RenderTransform = transform;
        }

        transform.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(offset, TimeSpan.FromMilliseconds(130))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private void EnsureStagePreviewVisuals()
    {
        if (_stageCaret is not null)
        {
            return;
        }

        var accent = (Brush)FindResource("AccentBrush");
        var accentColor = accent is SolidColorBrush solid ? solid.Color : Color.FromRgb(0x2F, 0x6F, 0xEB);

        _stageCaretHalo = new Border
        {
            Width = 18,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(0x2E, accentColor.R, accentColor.G, accentColor.B)),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };

        _stageCaret = new Border
        {
            Width = 6,
            CornerRadius = new CornerRadius(3),
            Background = accent,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect
            {
                Color = accentColor,
                BlurRadius = 12,
                ShadowDepth = 0,
                Opacity = 0.55,
            },
        };

        _stageDropChip = new Border
        {
            Background = accent,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(9, 3, 9, 3),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect
            {
                Color = accentColor,
                BlurRadius = 12,
                ShadowDepth = 2,
                Opacity = 0.35,
            },
            Child = new TextBlock
            {
                Text = "松手插到这里",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
            },
        };

        StageDropLayer.Children.Add(_stageCaretHalo);
        StageDropLayer.Children.Add(_stageCaret);
        StageDropLayer.Children.Add(_stageDropChip);
        _stageCaretHalo.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(620))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
    }

    private void PlayStageLift(FrameworkElement element, bool lifted)
    {
        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(lifted ? 0 : 1, TimeSpan.FromMilliseconds(lifted ? 110 : 140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    /// <summary>被拖动的那一列整体变淡，配合快照说明“整列已被拿起”。</summary>
    private static void DimStageCells(IReadOnlyList<Border> cells, bool dim)
    {
        if (cells.Count == 0)
        {
            return;
        }

        foreach (var cell in cells)
        {
            cell.BeginAnimation(
                UIElement.OpacityProperty,
                new DoubleAnimation(dim ? 0.25 : 1, TimeSpan.FromMilliseconds(dim ? 120 : 140))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
        }
    }

    private sealed record StageColumnGhost(FrameworkElement Element, Point GrabOffset);

    /// <summary>把整列泳道（表头 + 各泳道里的卡片）合成一张快照，拖动时整列跟随鼠标。</summary>
    private StageColumnGhost? TryBuildStageColumnGhost(StageHeaderViewModel stage)
    {
        if (Content is not Visual host || Content is not UIElement hostElement)
        {
            return null;
        }

        var slot = _stageSlots.FirstOrDefault(item => item.Stage.Id == stage.Id);
        if (slot is null)
        {
            return null;
        }

        var header = slot.Border
            .TransformToAncestor(host)
            .TransformBounds(new Rect(0, 0, slot.Border.ActualWidth, slot.Border.ActualHeight));
        var laneBottom = LaneScroll
            .TransformToAncestor(host)
            .TransformBounds(new Rect(0, 0, LaneScroll.ActualWidth, LaneScroll.ActualHeight))
            .Bottom;

        var rect = new Rect(header.Left, header.Top, slot.Bounds.Width + 8, laneBottom - header.Top);
        if (rect.Width < 8 || rect.Height < 16)
        {
            return null;
        }

        var dpi = VisualTreeHelper.GetDpi(host);
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(rect.Width * dpi.DpiScaleX));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(rect.Height * dpi.DpiScaleY));
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var brush = new VisualBrush(host)
            {
                Viewbox = rect,
                ViewboxUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.Fill,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
            };
            context.DrawRoundedRectangle(brush, null, new Rect(0, 0, rect.Width, rect.Height), 10, 10);
        }

        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();

        var element = new Border
        {
            Width = rect.Width,
            Height = rect.Height,
            Background = new ImageBrush(bitmap) { Stretch = Stretch.Fill },
        };
        element.Measure(new Size(rect.Width, rect.Height));
        element.Arrange(new Rect(0, 0, rect.Width, rect.Height));

        var cursor = GetCursorInWindow(hostElement);
        return new StageColumnGhost(element, new Point(cursor.X - rect.Left, cursor.Y - rect.Top));
    }

    private void EndStageDrag()
    {
        HideStagePreview();
        foreach (var slot in _stageSlots)
        {
            slot.Border.BeginAnimation(UIElement.OpacityProperty, null);
            slot.Border.Opacity = 1;
            slot.Border.RenderTransform = null;
            foreach (var cell in slot.Cells)
            {
                cell.BeginAnimation(UIElement.OpacityProperty, null);
                cell.Opacity = 1;
                cell.RenderTransform = null;
            }
        }

        _stageSlots.Clear();
        _stageDragIndex = -1;
    }

    /// <summary>松手重排后，新位置的表头轻轻弹一下，确认已经落位。</summary>
    private void PlayStageLanding(long stageId)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            var stage = _viewModel.Stages.FirstOrDefault(item => item.Id == stageId);
            if (stage is null ||
                StageHeaderStrip.ItemContainerGenerator.ContainerFromItem(stage) is not FrameworkElement container ||
                FindStageHeaderBorder(container) is not Border border)
            {
                return;
            }

            var scale = new ScaleTransform(1, 1);
            border.RenderTransformOrigin = new Point(0.5, 0.5);
            border.RenderTransform = scale;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var pop = TimeSpan.FromMilliseconds(220);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.12, 1, pop) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.12, 1, pop) { EasingFunction = ease });
        }));
    }

    private static Border? FindStageHeaderBorder(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Border border)
            {
                return border;
            }

            if (FindStageHeaderBorder(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private sealed record StageHeaderSlot(StageHeaderViewModel Stage, Border Border, Rect Bounds, List<Border> Cells);


    private void StageCell_DragOver(object sender, DragEventArgs e)
    {
        var accepts = e.Data.GetDataPresent(typeof(TaskCardViewModel));
        e.Effects = accepts ? DragDropEffects.Move : DragDropEffects.None;
        if (sender is FrameworkElement { DataContext: StageCellViewModel cell })
        {
            cell.IsDropTarget = accepts;
        }

        e.Handled = true;
    }

    private void StageCell_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StageCellViewModel cell })
        {
            cell.IsDropTarget = false;
        }
    }

    private void StageCell_Drop(object sender, DragEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: StageCellViewModel target })
        {
            return;
        }

        target.IsDropTarget = false;
        if (e.Data.GetData(typeof(TaskCardViewModel)) is not TaskCardViewModel task)
        {
            return;
        }

        e.Handled = true;
        if (task.LaneId == target.LaneId && task.StageId == target.StageId)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() =>
            {
                string? reason = null;
                if (target.RequiresReason)
                {
                    var prompt = ChangeNoteWindow.ForStage(task.StageName, target.StageName);
                    prompt.Owner = this;
                    if (prompt.ShowDialog() != true)
                    {
                        return;
                    }

                    reason = prompt.Note.Length == 0 ? null : prompt.Note;
                }

                _settleTaskId = task.Id;
                _viewModel.MoveTask(task, target, reason);
            }));
    }

    private void OpenEditor(TaskCardViewModel task)
    {
        // 同一任务只允许一个编辑器实例，避免双开互相覆盖改动
        if (_openEditors.TryGetValue(task.Id, out var existing))
        {
            BringToFront(existing);
            return;
        }

        var editor = new TaskEditorWindow(_viewModel, task);
        _openEditors[task.Id] = editor;
        editor.Closed += (_, _) =>
        {
            _openEditors.Remove(task.Id);
            if (editor.Deleted)
            {
                _viewModel.DeleteTask(task);
                return;
            }

            // 编辑期间可能补充过流程记录，统一刷新一次
            _viewModel.Reload();
        };
        editor.Saved += edit => _viewModel.UpdateTask(task, edit);
        editor.ProgressRequested += OpenProgressWindow;

        ShowEditorWindow(editor);
    }

    /// <summary>
    /// 泳道“添加任务”直接打开空白详情：填写主题才创建，空主题关闭不留记录。
    /// </summary>
    private void OpenNewTaskEditor(long laneId, long stageId)
    {
        var editor = TaskEditorWindow.CreateNew(_viewModel, laneId, stageId);
        string? registeredId = null;

        editor.Created += created =>
        {
            registeredId = created.Id;
            _openEditors[created.Id] = editor;
        };
        editor.Saved += edit =>
        {
            if (editor.CreatedTask is { } created)
            {
                _viewModel.UpdateTask(created, edit);
            }
        };
        editor.Closed += (_, _) =>
        {
            if (registeredId is not null)
            {
                _openEditors.Remove(registeredId);
            }

            if (editor.CreatedTask is { } created && editor.Deleted)
            {
                _viewModel.DeleteTask(created);
                return;
            }

            // 新建过程中可能已落库或补充过流程记录，关闭后统一刷新
            _viewModel.Reload();
        };
        editor.ProgressRequested += OpenProgressWindow;

        ShowEditorWindow(editor);
    }

    private void OpenProgressWindow(string taskId)
    {
        if (_openProgressWindows.TryGetValue(taskId, out var existing))
        {
            BringToFront(existing);
            return;
        }

        var current = _viewModel.FindTask(taskId);
        if (current is null)
        {
            return;
        }

        var window = new TaskProgressWindow(_viewModel, current);
        _openProgressWindows[taskId] = window;
        window.Closed += (_, _) => _openProgressWindows.Remove(taskId);
        if (IsVisible)
        {
            window.Owner = this;
        }

        window.Show();
        BringToFront(window);
    }

    private void CellScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scroll)
        {
            return;
        }

        var atEdge = e.Delta > 0
            ? scroll.VerticalOffset <= 0.5
            : scroll.VerticalOffset >= scroll.ScrollableHeight - 0.5;
        if (!atEdge)
        {
            return;
        }

        // 单元格内容已滚到边界或无需滚动时，把滚轮交还给外层泳道滚动
        e.Handled = true;
        if (VisualTreeHelper.GetParent(scroll) is UIElement parent)
        {
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent
            });
        }
    }

    private void ShowEditorWindow(TaskEditorWindow editor)
    {
        // 编辑器独立于主看板存在：不阻塞其他窗口，可同时打开多个任务的详情
        var cascadable = editor.WindowStartupLocation != WindowStartupLocation.Manual;
        if (IsVisible)
        {
            editor.Owner = this;
        }
        else if (editor.WindowStartupLocation == WindowStartupLocation.CenterOwner)
        {
            editor.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        editor.Show();
        if (cascadable && _openEditors.Count > 1)
        {
            Cascade(editor, (_openEditors.Count - 1) % 6);
        }

        BringToFront(editor);
    }

    private static void Cascade(Window window, int step)
    {
        if (step <= 0)
        {
            return;
        }

        var work = SystemParameters.WorkArea;
        const double offset = 28;
        window.Left = Math.Clamp(
            window.Left + step * offset,
            work.Left,
            Math.Max(work.Left, work.Right - window.Width));
        window.Top = Math.Clamp(
            window.Top + step * offset,
            work.Top,
            Math.Max(work.Top, work.Bottom - window.Height));
    }

    private static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        var handle = new WindowInteropHelper(window).Handle;
        // 像常用软件一样：靠激活走到前排，而不是长期占着置顶层
        NativeMethods.SetTopMost(handle, false);
        window.Activate();
        if (handle != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(handle);
        }
    }

    public void OpenNewTask() => OpenNewTaskEditor(0, 0);

    public void OpenEditorById(string taskId)
    {
        var task = _viewModel.Lanes
            .SelectMany(lane => lane.Cells)
            .SelectMany(cell => cell.Tasks)
            .FirstOrDefault(card => card.Id == taskId)
            ?? _viewModel.FindTask(taskId);
        if (task is not null)
        {
            OpenEditor(task);
        }
    }

    private void UrgentItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            OpenEditorById(id);
        }
    }

    private void DueItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            OpenEditorById(id);
        }
    }

    private void RecordItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            OpenEditorById(id);
        }
    }

    private void CalendarPrev_Click(object sender, RoutedEventArgs e) => _viewModel?.ShiftCalendarMonth(-1);

    private void CalendarNext_Click(object sender, RoutedEventArgs e) => _viewModel?.ShiftCalendarMonth(1);

    private void CalendarToday_Click(object sender, RoutedEventArgs e) => _viewModel?.GoCalendarToday();

    private void CalendarDay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DateTime date })
        {
            _viewModel?.SelectCalendarDate(date);
        }
    }

    private void CalendarTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            OpenEditorById(id);
        }
    }

    private void RecordFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        // XAML 里 IsSelected="True" 会在 InitializeComponent 期间触发，此时 ViewModel 尚未注入
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.SetRecordKindFilter((RecordKindBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "all");
        _viewModel.SetRecordTaskFilter(RecordTaskBox.SelectedValue as string ?? "");
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DataPathText.Text);
        }
        catch (Exception exception)
        {
            MessageBox.Show($"复制失败：{exception.Message}", "小浮标", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CopyFeedbackEmail_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_feedbackEmail))
        {
            return;
        }

        try
        {
            Clipboard.SetText(_feedbackEmail);
            UiHint.ShowInfo(this, $"已复制邮箱：{_feedbackEmail}");
        }
        catch (Exception exception)
        {
            MessageBox.Show($"复制失败：{exception.Message}", "小浮标", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CopyBilibiliAccount_Click(object sender, RoutedEventArgs e)
    {
        const string account = "八卦大师兄";
        try
        {
            Clipboard.SetText(account);
            UiHint.ShowInfo(this, $"已复制 Bilibili 账号：{account}");
        }
        catch (Exception exception)
        {
            MessageBox.Show($"复制失败：{exception.Message}", "小浮标", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ApplyHelpTips()
    {
        BoardHelpTips.ItemsSource = RemoteContent.HelpTips;
    }

    private void ApplyTicker(IReadOnlyList<string> lines)
    {
        _tickerLines = lines.Count > 0 ? lines : RemoteContent.Default.Ticker;
        _tickerIndex = 0;
        _tickerSwitching = false;
        TickerTextBlock.BeginAnimation(OpacityProperty, null);
        TickerTextTransform.BeginAnimation(TranslateTransform.YProperty, null);
        TickerTextBlock.Opacity = 1;
        TickerTextTransform.Y = 0;
        RenderTickerText();
        RebuildTickerDots();
        RestartTickerTimer();
    }

    private void RenderTickerText()
    {
        if (_tickerLines.Count == 0)
        {
            return;
        }

        var index = Math.Clamp(_tickerIndex, 0, _tickerLines.Count - 1);
        _tickerIndex = index;
        var text = _tickerLines[index];
        TickerTextBlock.Text = text;
        TickerTextBlock.ToolTip = text;
        UpdateTickerDots();
    }

    private void RebuildTickerDots()
    {
        TickerDots.Children.Clear();
        if (BoardTicker.Resources["TickerDotButton"] is not Style dotStyle)
        {
            return;
        }

        for (var i = 0; i < _tickerLines.Count; i++)
        {
            var dot = new Button
            {
                Style = dotStyle,
                Tag = i,
                ToolTip = $"查看第 {i + 1} 条提示"
            };
            dot.Click += TickerDot_Click;
            TickerDots.Children.Add(dot);
        }

        UpdateTickerDots();
    }

    private void UpdateTickerDots()
    {
        for (var i = 0; i < TickerDots.Children.Count; i++)
        {
            if (TickerDots.Children[i] is not Button dot)
            {
                continue;
            }

            var active = i == _tickerIndex;
            dot.Width = active ? 14 : 5;
            dot.SetResourceReference(BackgroundProperty, active ? "AccentBrush" : "TrackBrush");
        }
    }

    private void RestartTickerTimer()
    {
        _tickerTimer.Stop();
        if (_tickerLines.Count > 1)
        {
            _tickerTimer.Start();
        }
    }

    private void TickerTimer_Tick(object? sender, EventArgs e)
    {
        if (_tickerSwitching || _tickerLines.Count <= 1)
        {
            return;
        }

        SelectTicker((_tickerIndex + 1) % _tickerLines.Count, animate: true);
    }

    private void TickerDot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index })
        {
            SelectTicker(index, animate: false);
        }
    }

    private void SelectTicker(int index, bool animate)
    {
        if (_tickerLines.Count == 0 || index < 0 || index >= _tickerLines.Count || index == _tickerIndex)
        {
            return;
        }

        if (_tickerSwitching)
        {
            if (animate)
            {
                return;
            }

            TickerTextBlock.BeginAnimation(OpacityProperty, null);
            TickerTextTransform.BeginAnimation(TranslateTransform.YProperty, null);
            _tickerSwitching = false;
        }

        if (!animate)
        {
            _tickerIndex = index;
            TickerTextBlock.Opacity = 1;
            TickerTextTransform.Y = 0;
            RenderTickerText();
            RestartTickerTimer();
            return;
        }

        _tickerSwitching = true;
        _tickerTimer.Stop();
        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(TickerFadeMilliseconds))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        var slideOut = new DoubleAnimation(0, -7, TimeSpan.FromMilliseconds(TickerFadeMilliseconds))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (_tickerLines.Count == 0)
            {
                _tickerSwitching = false;
                return;
            }

            _tickerIndex = Math.Clamp(index, 0, _tickerLines.Count - 1);
            TickerTextBlock.BeginAnimation(OpacityProperty, null);
            TickerTextTransform.BeginAnimation(TranslateTransform.YProperty, null);
            TickerTextBlock.Opacity = 0;
            TickerTextTransform.Y = 7;
            RenderTickerText();
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(TickerSlideMilliseconds))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            var slideIn = new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(TickerSlideMilliseconds))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            fadeIn.Completed += (_, _) =>
            {
                _tickerSwitching = false;
                TickerTextBlock.Opacity = 1;
                TickerTextTransform.Y = 0;
                RestartTickerTimer();
            };
            TickerTextBlock.BeginAnimation(OpacityProperty, fadeIn);
            TickerTextTransform.BeginAnimation(TranslateTransform.YProperty, slideIn);
        };
        TickerTextBlock.BeginAnimation(OpacityProperty, fadeOut);
        TickerTextTransform.BeginAnimation(TranslateTransform.YProperty, slideOut);
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updateBusy)
        {
            return;
        }

        _updateDialog?.Close();
        _updateBusy = true;
        _updateLaunching = false;
        _updateCancellation = new CancellationTokenSource();
        CheckUpdateButton.IsEnabled = false;
        UpdateProgressBar.Value = 0;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        SetUpdateStatus("正在检查更新…", error: false);

        try
        {
            var manifest = await UpdateService.CheckAsync(_updateCancellation.Token);
            if (!UpdateService.IsNewer(manifest.Version, UpdateService.CurrentVersion))
            {
                SetUpdateStatus($"已是最新版本（{UpdateService.CurrentVersion}）", error: false);
                return;
            }

            SetUpdateStatus($"发现新版本 {manifest.Version}，正在下载…", error: false);
            UpdateProgressBar.Visibility = Visibility.Visible;
            var progress = new Progress<double>(value =>
                UpdateProgressBar.Value = Math.Round(value * 100));
            var setupPath = await DownloadUpdateAsync(
                manifest, progress, _updateCancellation.Token);

            SetUpdateStatus("正在安装，应用即将重启…", error: false);
            UpdateService.LaunchInstaller(setupPath);
            _updateLaunching = true;
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            SetUpdateStatus("已取消更新。", error: false);
        }
        catch (UpdateException error)
        {
            SetUpdateStatus("更新失败", error: true);
            ShowUpdateError(error.Message, error);
        }
        catch (Exception error)
        {
            const string message = "检查更新失败，请确认网络后重试。";
            SetUpdateStatus("更新失败", error: true);
            ShowUpdateError(message, error);
        }
        finally
        {
            _updateCancellation?.Dispose();
            _updateCancellation = null;
            if (!_updateLaunching)
            {
                _updateBusy = false;
                CheckUpdateButton.IsEnabled = true;
            }
        }
    }

    private void SetUpdateStatus(string text, bool error)
    {
        UpdateStatusText.Text = text;
        UpdateStatusText.Foreground = error
            ? (Brush)FindResource("DangerBrush")
            : (Brush)FindResource("MutedBrush");
    }

    private void ShowUpdateError(string message, Exception? error, Window? owner = null)
    {
        var dialog = new ErrorDialog(message, error);
        var ownerWindow = owner ?? this;
        if (ownerWindow.IsVisible)
        {
            dialog.Owner = ownerWindow;
        }

        dialog.ShowDialog();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出数据",
            Filter = "JSON 文件 (*.json)|*.json",
            FileName = $"buoy-{DateTime.Now:yyyy-MM-dd}.json",
            DefaultExt = ".json"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            _viewModel.ExportData(dialog.FileName);
            MessageBox.Show("已导出 JSON 数据。", "小浮标", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show($"导出失败：{exception.Message}", "小浮标", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void LaneRename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || FindLaneRowRoot(button) is not { } root)
        {
            return;
        }

        if (root.FindName("LaneViewRow") is DockPanel view)
        {
            view.Visibility = Visibility.Collapsed;
        }

        if (root.FindName("LaneEditRow") is DockPanel edit)
        {
            edit.Visibility = Visibility.Visible;
        }

        if (root.FindName("LaneNameBox") is TextBox box)
        {
            box.Tag = null;
            box.Focus();
            box.SelectAll();
        }
    }

    private void LaneNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            CommitLaneRename(box);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            box.Tag = "done";
            RestoreLaneRow(box);
            e.Handled = true;
        }
    }

    private void LaneNameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            CommitLaneRename(box);
        }
    }

    private void CommitLaneRename(TextBox box)
    {
        if (box.Tag as string == "done")
        {
            return;
        }

        box.Tag = "done";
        if (box.DataContext is not LaneRowViewModel lane)
        {
            return;
        }

        var name = box.Text.Trim();
        if (name.Length > 0 && name != lane.LaneName)
        {
            _viewModel.RenameLane(lane.Id, name);
        }
        else
        {
            RestoreLaneRow(box);
        }
    }

    private void RestoreLaneRow(TextBox box)
    {
        if (FindLaneRowRoot(box) is not { } root)
        {
            return;
        }

        if (root.FindName("LaneEditRow") is DockPanel edit)
        {
            edit.Visibility = Visibility.Collapsed;
        }

        if (root.FindName("LaneViewRow") is DockPanel view)
        {
            view.Visibility = Visibility.Visible;
        }
    }

    private static FrameworkElement? FindLaneRowRoot(FrameworkElement element)
    {
        FrameworkElement? current = element;
        while (current is not null)
        {
            if (current.Tag as string == "laneRow")
            {
                return current;
            }

            current = System.Windows.Media.VisualTreeHelper.GetParent(current) as FrameworkElement;
        }

        return null;
    }
}
