using System;
using System.Windows;
using System.Windows.Input;

namespace Buoy.App.Windows;

public partial class ErrorDialog : Window
{
    private readonly string? _details;
    private bool _expanded;

    public ErrorDialog(string message, Exception? error = null)
    {
        InitializeComponent();
        MessageText.Text = message;
        _details = error is null ? null : BuildDetails(error);
        DetailsToggle.Visibility = _details is null ? Visibility.Collapsed : Visibility.Visible;
        CopyButton.Visibility = _details is null ? Visibility.Collapsed : Visibility.Visible;
        if (_details is not null)
        {
            DetailText.Text = _details;
        }
    }

    private static string BuildDetails(Exception error)
    {
        var text = error.ToString();
        return text.Length <= 4000 ? text : text[..4000] + "\n…";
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

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        _expanded = !_expanded;
        DetailsBox.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        DetailsToggle.Content = _expanded ? "收起技术详情" : "查看技术详情";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_details is null)
        {
            return;
        }

        try
        {
            Clipboard.SetText(_details);
            HintText.Text = "技术详情已复制到剪贴板，可以直接粘贴反馈给我们。";
        }
        catch (Exception)
        {
            HintText.Text = "复制没有成功，可以展开详情手动选择文本。";
        }
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();
}
