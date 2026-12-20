using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Buoy.App.Windows;

/// <summary>
/// 任务详情里点开图片时的内置预览。本机 UAC 关闭时商店版图片查看器无法启动，
/// 用浮标自己的预览保证图片永远能打开。
/// </summary>
public partial class ImagePreviewWindow : Window
{
    public ImagePreviewWindow(string filePath, BitmapSource image)
    {
        InitializeComponent();

        var name = Path.GetFileName(filePath);
        Title = name;
        TitleText.Text = name;
        TitleText.ToolTip = filePath;
        PreviewImage.Source = image;
        FitToImage(image);
    }

    private void FitToImage(BitmapSource image)
    {
        var work = SystemParameters.WorkArea;
        var maxWidth = Math.Max(360, work.Width * 0.86);
        var maxHeight = Math.Max(280, work.Height * 0.86);
        Width = Math.Clamp(image.Width + 44, 420, maxWidth);
        Height = Math.Clamp(image.Height + 96, 320, maxHeight);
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
            Close();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
