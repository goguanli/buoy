using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.Core;

namespace Buoy.App.Controls;

/// <summary>
/// 快速添加任务标准件：一行输入 + 内嵌优先级胶囊，回车即建。
/// 主窗口看板页与边条悬浮面板共用，保证「添加任务」全应用只有一种形态。
/// </summary>
public partial class QuickAddBox : UserControl
{
    private TaskPriority _priority = TaskPriority.Normal;

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder),
        typeof(string),
        typeof(QuickAddBox),
        new PropertyMetadata("输入任务标题，回车添加到「待办」"));

    public QuickAddBox()
    {
        InitializeComponent();
    }

    public event Action<string, TaskPriority>? AddRequested;

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public void FocusInput()
    {
        Input.Focus();
        Keyboard.Focus(Input);
    }

    private void Input_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        Submit();
        e.Handled = true;
    }

    private void Submit()
    {
        var title = Input.Text.Trim();
        if (title.Length == 0)
        {
            FocusInput();
            return;
        }

        AddRequested?.Invoke(title, _priority);
        Input.Clear();
        FocusInput();
    }

    private void Priority_Click(object sender, RoutedEventArgs e) =>
        PriorityPopup.IsOpen = true;

    private void Chip_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        _priority = tag switch
        {
            "urgent" => TaskPriority.Urgent,
            "high" => TaskPriority.High,
            _ => TaskPriority.Normal
        };
        PriorityLabel.Text = tag switch
        {
            "urgent" => "紧急",
            "high" => "重要",
            _ => "普通"
        };
        PriorityLabel.Foreground = tag switch
        {
            "urgent" => (Brush)FindResource("DangerBrush"),
            "high" => (Brush)FindResource("WarningBrush"),
            _ => (Brush)FindResource("AccentTextBrush")
        };
        if (PriorityPopup is not null)
        {
            PriorityPopup.IsOpen = false;
        }
    }
}