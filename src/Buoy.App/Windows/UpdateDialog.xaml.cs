using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.App.Services;

namespace Buoy.App.Windows;

public partial class UpdateDialog : Window
{
    private bool _downloading;
    private bool _installing;
    private bool _allowClose;

    public UpdateDialog(UpdateManifest manifest)
    {
        InitializeComponent();
        Title = $"小浮标更新 {manifest.Version}";
        PackTitleText.Text = $"小浮标 {manifest.Version}";
        MetaText.Text = $"当前版本 {UpdateService.CurrentVersion} · 更新后会重启应用";
        HintText.Text = $"「跳过此版本」后，下次启动不再提醒 {manifest.Version}；有新版本时仍会提醒。";
    }

    public event EventHandler? UpdateRequested;

    public event EventHandler? SkipRequested;

    public event EventHandler? CancelRequested;

    public void ShowDownloading()
    {
        _downloading = true;
        _installing = false;
        _allowClose = false;
        StatusPanel.Visibility = Visibility.Visible;
        StatusText.Text = "正在下载更新…";
        StatusText.Foreground = (Brush)FindResource("MutedBrush");
        StatusPctText.Text = "0%";
        StatusPctText.Foreground = (Brush)FindResource("AccentTextBrush");
        StatusPctText.Visibility = Visibility.Visible;
        UpdateProgressBar.Foreground = (Brush)FindResource("AccentBrush");
        UpdateProgressBar.Value = 0;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateButton.Content = "正在下载…";
        UpdateButton.IsEnabled = false;
        SkipButton.IsEnabled = false;
        LaterButton.Content = "取消下载";
        LaterButton.IsEnabled = true;
    }

    public void SetProgress(double percent)
    {
        var value = Math.Clamp(percent, 0, 100);
        UpdateProgressBar.Value = value;
        StatusPctText.Text = $"{(int)Math.Round(value)}%";
    }

    public void ShowInstalling()
    {
        _downloading = false;
        _installing = true;
        _allowClose = true;
        StatusPanel.Visibility = Visibility.Visible;
        StatusText.Text = "正在安装，应用即将重启…";
        StatusText.Foreground = (Brush)FindResource("MutedBrush");
        StatusPctText.Text = "100%";
        StatusPctText.Foreground = (Brush)FindResource("AccentTextBrush");
        StatusPctText.Visibility = Visibility.Visible;
        UpdateProgressBar.Value = 100;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateButton.Content = "正在安装…";
        UpdateButton.IsEnabled = false;
        SkipButton.IsEnabled = false;
        LaterButton.Content = "稍后提醒";
        LaterButton.IsEnabled = false;
    }

    public void EndDownload(bool cancelled, bool failed = false)
    {
        _downloading = false;
        _installing = false;
        StatusPanel.Visibility = Visibility.Visible;
        StatusPctText.Visibility = Visibility.Collapsed;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        if (cancelled)
        {
            StatusText.Text = "已取消更新。";
            StatusText.Foreground = (Brush)FindResource("MutedBrush");
        }
        else if (failed)
        {
            StatusText.Text = "更新失败，可重试。";
            StatusText.Foreground = (Brush)FindResource("DangerBrush");
        }
        else
        {
            StatusPanel.Visibility = Visibility.Collapsed;
        }

        UpdateButton.Content = "立即更新";
        UpdateButton.IsEnabled = true;
        SkipButton.IsEnabled = true;
        LaterButton.Content = "稍后提醒";
        LaterButton.IsEnabled = true;
    }

    public void CloseForExit()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_downloading && !_allowClose)
        {
            e.Cancel = true;
            CancelRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        base.OnClosing(e);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            RequestClose();
            e.Handled = true;
        }
    }

    private void RequestClose()
    {
        if (_downloading)
        {
            CancelRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (_installing)
        {
            return;
        }

        Close();
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_downloading || _installing)
        {
            return;
        }

        UpdateRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_downloading || _installing)
        {
            return;
        }

        SkipRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Later_Click(object sender, RoutedEventArgs e) => RequestClose();

    private void Close_Click(object sender, RoutedEventArgs e) => RequestClose();
}
