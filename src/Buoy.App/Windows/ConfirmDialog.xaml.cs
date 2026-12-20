using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Buoy.App.Windows;

/// <summary>与浮标主题一致的确认框，用于删除等不可撤销操作。</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmText, bool danger = true, string cancelText = "取消")
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;
        Title = title;

        if (!danger)
        {
            IconCircle.Background = (Brush)FindResource("AccentSoftBrush");
            IconCircle.BorderBrush = (Brush)FindResource("AccentLineBrush");
            IconGlyph.Foreground = (Brush)FindResource("AccentTextBrush");
            ConfirmButton.Style = (Style)FindResource("AccentButton");
        }
    }

    public static bool Ask(
        Window? owner,
        string title,
        string message,
        string confirmText = "确定",
        bool danger = true,
        string cancelText = "取消")
    {
        var dialog = new ConfirmDialog(title, message, confirmText, danger, cancelText);
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
