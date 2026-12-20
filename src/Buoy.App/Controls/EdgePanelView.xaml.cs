using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Controls;

public partial class EdgePanelView : UserControl
{
    public EdgePanelView()
    {
        InitializeComponent();
    }

    public event Action<string>? TaskOpenRequested;
    public event Action<string, double>? ProgressSetRequested;
    public event Action<string>? CompleteRequested;
    public event Action<string, TaskPriority>? AddRequested;
    public event EventHandler? BoardRequested;
    public event EventHandler? CollapseRequested;

    public void FocusInput()
    {
        QuickAdd.FocusInput();
    }

    private BoardViewModel? ViewModel => DataContext as BoardViewModel;

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel)
        {
            viewModel.PanelPinned = !viewModel.PanelPinned;
        }
    }

    private void Board_Click(object sender, RoutedEventArgs e) =>
        BoardRequested?.Invoke(this, EventArgs.Empty);

    private void Collapse_Click(object sender, RoutedEventArgs e) =>
        CollapseRequested?.Invoke(this, EventArgs.Empty);

    private void QuickAdd_AddRequested(string title, TaskPriority priority) =>
        AddRequested?.Invoke(title, priority);

    // 行点击打开任务详情（事件挂在 ItemsControl 上，DataTemplate 内不再连事件，
    // 规避 WPF 对模板内事件的 IStyleConnector 错型强转）
    private void PanelRow_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsInsideSlider(source))
        {
            return;
        }

        if (FindRow(e.OriginalSource as DependencyObject) is { } task)
        {
            TaskOpenRequested?.Invoke(task.Id);
            e.Handled = true;
        }
    }

    // 进度拖拽提交（滑杆松手后抛出冒泡事件，见 SegmentedSlider.CommitConfirmed）
    private void PanelRowProgressCommitted(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Slider { DataContext: PanelTaskViewModel task } slider)
        {
            return;
        }

        var value = Math.Round(slider.Value);
        if (Math.Abs(value - task.Progress) >= 0.5)
        {
            ProgressSetRequested?.Invoke(task.Id, value);
        }
    }

    private static bool IsInsideSlider(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Slider)
            {
                return true;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private static PanelTaskViewModel? FindRow(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement { DataContext: PanelTaskViewModel task })
            {
                return task;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return null;
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            CompleteRequested?.Invoke(id);
        }
    }
}
