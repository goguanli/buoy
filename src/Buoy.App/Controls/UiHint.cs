using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace Buoy.App.Controls;

/// <summary>
/// 表单校验提示：出错字段红色描边（就地标位）+ 窗口底部居中 toast 提示框。
/// 替代旧式「窗口底部一行小红字」——错误原因既能定位到字段，也足够显眼。
/// </summary>
public static class UiHint
{
    private const string ToastTextPrefix = "⚠ ";
    private static readonly TimeSpan ToastDuration = TimeSpan.FromSeconds(3.5);
    private static readonly Dictionary<Window, ToastHost> Toasts = [];

    /// <summary>标记出错字段（红框）并弹出 toast。</summary>
    public static void ShowError(FrameworkElement anchor, string message)
    {
        if (anchor is null)
        {
            return;
        }

        AttachOutline(anchor);
        var window = Window.GetWindow(anchor);
        if (window is null)
        {
            return;
        }

        if (!Toasts.TryGetValue(window, out var host))
        {
            host = new ToastHost(window);
            Toasts[window] = host;
        }

        host.Show(message, ToastTextPrefix);
    }

    /// <summary>操作成功/结果提示（不带警告符号），用于归档、恢复等即时反馈。</summary>
    public static void ShowInfo(FrameworkElement anchor, string message)
    {
        var window = Window.GetWindow(anchor);
        if (window is null)
        {
            return;
        }

        if (!Toasts.TryGetValue(window, out var host))
        {
            host = new ToastHost(window);
            Toasts[window] = host;
        }

        host.Show(message, "✓ ");
    }

    /// <summary>清除窗口内全部错误红框并隐藏 toast。</summary>
    public static void ClearErrors(Window? window)
    {
        if (window is null)
        {
            return;
        }

        ClearOutlines(window);
        if (Toasts.TryGetValue(window, out var host))
        {
            host.Hide();
        }
    }

    // ===== 红框 =====

    private static void AttachOutline(FrameworkElement anchor)
    {
        ClearOutline(anchor);
        var layer = AdornerLayer.GetAdornerLayer(anchor);
        if (layer is null)
        {
            return;
        }

        var adorner = new ErrorOutlineAdorner(anchor);
        AdornerProperties.SetErrorAdorner(anchor, adorner);
        layer.Add(adorner);
        // 控件尺寸变化（如 ComboBox 展开收起）时重绘描边
        anchor.SizeChanged -= OnAnchorSizeChanged;
        anchor.SizeChanged += OnAnchorSizeChanged;
    }

    private static void ClearOutline(FrameworkElement anchor)
    {
        if (AdornerProperties.GetErrorAdorner(anchor) is not { } existing)
        {
            return;
        }

        AdornerProperties.SetErrorAdorner(anchor, null);
        anchor.SizeChanged -= OnAnchorSizeChanged;
        var layer = AdornerLayer.GetAdornerLayer(anchor);
        layer?.Remove(existing);
    }

    private static void ClearOutlines(Window window)
    {
        ClearOutlines(window, window);
    }

    private static void ClearOutlines(DependencyObject root, Window window)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { } element)
            {
                ClearOutline(element);
            }

            ClearOutlines(child, window);
        }
    }

    private static void OnAnchorSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement { } element
            && AdornerProperties.GetErrorAdorner(element) is { } adorner)
        {
            adorner.InvalidateVisual();
        }
    }

    // ===== 附加属性：记住元素当前的红框 Adorner =====

    private static class AdornerProperties
    {
        public static readonly DependencyProperty ErrorAdornerProperty = DependencyProperty.RegisterAttached(
            "ErrorAdornerInternal",
            typeof(ErrorOutlineAdorner),
            typeof(AdornerProperties),
            new PropertyMetadata(null));

        public static ErrorOutlineAdorner? GetErrorAdorner(DependencyObject obj) =>
            (ErrorOutlineAdorner?)obj.GetValue(ErrorAdornerProperty);

        public static void SetErrorAdorner(DependencyObject obj, ErrorOutlineAdorner? value) =>
            obj.SetValue(ErrorAdornerProperty, value);
    }

    // ===== toast =====

    private sealed class ToastHost
    {
        private readonly Popup _popup;
        private readonly TextBlock _text;
        private readonly DispatcherTimer _timer = new() { Interval = ToastDuration };

        public ToastHost(Window window)
        {
            _text = new TextBlock
            {
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Margin = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var content = new Border
            {
                Background = Freeze("#E61B2430"),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(14, 8, 14, 8),
                IsHitTestVisible = false,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _text } }
            };

            _popup = new Popup
            {
                PlacementTarget = window,
                // 以窗口左上角为原点偏移到底部居中（Placement=Bottom 会落到窗口外）
                Placement = PlacementMode.RelativePoint,
                StaysOpen = true,
                AllowsTransparency = true,
                IsHitTestVisible = false,
                Child = content,
                Tag = window
            };

            _popup.Opened += (_, _) => CenterHorizontally();
            window.LocationChanged += (_, _) => CenterHorizontally();
            window.SizeChanged += (_, _) => CenterHorizontally();
            window.Closed += (_, _) =>
            {
                _timer.Stop();
                _popup.IsOpen = false;
                Toasts.Remove(window);
            };

            _timer.Tick += (_, _) => Hide();
        }

        public void Show(string message, string prefix)
        {
            _text.Text = prefix + message;
            _popup.IsOpen = true;
            _timer.Stop();
            _timer.Start();
        }

        public void Hide()
        {
            _timer.Stop();
            _popup.IsOpen = false;
        }

        private void CenterHorizontally()
        {
            if (_popup.Child is FrameworkElement child && _popup.PlacementTarget is Window window)
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                _popup.HorizontalOffset =
                    Math.Max(8, (window.ActualWidth - child.DesiredSize.Width) / 2);
                _popup.VerticalOffset = window.ActualHeight - 58;
            }
        }
    }

    private static Brush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
