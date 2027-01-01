using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Path = System.IO.Path;

namespace Buoy.Sample.Shot;

public partial class ShotEditorView : UserControl
{
    private enum Tool
    {
        Pen,
        Rect,
        Arrow,
        Text,
        Mosaic
    }

    private static readonly (string Name, string Hex, string AutomationId)[] Palette =
    [
        ("红色", "#E5484D", "ShotColorRed"),
        ("橙色", "#F59E0B", "ShotColorOrange"),
        ("绿色", "#10B981", "ShotColorGreen"),
        ("蓝色", "#2F6FEB", "ShotColorBlue"),
        ("白色", "#FFFFFF", "ShotColorWhite"),
        ("黑色", "#111827", "ShotColorBlack")
    ];

    private static readonly (string Name, double Width, string AutomationId)[] StrokeWidths =
    [
        ("细", 2, "ShotWidthThin"),
        ("中", 3.5, "ShotWidthMedium"),
        ("粗", 5.5, "ShotWidthThick")
    ];

    private const double MinFrameSize = 16;
    private const double HandleHitSize = 18;
    private const double HandleDotSize = 9;
    private static readonly SolidColorBrush HandleAccent = CreateFrozenBrush(Color.FromRgb(0x3B, 0x82, 0xF6));

    private static readonly (string Edge, string Label, string AutomationId, Cursor Cursor, double OffsetX, double OffsetY)[] HandleSpecs =
    [
        ("nw", "左上", "ShotHandleNw", Cursors.SizeNWSE, 0, 0),
        ("n", "上", "ShotHandleN", Cursors.SizeNS, 0.5, 0),
        ("ne", "右上", "ShotHandleNe", Cursors.SizeNESW, 1, 0),
        ("e", "右", "ShotHandleE", Cursors.SizeWE, 1, 0.5),
        ("se", "右下", "ShotHandleSe", Cursors.SizeNWSE, 1, 1),
        ("s", "下", "ShotHandleS", Cursors.SizeNS, 0.5, 1),
        ("sw", "左下", "ShotHandleSw", Cursors.SizeNESW, 0, 1),
        ("w", "左", "ShotHandleW", Cursors.SizeWE, 0, 0.5)
    ];

    private readonly BitmapSource? _fullSnapshot;
    private readonly List<(Border Handle, double OffsetX, double OffsetY)> _handles = [];
    private Drawing.Bitmap _baseBitmap;
    private BitmapSource _baseSource;
    private double _selectionLeft;
    private double _selectionTop;
    private double _selectionWidth;
    private double _selectionHeight;
    private readonly List<FrameworkElement> _elements = [];
    private readonly List<FrameworkElement> _redo = [];
    private readonly Dictionary<Tool, Button> _toolButtons = [];
    private readonly List<(Button Dot, Color Color)> _colorDots = [];
    private readonly List<(Button Button, double Width)> _widthButtons = [];
    private readonly DispatcherTimer _closeTimer;
    private readonly Action _requestClose;

    private Brush _color = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
    private Tool _tool = Tool.Pen;
    private double _strokeWidth = 3.5;
    private TextBox? _textBox;
    private Polyline? _pen;
    private Rectangle? _preview;
    private Canvas? _arrowPreview;
    private Line? _arrowLine;
    private Polygon? _arrowHead;
    private Point _drawStart;
    private bool _drawing;
    private string? _resizeEdge;
    private Border? _resizeHandle;
    private Point _resizeStart;
    private Rect _resizeOrigin;
    private bool _resizeMoved;
    private bool _status;
    private bool _copying;
    private bool _closed;

    public ShotEditorView(Drawing.Bitmap bitmap, BitmapSource? fullSnapshot, Rect selection, Action requestClose)
    {
        _requestClose = requestClose;
        _baseBitmap = bitmap;
        _baseSource = ShotBitmap.ToBitmapSource(bitmap);
        _fullSnapshot = fullSnapshot;
        _selectionLeft = selection.X;
        _selectionTop = selection.Y;
        _selectionWidth = selection.Width;
        _selectionHeight = selection.Height;

        InitializeComponent();

        DesktopImage.Source = fullSnapshot;
        BaseImage.Source = _baseSource;
        StageHost.Width = _selectionWidth;
        StageHost.Height = _selectionHeight;
        StageHost.Margin = new Thickness(_selectionLeft, _selectionTop, 0, 0);
        Annotations.Width = _selectionWidth;
        Annotations.Height = _selectionHeight;
        SelectionOutline.Width = _selectionWidth;
        SelectionOutline.Height = _selectionHeight;
        SelectionOutline.Margin = new Thickness(_selectionLeft, _selectionTop, 0, 0);

        BuildTools();
        BuildPalette();
        BuildWidths();
        BuildHandles();
        UpdateToolVisuals();
        UpdateUndoRedo();
        UpdateHandles();
        Annotations.Cursor = Cursors.Cross;

        _closeTimer = new DispatcherTimer();
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            _requestClose();
        };

        Loaded += View_Loaded;
        SizeChanged += (_, _) =>
        {
            UpdateDim();
            PositionToolbar();
        };
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _closeTimer.Stop();
        _baseBitmap.Dispose();
    }

    private void View_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateDim();
        PositionToolbar();
        var host = Window.GetWindow(this);
        host?.Activate();
        host?.Focus();
    }

    private void UpdateDim()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : Height;
        var full = new RectangleGeometry(new Rect(0, 0, Math.Max(0, width), Math.Max(0, height)));
        var group = new GeometryGroup { FillRule = FillRule.EvenOdd };
        group.Children.Add(full);
        group.Children.Add(new RectangleGeometry(new Rect(
            _selectionLeft,
            _selectionTop,
            Math.Max(0, _selectionWidth),
            Math.Max(0, _selectionHeight))));
        DimPath.Data = group;
    }

    private void PositionToolbar()
    {
        var screenWidth = ActualWidth > 0 ? ActualWidth : Width;
        var screenHeight = ActualHeight > 0 ? ActualHeight : Height;
        var width = Toolbar.ActualWidth > 0 ? Toolbar.ActualWidth : Toolbar.DesiredSize.Width;
        var height = Toolbar.ActualHeight > 0 ? Toolbar.ActualHeight : Toolbar.DesiredSize.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var left = _selectionLeft + (_selectionWidth / 2) - (width / 2);
        left = Math.Min(Math.Max(8, left), Math.Max(8, screenWidth - width - 8));

        var below = _selectionTop + _selectionHeight + 10;
        var above = _selectionTop - height - 10;
        double top;
        if (below + height <= screenHeight - 8)
        {
            top = below;
        }
        else if (above >= 8)
        {
            top = above;
        }
        else
        {
            top = Math.Max(8, screenHeight - height - 8);
        }

        Toolbar.Margin = new Thickness(left, top, 0, 0);
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void BuildHandles()
    {
        foreach (var spec in HandleSpecs)
        {
            var handle = new Border
            {
                Width = HandleHitSize,
                Height = HandleHitSize,
                Background = Brushes.Transparent,
                Cursor = spec.Cursor,
                Tag = spec.Edge,
                Child = new Border
                {
                    Width = HandleDotSize,
                    Height = HandleDotSize,
                    CornerRadius = new CornerRadius(2),
                    Background = Brushes.White,
                    BorderBrush = HandleAccent,
                    BorderThickness = new Thickness(1.5),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            AutomationProperties.SetAutomationId(handle, spec.AutomationId);
            AutomationProperties.SetName(handle, spec.Label);
            handle.MouseLeftButtonDown += Handle_MouseLeftButtonDown;
            handle.MouseMove += Handle_MouseMove;
            handle.MouseLeftButtonUp += Handle_MouseLeftButtonUp;
            handle.LostMouseCapture += Handle_LostMouseCapture;
            _handles.Add((handle, spec.OffsetX, spec.OffsetY));
            HandleLayer.Children.Add(handle);
        }
    }

    private void UpdateHandles()
    {
        var canResize = _fullSnapshot is not null;
        foreach (var (handle, offsetX, offsetY) in _handles)
        {
            if (!canResize)
            {
                handle.Visibility = Visibility.Collapsed;
                continue;
            }

            handle.Visibility = Visibility.Visible;
            Canvas.SetLeft(handle, _selectionLeft + (_selectionWidth * offsetX) - (HandleHitSize / 2));
            Canvas.SetTop(handle, _selectionTop + (_selectionHeight * offsetY) - (HandleHitSize / 2));
        }
    }

    private void Handle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_status || _copying || _drawing || _fullSnapshot is null
            || sender is not Border { Tag: string edge } handle)
        {
            return;
        }

        CommitText();
        _resizeEdge = edge;
        _resizeHandle = handle;
        _resizeStart = e.GetPosition(this);
        _resizeOrigin = new Rect(_selectionLeft, _selectionTop, _selectionWidth, _selectionHeight);
        _resizeMoved = false;
        handle.CaptureMouse();
        e.Handled = true;
    }

    private void Handle_MouseMove(object sender, MouseEventArgs e)
    {
        if (_resizeEdge is null)
        {
            return;
        }

        var point = e.GetPosition(this);
        var dx = point.X - _resizeStart.X;
        var dy = point.Y - _resizeStart.Y;
        var left = _resizeOrigin.Left;
        var top = _resizeOrigin.Top;
        var right = _resizeOrigin.Right;
        var bottom = _resizeOrigin.Bottom;
        var maxWidth = ActualWidth > 0 ? ActualWidth : Width;
        var maxHeight = ActualHeight > 0 ? ActualHeight : Height;
        if (_resizeEdge.Contains('w'))
        {
            left = Math.Clamp(_resizeOrigin.Left + dx, 0, right - MinFrameSize);
        }
        if (_resizeEdge.Contains('e'))
        {
            right = Math.Clamp(_resizeOrigin.Right + dx, left + MinFrameSize, maxWidth);
        }
        if (_resizeEdge.Contains('n'))
        {
            top = Math.Clamp(_resizeOrigin.Top + dy, 0, bottom - MinFrameSize);
        }
        if (_resizeEdge.Contains('s'))
        {
            bottom = Math.Clamp(_resizeOrigin.Bottom + dy, top + MinFrameSize, maxHeight);
        }

        ApplyFrame(new Rect(left, top, right - left, bottom - top));
        e.Handled = true;
    }

    private void Handle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_resizeEdge is null)
        {
            return;
        }

        FinishResize();
        e.Handled = true;
    }

    private void Handle_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_resizeEdge is not null)
        {
            FinishResize();
        }
    }

    private void FinishResize()
    {
        var handle = _resizeHandle;
        var moved = _resizeMoved;
        _resizeEdge = null;
        _resizeHandle = null;
        _resizeMoved = false;
        if (handle is { IsMouseCaptured: true })
        {
            handle.ReleaseMouseCapture();
        }

        if (moved)
        {
            // 底图换成新框的裁剪结果，后续马赛克按新框换算像素
            var next = ToDrawingBitmap(_baseSource);
            _baseBitmap.Dispose();
            _baseBitmap = next;
        }
    }

    private void ApplyFrame(Rect frame)
    {
        if (frame.Left == _selectionLeft && frame.Top == _selectionTop
            && frame.Width == _selectionWidth && frame.Height == _selectionHeight)
        {
            return;
        }

        if (CropFromSnapshot(frame) is { } crop)
        {
            _baseSource = crop;
            BaseImage.Source = crop;
        }

        // 画布原点跟着框走，标注反向平移，画面位置保持不动
        var dx = _selectionLeft - frame.Left;
        var dy = _selectionTop - frame.Top;
        var frameSize = new Size(frame.Width, frame.Height);

        _selectionLeft = frame.Left;
        _selectionTop = frame.Top;
        _selectionWidth = frame.Width;
        _selectionHeight = frame.Height;
        _resizeMoved = true;

        StageHost.Width = _selectionWidth;
        StageHost.Height = _selectionHeight;
        StageHost.Margin = new Thickness(_selectionLeft, _selectionTop, 0, 0);
        Annotations.Width = _selectionWidth;
        Annotations.Height = _selectionHeight;
        SelectionOutline.Width = _selectionWidth;
        SelectionOutline.Height = _selectionHeight;
        SelectionOutline.Margin = new Thickness(_selectionLeft, _selectionTop, 0, 0);

        foreach (var element in _elements)
        {
            ShiftElement(element, dx, dy, frameSize);
        }

        foreach (var element in _redo)
        {
            ShiftElement(element, dx, dy, frameSize);
        }

        UpdateDim();
        PositionToolbar();
        UpdateHandles();
    }

    private BitmapSource? CropFromSnapshot(Rect frame)
    {
        var snapshot = _fullSnapshot;
        if (snapshot is null || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return null;
        }

        var scaleX = snapshot.PixelWidth / ActualWidth;
        var scaleY = snapshot.PixelHeight / ActualHeight;
        var left = Math.Clamp((int)Math.Floor(frame.Left * scaleX), 0, snapshot.PixelWidth - 1);
        var top = Math.Clamp((int)Math.Floor(frame.Top * scaleY), 0, snapshot.PixelHeight - 1);
        var right = Math.Clamp((int)Math.Ceiling(frame.Right * scaleX), left + 1, snapshot.PixelWidth);
        var bottom = Math.Clamp((int)Math.Ceiling(frame.Bottom * scaleY), top + 1, snapshot.PixelHeight);
        var crop = new CroppedBitmap(snapshot, new Int32Rect(left, top, right - left, bottom - top));
        crop.Freeze();
        return crop;
    }

    private static void ShiftElement(FrameworkElement element, double dx, double dy, Size frame)
    {
        switch (element)
        {
            case Canvas arrow:
                arrow.Width = frame.Width;
                arrow.Height = frame.Height;
                foreach (var child in arrow.Children)
                {
                    if (child is FrameworkElement childElement)
                    {
                        ShiftElement(childElement, dx, dy, frame);
                    }
                }
                break;
            case Polyline polyline:
                ShiftPoints(polyline.Points, dx, dy);
                break;
            case Polygon polygon:
                ShiftPoints(polygon.Points, dx, dy);
                break;
            case Line line:
                line.X1 += dx;
                line.Y1 += dy;
                line.X2 += dx;
                line.Y2 += dy;
                break;
            default:
                if (dx != 0 || dy != 0)
                {
                    Canvas.SetLeft(element, CanvasOffset(Canvas.GetLeft(element)) + dx);
                    Canvas.SetTop(element, CanvasOffset(Canvas.GetTop(element)) + dy);
                }
                break;
        }
    }

    private static void ShiftPoints(PointCollection points, double dx, double dy)
    {
        if (dx == 0 && dy == 0)
        {
            return;
        }

        for (var i = 0; i < points.Count; i++)
        {
            var point = points[i];
            points[i] = new Point(point.X + dx, point.Y + dy);
        }
    }

    private static double CanvasOffset(double value) => double.IsNaN(value) ? 0 : value;

    private static Drawing.Bitmap ToDrawingBitmap(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var width = bgra.PixelWidth;
        var height = bgra.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);

        var bitmap = new Drawing.Bitmap(width, height, Drawing.Imaging.PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(
            new Drawing.Rectangle(0, 0, width, height),
            Drawing.Imaging.ImageLockMode.WriteOnly,
            Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
            {
                var row = data.Stride >= 0
                    ? IntPtr.Add(data.Scan0, y * data.Stride)
                    : IntPtr.Add(data.Scan0, (height - 1 - y) * data.Stride);
                Marshal.Copy(pixels, y * stride, row, stride);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    private void BuildTools()
    {
        AddTool(Tool.Pen, "笔", "ShotPenButton", "P");
        AddTool(Tool.Rect, "方框", "ShotRectButton", "R");
        AddTool(Tool.Arrow, "箭头", "ShotArrowButton", "A");
        AddTool(Tool.Text, "文字", "ShotTextButton", "T");
        AddTool(Tool.Mosaic, "马赛克", "ShotMosaicButton", "M");
    }

    private void AddTool(Tool tool, string label, string automationId, string shortcut)
    {
        var button = new Button
        {
            Content = label,
            Style = (Style)FindResource("BarButton"),
            Margin = new Thickness(0, 0, 2, 0),
            Height = 30,
            Padding = new Thickness(10, 0, 10, 0),
            FontSize = 12,
            Cursor = Cursors.Hand,
            ToolTip = $"{label}（{shortcut}）"
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => SetTool(tool);
        _toolButtons[tool] = button;
        ToolsHost.Children.Add(button);
    }

    private void BuildWidths()
    {
        foreach (var (name, width, automationId) in StrokeWidths)
        {
            var button = new Button
            {
                Content = name,
                Style = (Style)FindResource("BarButton"),
                Margin = new Thickness(0, 0, 2, 0),
                Height = 30,
                Padding = new Thickness(8, 0, 8, 0),
                FontSize = 11.5,
                Cursor = Cursors.Hand,
                ToolTip = $"线条粗细：{name}"
            };
            AutomationProperties.SetAutomationId(button, automationId);
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                _strokeWidth = width;
                UpdateWidthVisuals();
            };
            _widthButtons.Add((button, width));
            WidthsHost.Children.Add(button);
        }

        UpdateWidthVisuals();
    }

    private void UpdateWidthVisuals()
    {
        foreach (var (button, width) in _widthButtons)
        {
            if (Math.Abs(width - _strokeWidth) < 0.01)
            {
                button.Background = (Brush)(TryFindResource("AccentSoftBrush") ?? Brushes.LightBlue);
                button.Foreground = (Brush)(TryFindResource("AccentTextBrush") ?? Brushes.Blue);
                button.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                button.ClearValue(BackgroundProperty);
                button.Foreground = (Brush)(TryFindResource("MutedBrush") ?? Brushes.DimGray);
                button.FontWeight = FontWeights.Normal;
            }
        }
    }

    private void BuildPalette()
    {
        foreach (var (name, hex, automationId) in Palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();

            var dot = new Button
            {
                Style = (Style)FindResource("ColorDot"),
                Background = brush,
                ToolTip = name
            };
            AutomationProperties.SetAutomationId(dot, automationId);
            AutomationProperties.SetName(dot, name);
            dot.Click += (_, _) =>
            {
                _color = brush;
                UpdateColorVisuals();
            };
            _colorDots.Add((dot, color));
            ColorsHost.Children.Add(dot);
        }

        UpdateColorVisuals();
    }

    private void UpdateColorVisuals()
    {
        var selectedBrush = (Brush)(TryFindResource("TextBrush") ?? Brushes.Black);
        foreach (var (dot, color) in _colorDots)
        {
            var selected = _color is SolidColorBrush solid && solid.Color == color;
            dot.BorderBrush = selected ? selectedBrush : Brushes.Transparent;
        }
    }

    private void SetTool(Tool tool)
    {
        CommitText();
        _tool = tool;
        Annotations.Cursor = tool == Tool.Text ? Cursors.IBeam : Cursors.Cross;
        UpdateToolVisuals();
    }

    private void UpdateToolVisuals()
    {
        foreach (var (tool, button) in _toolButtons)
        {
            if (tool == _tool)
            {
                button.Background = (Brush)(TryFindResource("AccentSoftBrush") ?? Brushes.LightBlue);
                button.Foreground = (Brush)(TryFindResource("AccentTextBrush") ?? Brushes.Blue);
                button.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                button.ClearValue(BackgroundProperty);
                button.Foreground = (Brush)(TryFindResource("MutedBrush") ?? Brushes.DimGray);
                button.FontWeight = FontWeights.Normal;
            }
        }
    }

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_status || _copying)
        {
            return;
        }

        var point = ClampToImage(e.GetPosition(Annotations));
        if (_tool == Tool.Text)
        {
            BeginText(point);
            e.Handled = true;
            return;
        }

        CommitText();
        _drawStart = point;
        _drawing = true;

        switch (_tool)
        {
            case Tool.Pen:
                _pen = new Polyline
                {
                    Stroke = _color,
                    StrokeThickness = _strokeWidth,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                _pen.Points.Add(point);
                Annotations.Children.Add(_pen);
                break;
            case Tool.Rect:
                _preview = new Rectangle
                {
                    Stroke = _color,
                    StrokeThickness = _strokeWidth
                };
                Annotations.Children.Add(_preview);
                break;
            case Tool.Arrow:
                _arrowPreview = new Canvas
                {
                    Width = _selectionWidth,
                    Height = _selectionHeight,
                    IsHitTestVisible = false
                };
                _arrowLine = new Line
                {
                    Stroke = _color,
                    StrokeThickness = _strokeWidth,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                _arrowHead = new Polygon { Fill = _color };
                _arrowPreview.Children.Add(_arrowLine);
                _arrowPreview.Children.Add(_arrowHead);
                UpdateArrow(_arrowLine, _arrowHead, point, point);
                Annotations.Children.Add(_arrowPreview);
                break;
            case Tool.Mosaic:
                _preview = new Rectangle
                {
                    Stroke = Brushes.White,
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    Fill = new SolidColorBrush(Color.FromArgb(0x28, 0, 0, 0))
                };
                Annotations.Children.Add(_preview);
                break;
        }

        Annotations.CaptureMouse();
        e.Handled = true;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_drawing)
        {
            return;
        }

        var point = ClampToImage(e.GetPosition(Annotations));
        if (_tool == Tool.Pen && _pen is not null)
        {
            _pen.Points.Add(point);
            return;
        }

        if (_tool == Tool.Arrow && _arrowLine is not null && _arrowHead is not null)
        {
            UpdateArrow(_arrowLine, _arrowHead, _drawStart, point);
            return;
        }

        if (_preview is not null)
        {
            var rect = Normalize(_drawStart, point);
            _preview.Width = rect.Width;
            _preview.Height = rect.Height;
            Canvas.SetLeft(_preview, rect.X);
            Canvas.SetTop(_preview, rect.Y);
        }
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawing)
        {
            return;
        }

        _drawing = false;
        Annotations.ReleaseMouseCapture();

        if (_tool == Tool.Pen)
        {
            var pen = _pen;
            _pen = null;
            if (pen is null)
            {
                return;
            }
            if (pen.Points.Count < 2)
            {
                Annotations.Children.Remove(pen);
                return;
            }
            CommitElement(pen);
            return;
        }

        if (_tool == Tool.Arrow)
        {
            var arrow = _arrowPreview;
            var line = _arrowLine;
            var head = _arrowHead;
            _arrowPreview = null;
            _arrowLine = null;
            _arrowHead = null;
            if (arrow is null || line is null || head is null)
            {
                return;
            }

            var end = ClampToImage(e.GetPosition(Annotations));
            UpdateArrow(line, head, _drawStart, end);
            if (Distance(_drawStart, end) < 6)
            {
                Annotations.Children.Remove(arrow);
                return;
            }
            CommitElement(arrow);
            return;
        }

        if (_preview is null)
        {
            return;
        }

        var rect = new Rect(
            Canvas.GetLeft(_preview),
            Canvas.GetTop(_preview),
            _preview.Width,
            _preview.Height);
        var tool = _tool;
        Annotations.Children.Remove(_preview);
        _preview = null;

        if (rect.Width < 4 || rect.Height < 4)
        {
            return;
        }

        if (tool == Tool.Rect)
        {
            var shape = new Rectangle
            {
                Stroke = _color,
                StrokeThickness = _strokeWidth,
                Width = rect.Width,
                Height = rect.Height
            };
            Canvas.SetLeft(shape, rect.X);
            Canvas.SetTop(shape, rect.Y);
            Annotations.Children.Add(shape);
            CommitElement(shape);
        }
        else if (tool == Tool.Mosaic)
        {
            ApplyMosaic(rect);
        }
    }

    private void UpdateArrow(Line line, Polygon head, Point start, Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length < 0.001)
        {
            line.X1 = start.X;
            line.Y1 = start.Y;
            line.X2 = start.X;
            line.Y2 = start.Y;
            head.Points.Clear();
            return;
        }

        var ux = dx / length;
        var uy = dy / length;
        var headLength = Math.Min(length * 0.55, 9 + (_strokeWidth * 2.4));
        var halfWidth = 4 + (_strokeWidth * 0.9);
        var baseX = end.X - (ux * headLength);
        var baseY = end.Y - (uy * headLength);
        line.X1 = start.X;
        line.Y1 = start.Y;
        line.X2 = baseX;
        line.Y2 = baseY;

        var px = -uy;
        var py = ux;
        head.Points.Clear();
        head.Points.Add(end);
        head.Points.Add(new Point(baseX + (px * halfWidth), baseY + (py * halfWidth)));
        head.Points.Add(new Point(baseX - (px * halfWidth), baseY - (py * halfWidth)));
    }

    private void ApplyMosaic(Rect rect)
    {
        var left = Math.Max(0, Math.Min(rect.X, _selectionWidth - 1));
        var top = Math.Max(0, Math.Min(rect.Y, _selectionHeight - 1));
        var width = Math.Max(1, Math.Min(rect.Width, _selectionWidth - left));
        var height = Math.Max(1, Math.Min(rect.Height, _selectionHeight - top));

        var scaleX = _baseBitmap.Width / _selectionWidth;
        var scaleY = _baseBitmap.Height / _selectionHeight;
        var pixelLeft = Math.Clamp((int)Math.Floor(left * scaleX), 0, _baseBitmap.Width - 1);
        var pixelTop = Math.Clamp((int)Math.Floor(top * scaleY), 0, _baseBitmap.Height - 1);
        var pixelRight = Math.Clamp((int)Math.Ceiling((left + width) * scaleX), pixelLeft + 1, _baseBitmap.Width);
        var pixelBottom = Math.Clamp((int)Math.Ceiling((top + height) * scaleY), pixelTop + 1, _baseBitmap.Height);
        var pixelWidth = pixelRight - pixelLeft;
        var pixelHeight = pixelBottom - pixelTop;

        const int baseBlock = 12;
        var block = Math.Max(4, (int)Math.Round(baseBlock * scaleX));
        var source = new Drawing.Rectangle(pixelLeft, pixelTop, pixelWidth, pixelHeight);

        using var crop = new Drawing.Bitmap(pixelWidth, pixelHeight);
        using (var graphics = Drawing.Graphics.FromImage(crop))
        {
            graphics.DrawImage(_baseBitmap, new Drawing.Rectangle(0, 0, pixelWidth, pixelHeight), source, Drawing.GraphicsUnit.Pixel);
        }

        var smallWidth = Math.Max(1, pixelWidth / block);
        var smallHeight = Math.Max(1, pixelHeight / block);
        using var small = new Drawing.Bitmap(smallWidth, smallHeight);
        using (var graphics = Drawing.Graphics.FromImage(small))
        {
            graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;
            graphics.DrawImage(crop, new Drawing.Rectangle(0, 0, smallWidth, smallHeight));
        }

        using var pixelated = new Drawing.Bitmap(pixelWidth, pixelHeight);
        using (var graphics = Drawing.Graphics.FromImage(pixelated))
        {
            graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;
            graphics.DrawImage(small, new Drawing.Rectangle(0, 0, pixelWidth, pixelHeight));
        }

        var image = new Image
        {
            Source = ShotBitmap.ToBitmapSource(pixelated),
            Width = width,
            Height = height,
            Stretch = Stretch.Fill
        };
        Canvas.SetLeft(image, left);
        Canvas.SetTop(image, top);
        Annotations.Children.Add(image);
        CommitElement(image);
    }

    private void BeginText(Point point)
    {
        CommitText();
        var box = new TextBox
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 1, 2, 1),
            FontSize = 18,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            Foreground = _color,
            CaretBrush = _color,
            MinWidth = 48,
            MaxWidth = Math.Max(64, _selectionWidth - point.X - 2),
            AcceptsReturn = false
        };
        Canvas.SetLeft(box, point.X);
        Canvas.SetTop(box, point.Y);
        box.KeyDown += TextBox_KeyDown;
        box.LostKeyboardFocus += (_, _) => CommitText();
        _textBox = box;
        Annotations.Children.Add(box);
        box.Focus();
        Keyboard.Focus(box);
    }

    private void TextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelText();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Return)
        {
            CommitText();
            e.Handled = true;
        }
    }

    private void CommitText()
    {
        var box = _textBox;
        if (box is null)
        {
            return;
        }

        _textBox = null;
        var text = box.Text;
        var left = Canvas.GetLeft(box);
        var top = Canvas.GetTop(box);
        Annotations.Children.Remove(box);

        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var label = new TextBlock
        {
            Text = text,
            Foreground = _color,
            FontSize = 18,
            FontFamily = new FontFamily("Microsoft YaHei UI")
        };
        Canvas.SetLeft(label, left + 1);
        Canvas.SetTop(label, top - 2);
        Annotations.Children.Add(label);
        CommitElement(label);
    }

    private void CancelText()
    {
        var box = _textBox;
        if (box is null)
        {
            return;
        }

        _textBox = null;
        Annotations.Children.Remove(box);
    }

    private void CommitElement(FrameworkElement element)
    {
        _elements.Add(element);
        _redo.Clear();
        UpdateUndoRedo();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Undo()
    {
        CommitText();
        if (_elements.Count == 0)
        {
            return;
        }

        var element = _elements[^1];
        _elements.RemoveAt(_elements.Count - 1);
        element.Visibility = Visibility.Collapsed;
        _redo.Add(element);
        UpdateUndoRedo();
    }

    private void Redo()
    {
        CommitText();
        if (_redo.Count == 0)
        {
            return;
        }

        var element = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        element.Visibility = Visibility.Visible;
        _elements.Add(element);
        UpdateUndoRedo();
    }

    private void UpdateUndoRedo()
    {
        UndoButton.IsEnabled = _elements.Count > 0;
        RedoButton.IsEnabled = _redo.Count > 0;
        UndoButton.Opacity = UndoButton.IsEnabled ? 1 : 0.4;
        RedoButton.Opacity = RedoButton.IsEnabled ? 1 : 0.4;
    }

    private void Done_Click(object sender, RoutedEventArgs e) => _ = CopyAsync();

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void Close_Click(object sender, RoutedEventArgs e) => _requestClose();

    private async Task CopyAsync()
    {
        if (_status || _copying)
        {
            return;
        }

        _copying = true;
        try
        {
            CommitText();
            var composed = Compose();
            for (var attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    System.Windows.Clipboard.SetImage(composed);
                    ShowStatus("已复制到剪贴板", success: true, closeAfterMs: 800);
                    return;
                }
                catch (ExternalException)
                {
                    if (attempt < 3)
                    {
                        await Task.Delay(80);
                    }
                }
            }

            if (!_closed)
            {
                ShowStatus("复制失败：剪贴板被占用，请稍后重试", success: false, closeAfterMs: 0);
            }
        }
        catch (Exception)
        {
            if (!_closed)
            {
                ShowStatus("复制失败：剪贴板被占用，请稍后重试", success: false, closeAfterMs: 0);
            }
        }
        finally
        {
            _copying = false;
        }
    }

    private void Save()
    {
        if (_status || _copying)
        {
            return;
        }

        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "Buoy截图");
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception)
        {
            folder = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存截图",
            Filter = "PNG 图片|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            FileName = $"截图_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            InitialDirectory = folder
        };
        var owner = Window.GetWindow(this);
        if (owner is null || dialog.ShowDialog(owner) != true)
        {
            return;
        }

        try
        {
            CommitText();
            var composed = Compose();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(composed));
            using var stream = File.Create(dialog.FileName);
            encoder.Save(stream);
            ShowStatus("已保存：" + Path.GetFileName(dialog.FileName), success: true, closeAfterMs: 1400);
        }
        catch (Exception)
        {
            ShowStatus("保存失败，请检查保存位置是否可写或文件是否被占用", success: false, closeAfterMs: 0);
        }
    }

    private BitmapSource Compose()
    {
        var width = _baseSource.PixelWidth;
        var height = _baseSource.PixelHeight;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(_baseSource, new Rect(0, 0, width, height));
            if (Annotations.Children.Count > 0)
            {
                // 用绝对视口裁到当前框内，框外的标注不参与输出
                var brush = new VisualBrush(Annotations)
                {
                    Stretch = Stretch.Fill,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(0, 0, _selectionWidth, _selectionHeight)
                };
                context.DrawRectangle(brush, null, new Rect(0, 0, width, height));
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private void ShowStatus(string message, bool success, int closeAfterMs)
    {
        if (_closed)
        {
            return;
        }

        _status = closeAfterMs > 0;
        StatusText.Text = message;
        StatusText.Foreground = (Brush)(TryFindResource(success ? "SuccessBrush" : "DangerBrush")
            ?? (success ? Brushes.Green : Brushes.Firebrick));
        StatusBar.Visibility = Visibility.Visible;
        if (closeAfterMs > 0)
        {
            _closeTimer.Interval = TimeSpan.FromMilliseconds(closeAfterMs);
            _closeTimer.Start();
        }
    }

    public void HandleKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            switch (e.Key)
            {
                case Key.Z:
                    e.Handled = true;
                    Undo();
                    return;
                case Key.Y:
                    e.Handled = true;
                    Redo();
                    return;
                case Key.C:
                    e.Handled = true;
                    _ = CopyAsync();
                    return;
                case Key.S:
                    e.Handled = true;
                    Save();
                    return;
            }
        }

        if (_textBox is null && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (e.Key is Key.Enter or Key.Return)
            {
                e.Handled = true;
                _ = CopyAsync();
                return;
            }

            switch (e.Key)
            {
                case Key.P:
                    e.Handled = true;
                    SetTool(Tool.Pen);
                    return;
                case Key.R:
                    e.Handled = true;
                    SetTool(Tool.Rect);
                    return;
                case Key.A:
                    e.Handled = true;
                    SetTool(Tool.Arrow);
                    return;
                case Key.T:
                    e.Handled = true;
                    SetTool(Tool.Text);
                    return;
                case Key.M:
                    e.Handled = true;
                    SetTool(Tool.Mosaic);
                    return;
            }
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_textBox is not null)
            {
                CancelText();
            }
            else
            {
                _requestClose();
            }
            return;
        }

        if (e.Key is Key.Enter or Key.Return && _textBox is not null)
        {
            e.Handled = true;
            CommitText();
        }
    }

    private Point ClampToImage(Point point) => new(
        Math.Min(Math.Max(0, point.X), _selectionWidth),
        Math.Min(Math.Max(0, point.Y), _selectionHeight));

    private static Rect Normalize(Point a, Point b) => new(
        Math.Min(a.X, b.X),
        Math.Min(a.Y, b.Y),
        Math.Abs(a.X - b.X),
        Math.Abs(a.Y - b.Y));

    private static double Distance(Point a, Point b) => Math.Sqrt(
        ((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
