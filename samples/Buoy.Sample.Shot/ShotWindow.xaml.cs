using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Drawing = System.Drawing;

namespace Buoy.Sample.Shot;

public partial class ShotWindow : Window
{
    private const double MinSize = 6;

    private Point _dragStart;
    private bool _dragging;
    private Rect _selection;
    private bool _hasSelection;
    private bool _finalizing;
    private IntPtr _hwnd;
    private Drawing.Bitmap? _snapshot;
    private ShotEditorView? _editor;

    public ShotWindow()
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = Math.Max(1, SystemParameters.VirtualScreenWidth);
        Height = Math.Max(1, SystemParameters.VirtualScreenHeight);

        _snapshot = CaptureDesktop();
        if (_snapshot is not null)
        {
            try
            {
                ScreenImage.Source = ShotBitmap.ToBitmapSource(_snapshot);
            }
            catch (Exception)
            {
                _snapshot.Dispose();
                _snapshot = null;
            }
        }

        Closed += (_, _) =>
        {
            _editor?.Dispose();
            _editor = null;
            _snapshot?.Dispose();
            _snapshot = null;
        };
        Loaded += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            UpdateSelectionVisual();
            Activate();
            Focus();
        };
        SizeChanged += (_, _) =>
        {
            if (_editor is not null)
            {
                return;
            }

            if (_hasSelection || _dragging)
            {
                _dragging = false;
                ResetSelection();
            }
            else
            {
                UpdateSelectionVisual();
            }
        };
    }

    private void Root_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Close();
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var point = Clamp(e.GetPosition(Root));

        if (e.ClickCount >= 2)
        {
            _dragging = false;
            SelectLayer.ReleaseMouseCapture();
            _hasSelection = true;
            _selection = new Rect(0, 0, ActualWidth, ActualHeight);
            UpdateSelectionVisual();
            ConfirmSelection();
            e.Handled = true;
            return;
        }

        _dragging = true;
        _dragStart = point;
        _hasSelection = true;
        _selection = new Rect(point, point);
        SelectLayer.CaptureMouse();
        UpdateSelectionVisual();
        e.Handled = true;
    }

    private void Root_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _selection = Normalize(_dragStart, Clamp(e.GetPosition(Root)));
        UpdateSelectionVisual();
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        SelectLayer.ReleaseMouseCapture();

        if (!_hasSelection || _selection.Width < MinSize || _selection.Height < MinSize)
        {
            ResetSelection();
            return;
        }

        UpdateSelectionVisual();
        ConfirmSelection();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_editor is not null)
        {
            _editor.HandleKeyDown(e);
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void ConfirmSelection()
    {
        if (_finalizing || !_hasSelection || _selection.Width < MinSize || _selection.Height < MinSize)
        {
            return;
        }

        if (_snapshot is not null)
        {
            _finalizing = true;
            var selection = _selection;
            var bitmap = CaptureFromSnapshot(selection);
            if (bitmap is null)
            {
                FailFinalize();
                return;
            }

            OpenEditor(bitmap, selection);
            return;
        }

        _ = FinalizeAsync();
    }

    private async Task FinalizeAsync()
    {
        if (_finalizing)
        {
            return;
        }

        _finalizing = true;
        var selection = _selection;

        Hide();
        await Task.Delay(120);

        var bitmap = CaptureLive(selection);
        if (bitmap is null)
        {
            FailFinalize();
            return;
        }

        OpenEditor(bitmap, selection);
    }

    private void FailFinalize()
    {
        _finalizing = false;
        if (!IsVisible)
        {
            Show();
        }

        Activate();
        HintText.Text = "截图失败，请重新框选";
        ResetSelection();
    }

    private void OpenEditor(Drawing.Bitmap bitmap, Rect selection)
    {
        var fullSnapshot = ScreenImage.Source as System.Windows.Media.Imaging.BitmapSource;
        _editor = new ShotEditorView(bitmap, fullSnapshot, selection, Close);
        SelectLayer.Visibility = Visibility.Collapsed;
        Root.Children.Add(_editor);
        Title = "截图编辑";
        if (!IsVisible)
        {
            Show();
        }

        Activate();
    }

    private static Drawing.Bitmap? CaptureDesktop()
    {
        try
        {
            var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            if (screen.Width <= 0 || screen.Height <= 0)
            {
                return null;
            }

            var bitmap = new Drawing.Bitmap(
                screen.Width,
                screen.Height,
                Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var graphics = Drawing.Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(
                screen.Left,
                screen.Top,
                0,
                0,
                new Drawing.Size(screen.Width, screen.Height),
                Drawing.CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private Drawing.Bitmap? CaptureFromSnapshot(Rect selection)
    {
        var snapshot = _snapshot;
        if (snapshot is null || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return null;
        }

        try
        {
            var scaleX = snapshot.Width / ActualWidth;
            var scaleY = snapshot.Height / ActualHeight;
            var left = Math.Clamp((int)Math.Floor(selection.Left * scaleX), 0, snapshot.Width - 1);
            var top = Math.Clamp((int)Math.Floor(selection.Top * scaleY), 0, snapshot.Height - 1);
            var right = Math.Clamp((int)Math.Ceiling(selection.Right * scaleX), left + 1, snapshot.Width);
            var bottom = Math.Clamp((int)Math.Ceiling(selection.Bottom * scaleY), top + 1, snapshot.Height);
            var crop = new Drawing.Rectangle(left, top, right - left, bottom - top);
            return snapshot.Clone(crop, Drawing.Imaging.PixelFormat.Format32bppArgb) as Drawing.Bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private Drawing.Bitmap? CaptureLive(Rect selection)
    {
        try
        {
            if (_hwnd == IntPtr.Zero || !GetWindowRect(_hwnd, out var windowRect))
            {
                return null;
            }

            var dpi = VisualTreeHelper.GetDpi(this);
            var x = windowRect.Left + (int)Math.Round(selection.X * dpi.DpiScaleX);
            var y = windowRect.Top + (int)Math.Round(selection.Y * dpi.DpiScaleY);
            var width = Math.Max(1, (int)Math.Round(selection.Width * dpi.DpiScaleX));
            var height = Math.Max(1, (int)Math.Round(selection.Height * dpi.DpiScaleY));

            var bitmap = new Drawing.Bitmap(width, height, Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var graphics = Drawing.Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(
                x,
                y,
                0,
                0,
                new Drawing.Size(width, height),
                Drawing.CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private Point Clamp(Point point) => new(
        Math.Min(Math.Max(0, point.X), Math.Max(0, ActualWidth)),
        Math.Min(Math.Max(0, point.Y), Math.Max(0, ActualHeight)));

    private static Rect Normalize(Point a, Point b) => new(
        Math.Min(a.X, b.X),
        Math.Min(a.Y, b.Y),
        Math.Abs(a.X - b.X),
        Math.Abs(a.Y - b.Y));

    private void ResetSelection()
    {
        _hasSelection = false;
        _selection = Rect.Empty;
        UpdateSelectionVisual();
    }

    private void UpdateSelectionVisual()
    {
        UpdateDim();
        var visible = _hasSelection && _selection.Width >= 1 && _selection.Height >= 1 && !_finalizing;
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SelectionRect.Visibility = visibility;
        SizeBadge.Visibility = visibility;

        if (!visible)
        {
            return;
        }

        SelectionRect.Width = _selection.Width;
        SelectionRect.Height = _selection.Height;
        Canvas.SetLeft(SelectionRect, _selection.X);
        Canvas.SetTop(SelectionRect, _selection.Y);

        var dpi = VisualTreeHelper.GetDpi(this);
        SizeText.Text = $"{Math.Round(_selection.Width * dpi.DpiScaleX):0} × {Math.Round(_selection.Height * dpi.DpiScaleY):0}";
        SizeBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var badgeWidth = SizeBadge.DesiredSize.Width;
        var badgeHeight = SizeBadge.DesiredSize.Height;
        var badgeLeft = _selection.X;
        var badgeTop = _selection.Y - badgeHeight - 8;
        if (badgeTop < 4)
        {
            badgeTop = _selection.Y + 8;
        }
        if (badgeLeft + badgeWidth > ActualWidth - 4)
        {
            badgeLeft = ActualWidth - badgeWidth - 4;
        }
        if (badgeLeft < 4)
        {
            badgeLeft = 4;
        }
        Canvas.SetLeft(SizeBadge, badgeLeft);
        Canvas.SetTop(SizeBadge, badgeTop);
    }

    private void UpdateDim()
    {
        var width = Math.Max(0, ActualWidth);
        var height = Math.Max(0, ActualHeight);
        if (!_hasSelection || _selection.Width < 1 || _selection.Height < 1)
        {
            SetDimRect(DimTop, 0, 0, width, height);
            SetDimRect(DimBottom, 0, 0, 0, 0);
            SetDimRect(DimLeft, 0, 0, 0, 0);
            SetDimRect(DimRight, 0, 0, 0, 0);
            return;
        }

        var left = Math.Clamp(_selection.Left, 0, width);
        var top = Math.Clamp(_selection.Top, 0, height);
        var right = Math.Clamp(_selection.Right, left, width);
        var bottom = Math.Clamp(_selection.Bottom, top, height);
        SetDimRect(DimTop, 0, 0, width, top);
        SetDimRect(DimBottom, 0, bottom, width, height - bottom);
        SetDimRect(DimLeft, 0, top, left, bottom - top);
        SetDimRect(DimRight, right, top, width - right, bottom - top);
    }

    private static void SetDimRect(Rectangle rect, double x, double y, double width, double height)
    {
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        rect.Width = Math.Max(0, width);
        rect.Height = Math.Max(0, height);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out WindowRect rect);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
