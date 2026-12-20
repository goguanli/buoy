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

    private readonly Drawing.Bitmap _baseBitmap;
    private readonly BitmapSource _baseSource;
    private readonly double _selectionLeft;
    private readonly double _selectionTop;
    private readonly double _selectionWidth;
    private readonly double _selectionHeight;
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
    private bool _status;
    private bool _copying;
    private bool _closed;

    public ShotEditorView(Drawing.Bitmap bitmap, BitmapSource? fullSnapshot, Rect selection, Action requestClose)
    {
        _requestClose = requestClose;
        _baseBitmap = bitmap;
        _baseSource = ShotBitmap.ToBitmapSource(bitmap);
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
        UpdateToolVisuals();
        UpdateUndoRedo();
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
        var width = _baseBitmap.Width;
        var height = _baseBitmap.Height;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(_baseSource, new Rect(0, 0, width, height));
            if (Annotations.Children.Count > 0)
            {
                var brush = new VisualBrush(Annotations) { Stretch = Stretch.Fill };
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
