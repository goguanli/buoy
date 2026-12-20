using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.App.Controls;
using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Windows;

public partial class CabinetEditorWindow : Window
{
    private readonly BoardViewModel _viewModel;
    private CabinetViewModel? _cabinet;
    private string _color;
    private long? _parentId;

    public CabinetEditorWindow(BoardViewModel viewModel, CabinetViewModel? cabinet, long? defaultParentId = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _cabinet = cabinet;
        _color = cabinet?.Color ?? viewModel.NextCabinetColor();
        _parentId = cabinet?.ParentId ?? defaultParentId;

        TitleText.Text = cabinet is null ? "新建文件柜" : "编辑文件柜";
        SubText.Text = cabinet is null
            ? "填个名字就创建，之后随时可以改名或换颜色，改动即时生效。"
            : "改名或换颜色即时生效，柜内物品不受影响。";
        NameBox.Text = cabinet?.Name ?? "";
        DrawColors();

        ParentBox.ItemsSource = _viewModel.CabinetParentOptions(cabinet?.Id);
        ParentBox.SelectedValue = _parentId ?? 0L;
        if (ParentBox.SelectedIndex < 0)
        {
            ParentBox.SelectedIndex = 0;
            _parentId = null;
        }

        ParentBox.SelectionChanged += (_, _) =>
        {
            _parentId = ParentBox.SelectedValue is long id && id != 0 ? id : null;
            if (_cabinet is not null || NameBox.Text.Trim().Length > 0)
            {
                Apply();
            }
        };

        NameBox.TextChanged += (_, _) => Apply();
        _colorDirty = false;

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void DrawColors()
    {
        ColorPanel.Children.Clear();
        foreach (var color in Cabinet.Palette)
        {
            var selected = string.Equals(color, _color, StringComparison.OrdinalIgnoreCase);
            var dot = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Background = UiPalette.Get(color),
                BorderBrush = selected ? UiPalette.Get("#1B2430") : Brushes.Transparent,
                BorderThickness = new Thickness(selected ? 2.5 : 0)
            };
            var hit = new Border
            {
                Child = dot,
                Width = 38,
                Height = 38,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = color
            };
            hit.MouseLeftButtonUp += (_, _) =>
            {
                _color = color;
                _colorDirty = true;
                DrawColors();
                Apply();
            };
            ColorPanel.Children.Add(hit);
        }

        var customSelected = !Cabinet.Palette.Any(c => string.Equals(c, _color, StringComparison.OrdinalIgnoreCase));
        var custom = ColorPickerSwatch.CreateCustom(38, 24, "自定义颜色…", customSelected);
        custom.MouseLeftButtonUp += (_, _) => PickCustomColor();
        ColorPanel.Children.Add(custom);
    }

    private void PickCustomColor()
    {
        var picker = new ColorPickerWindow(_color, new ColorPickerOptions
        {
            Title = "自定义文件柜颜色",
            PreviewTitle = "文件柜颜色预览",
            PreviewSubtitle = "文件柜标签使用同一颜色",
            PreviewGlyph = "柜"
        }) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedColor is not { } hex)
        {
            return;
        }

        _color = hex;
        _colorDirty = true;
        DrawColors();
        Apply();
    }

    private bool _colorDirty;

    // 即时生效：有名字就创建/更新；名字被清空时保留上一个有效值
    private void Apply()
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError("请填写文件柜名称");
            return;
        }

        if (_cabinet is null)
        {
            _cabinet = _viewModel.AddCabinet(name, _color, _parentId);
            if (_cabinet is null)
            {
                ShowError("创建失败，请检查文件柜名称。");
                return;
            }
        }
        else if (!_viewModel.UpdateCabinet(_cabinet, name, _colorDirty ? _color : null, _parentId))
        {
            ShowError("保存失败，请检查文件柜名称。");
            return;
        }

        ShowError(null);
    }

    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ShowError(string? message)
    {
        if (message is null)
        {
            UiHint.ClearErrors(this);
            return;
        }

        UiHint.ShowError(NameBox, message);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        Close();
        e.Handled = true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}