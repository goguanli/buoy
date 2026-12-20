using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Buoy.App.Controls;

namespace Buoy.App.Windows;

/// <summary>拖动任务卡经过桌面时跟随光标的整卡快照浮层：不显示提示文字，不激活、不挡鼠标。</summary>
public partial class DesktopDropHintWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int value);

    public DesktopDropHintWindow()
    {
        InitializeComponent();
    }

    public void ShowAt(Point screenPoint, DragGhostAdorner? ghost, Point grabOffset)
    {
        if (ghost is null)
        {
            HideHint();
            return;
        }

        var firstShow = !IsVisible;
        CardImage.Source = ghost.GhostImage;
        CardImage.Width = ghost.GhostWidth;
        CardImage.Height = ghost.GhostHeight;

        if (firstShow)
        {
            Show();
        }

        UpdateLayout();
        var width = ActualWidth > 0 ? ActualWidth : ghost.GhostWidth;
        var height = ActualHeight > 0 ? ActualHeight : ghost.GhostHeight;
        var left = SystemParameters.VirtualScreenLeft;
        var top = SystemParameters.VirtualScreenTop;
        var right = left + SystemParameters.VirtualScreenWidth;
        var bottom = top + SystemParameters.VirtualScreenHeight;

        var origin = CardImage.TranslatePoint(new Point(0, 0), this);
        var targetLeft = screenPoint.X - grabOffset.X - DragGhostAdorner.ShadowPad - origin.X;
        var targetTop = screenPoint.Y - grabOffset.Y - DragGhostAdorner.ShadowPad - origin.Y;

        Left = Math.Clamp(targetLeft, left + 4, Math.Max(left + 4, right - width - 4));
        Top = Math.Clamp(targetTop, top + 4, Math.Max(top + 4, bottom - height - 4));

        if (firstShow)
        {
            PlayPopIn();
        }
    }

    public void HideHint()
    {
        if (!IsVisible)
        {
            return;
        }

        Root.BeginAnimation(OpacityProperty, null);
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
        Root.Opacity = 1;
        RootScale.ScaleX = 1;
        RootScale.ScaleY = 1;
        Hide();
    }

    private void PlayPopIn()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(130);
        Root.BeginAnimation(OpacityProperty, null);
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
        Root.Opacity = 0;
        RootScale.ScaleX = 0.94;
        RootScale.ScaleY = 0.94;
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)) { EasingFunction = ease });
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1, duration) { EasingFunction = ease });
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, duration) { EasingFunction = ease });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLong32(handle, GwlExStyle);
        SetWindowLong32(handle, GwlExStyle, style | WsExToolWindow | WsExNoActivate | WsExTransparent);
    }
}
