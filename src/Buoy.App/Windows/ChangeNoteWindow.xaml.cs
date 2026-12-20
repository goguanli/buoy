using System.Windows;
using System.Windows.Input;

namespace Buoy.App.Windows;

/// <summary>进入要求说明原因的泳道时记录原因。</summary>
public partial class ChangeNoteWindow : Window
{
    private ChangeNoteWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => ReasonBox.Focus();
    }

    public string Note => ReasonBox.Text.Trim();

    public static ChangeNoteWindow ForStage(string fromStage, string toStage)
    {
        var window = new ChangeNoteWindow();
        window.TitleText.Text = $"移动到「{toStage}」";
        window.FromText.Text = fromStage;
        window.ToText.Text = toStage;
        window.LabelText.Text = $"进入「{toStage}」的原因（必填）";
        window.ReasonBox.ToolTip = "目标泳道要求说明停留原因";
        window.HintText.Text = "需要说明原因才能进入；取消或 Esc 不会移动任务";
        window.CancelButton.Content = "取消";
        window.ConfirmButton.Content = "保存";
        return window;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => Confirm();

    private void ReasonBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            Confirm();
            e.Handled = true;
        }
    }

    private void Confirm()
    {
        if (Note.Length == 0)
        {
            ErrorText.Text = "请简单说明一下原因";
            ErrorText.Visibility = Visibility.Visible;
            ReasonBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
