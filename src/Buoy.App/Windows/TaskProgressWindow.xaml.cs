using System;
using System.Windows;
using System.Windows.Input;
using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Windows;

/// <summary>任务进展独立窗口：查看时间线与记录进展，同一任务复用实例。</summary>
public partial class TaskProgressWindow : Window
{
    private readonly BoardViewModel _viewModel;
    private readonly string _taskId;

    public TaskProgressWindow(BoardViewModel viewModel, TaskCardViewModel task)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _taskId = task.Id;
        ApplyTask(task);
        RefreshLogs();
        _viewModel.TasksReloaded += OnTasksReloaded;
        Closed += (_, _) => _viewModel.TasksReloaded -= OnTasksReloaded;
        Loaded += (_, _) => ProgressInput.Focus();
    }

    private void ApplyTask(TaskCardViewModel task)
    {
        var title = string.IsNullOrWhiteSpace(task.Title) ? "（未填写主题）" : task.Title;
        TaskTitleText.Text = title;
        TaskTitleText.ToolTip = title;
    }

    // 编辑器保存、删除任务等都会触发：任务仍在则刷新标题与时间线，任务已删除则自动关闭
    private void OnTasksReloaded(object? sender, EventArgs e)
    {
        var latest = _viewModel.FindTask(_taskId);
        if (latest is null)
        {
            Close();
            return;
        }

        ApplyTask(latest);
        RefreshLogs();
    }

    private void RefreshLogs()
    {
        var logs = _viewModel.GetTaskLogs(_taskId);
        LogList.ItemsSource = logs;
        EmptyHint.Visibility = logs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ProgressInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        AddProgress();
        e.Handled = true;
    }

    private void Send_Click(object sender, RoutedEventArgs e) => AddProgress();

    private void AddProgress()
    {
        var text = ProgressInput.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        _viewModel.AddTaskLog(_taskId, text, TaskLogKind.Comment);
        ProgressInput.Clear();
        RefreshLogs();
        ProgressInput.Focus();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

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
            e.Handled = true;
        }
    }
}
