using System;
using System.Windows;
using System.Windows.Controls;

namespace Buoy.App.Controls;

/// <summary>
/// 泳道单元格底部的添加入口：点击直接打开空的任务详情，
/// 填写主题后才创建任务；主题为空关闭窗口不会留下记录。
/// </summary>
public partial class CellQuickAddBox : UserControl
{
    public CellQuickAddBox()
    {
        InitializeComponent();
    }

    public event EventHandler? AddRequested;

    private void AddButton_Click(object sender, RoutedEventArgs e) =>
        AddRequested?.Invoke(this, EventArgs.Empty);
}
