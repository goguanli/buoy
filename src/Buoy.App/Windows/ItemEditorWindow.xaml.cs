using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.App.Controls;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.Core;
using Microsoft.Win32;

namespace Buoy.App.Windows;

public partial class ItemEditorWindow : Window
{
    private readonly BoardViewModel _viewModel;
    private ItemViewModel? _item;
    private long _cabinetId;
    private bool _applying;
    private string _photo = "";
    private string? _pendingPhotoPath;

    public ItemEditorWindow(BoardViewModel viewModel, ItemViewModel item)
    {
        _viewModel = viewModel;
        _item = item;
        InitializeComponent();
        Build();
    }

    public ItemEditorWindow(BoardViewModel viewModel, long cabinetId)
    {
        _viewModel = viewModel;
        _cabinetId = cabinetId;
        InitializeComponent();
        Build();
        CabinetBox.SelectedValue = cabinetId;
        if (CabinetBox.SelectedIndex < 0 && CabinetBox.Items.Count > 0)
        {
            CabinetBox.SelectedIndex = 0;
        }
    }

    private void Build()
    {
        var isNew = _item is null;
        Title = isNew ? "新增物品" : "编辑物品";
        TitleText.Text = Title;
        SubText.Text = isNew
            ? "填好名称后自动创建，之后改动继续自动保存。"
            : "可切换所属文件柜，改动自动保存。";

        NameBox.Text = _item?.Name ?? "";
        CabinetBox.ItemsSource = _viewModel.AllCabinetOptions;
        if (_item is not null)
        {
            _cabinetId = _item.CabinetId;
            CabinetBox.SelectedValue = _item.CabinetId;
        }

        if (CabinetBox.SelectedIndex < 0 && CabinetBox.Items.Count > 0)
        {
            CabinetBox.SelectedIndex = 0;
        }

        SpotBox.Text = _item?.Spot ?? "";
        QuantityBox.Text = _item?.Quantity ?? "";
        NoteBox.Text = _item?.Note ?? "";
        CategoryBox.Text = _item?.Category ?? "";
        StatusBox.ItemsSource = ItemStatus.All;
        StatusBox.SelectedItem = _item?.StatusText ?? ItemStatus.Normal;
        _photo = _item?.Photo ?? "";
        UpdatePhotoPreview();

        // 编辑类：改动自动保存
        NameBox.TextChanged += (_, _) => Apply();
        SpotBox.TextChanged += (_, _) => Apply();
        QuantityBox.TextChanged += (_, _) => Apply();
        NoteBox.TextChanged += (_, _) => Apply();
        CategoryBox.TextChanged += (_, _) => Apply();
        CabinetBox.SelectionChanged += (_, _) =>
        {
            if (CabinetBox.SelectedValue is long selectedId)
            {
                _cabinetId = selectedId;
            }

            Apply();
        };
        StatusBox.SelectionChanged += (_, _) => Apply();

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    // 自动保存：名字与文件柜有效即落库；名字被清空时保留上一个有效值
    private void Apply()
    {
        var cabinetId = CabinetBox.SelectedValue is long selectedId ? selectedId : _cabinetId;
        if (_applying || NameBox.Text.Trim().Length == 0 || cabinetId == 0)
        {
            return;
        }

        _applying = true;
        try
        {
            var status = StatusBox.SelectedItem as string;
            var photo = _photo.Length == 0 ? null : _photo;
            if (_item is null)
            {
                var created = _viewModel.AddItem(
                    cabinetId,
                    NameBox.Text.Trim(),
                    SpotBox.Text,
                    QuantityBox.Text,
                    NoteBox.Text,
                    CategoryBox.Text,
                    status,
                    photo);
                if (created is null)
                {
                    ShowError("创建失败，请检查名称和文件柜。");
                    return;
                }

                _item = created;
                SubText.Text = "已自动创建，改动继续自动保存。";
            }
            else if (!_viewModel.UpdateItem(
                         _item,
                         cabinetId,
                         NameBox.Text.Trim(),
                         SpotBox.Text,
                         QuantityBox.Text,
                         NoteBox.Text,
                         CategoryBox.Text,
                         status,
                         photo))
            {
                ShowError("保存失败，请检查名称和文件柜。");
                return;
            }

            ShowError(null);

            // 保存后会重建文件柜列表，下拉框可能丢失选中项，按 Id 恢复。
            if (CabinetBox.SelectedValue is not long)
            {
                CabinetBox.SelectedValue = _item.CabinetId;
            }

            if (_pendingPhotoPath is { } pending && _item is not null)
            {
                _pendingPhotoPath = null;
                ImportPhoto(pending);
            }
        }
        finally
        {
            _applying = false;
        }
    }

    private void PickPhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择物品照片",
            Filter = ItemPhotoStore.SupportedFileFilter,
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (!ItemPhotoStore.IsSupported(dialog.FileName))
        {
            UiHint.ShowError(NameBox, ItemPhotoStore.UnsupportedFormatMessage);
            return;
        }

        if (ItemPhotoStore.LoadFile(dialog.FileName) is null)
        {
            UiHint.ShowError(NameBox, ItemPhotoStore.UnreadableMessage);
            return;
        }

        ShowError(null);
        if (_item is null)
        {
            _pendingPhotoPath = dialog.FileName;
            UpdatePhotoPreview();
            SubText.Text = "照片会在物品创建后一起保存。";
            return;
        }

        ImportPhoto(dialog.FileName);
    }

    private void ImportPhoto(string sourcePath)
    {
        if (_item is null || NameBox.Text.Trim().Length == 0)
        {
            _pendingPhotoPath = sourcePath;
            return;
        }

        var cabinetId = CabinetBox.SelectedValue is long selectedId ? selectedId : _cabinetId;
        try
        {
            var fileName = ItemPhotoStore.Import(_item.Id, sourcePath);
            var previous = _photo;
            if (!_viewModel.UpdateItem(
                    _item,
                    cabinetId,
                    NameBox.Text.Trim(),
                    SpotBox.Text,
                    QuantityBox.Text,
                    NoteBox.Text,
                    CategoryBox.Text,
                    StatusBox.SelectedItem as string,
                    fileName))
            {
                ItemPhotoStore.Delete(fileName);
                UiHint.ShowError(NameBox, "照片已选择，但物品保存失败，请检查名称。");
                return;
            }

            _photo = fileName;
            if (previous.Length > 0 && !string.Equals(previous, fileName, StringComparison.OrdinalIgnoreCase))
            {
                ItemPhotoStore.Delete(previous);
            }

            UpdatePhotoPreview();
            ShowError(null);
        }
        catch (NotSupportedException ex)
        {
            UiHint.ShowError(NameBox, ex.Message);
        }
        catch (IOException)
        {
            UiHint.ShowError(NameBox, "照片复制失败，请确认图片没有被其他程序占用。");
        }
        catch (UnauthorizedAccessException)
        {
            UiHint.ShowError(NameBox, "照片保存失败，请检查磁盘空间或文件夹权限。");
        }
    }

    private void RemovePhoto_Click(object sender, RoutedEventArgs e)
    {
        if (_item is null || _photo.Length == 0)
        {
            _pendingPhotoPath = null;
            _photo = "";
            UpdatePhotoPreview();
            return;
        }

        var cabinetId = CabinetBox.SelectedValue is long selectedId ? selectedId : _cabinetId;
        var previous = _photo;
        if (!_viewModel.UpdateItem(
                _item,
                cabinetId,
                NameBox.Text.Trim(),
                SpotBox.Text,
                QuantityBox.Text,
                NoteBox.Text,
                CategoryBox.Text,
                StatusBox.SelectedItem as string,
                null))
        {
            UiHint.ShowError(NameBox, "移除照片失败，请稍后再试。");
            return;
        }

        _photo = "";
        ItemPhotoStore.Delete(previous);
        UpdatePhotoPreview();
        ShowError(null);
    }

    private void UpdatePhotoPreview()
    {
        if (_pendingPhotoPath is { } pending && ItemPhotoStore.LoadFile(pending) is { } pendingImage)
        {
            ShowPhotoPreview(pendingImage, hasPhoto: true);
            return;
        }

        var image = ItemPhotoStore.Load(_photo);
        // 库里记着照片但文件缺失/损坏时，仍显示「移除照片」，让用户能清掉这条坏记录
        ShowPhotoPreview(image, hasPhoto: image is not null || _photo.Length > 0 || _pendingPhotoPath is not null);
    }

    private void ShowPhotoPreview(ImageSource? image, bool hasPhoto)
    {
        RemovePhotoButton.Visibility = hasPhoto ? Visibility.Visible : Visibility.Collapsed;
        if (image is null)
        {
            PhotoBox.Background = TryFindResource("CardBrush") as Brush ?? Brushes.Transparent;
            PhotoHint.Visibility = Visibility.Visible;
            return;
        }

        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        PhotoBox.Background = brush;
        PhotoHint.Visibility = Visibility.Collapsed;
    }

    private void CategorySuggest_Click(object sender, RoutedEventArgs e)
    {
        var suggestions = ItemCategory.Suggestions
            .Concat(_viewModel.UsedCategories)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (suggestions.Count == 0)
        {
            return;
        }

        var menu = new ContextMenu
        {
            PlacementTarget = sender as UIElement,
            Placement = PlacementMode.Bottom
        };
        foreach (var suggestion in suggestions)
        {
            var entry = new MenuItem { Header = suggestion };
            entry.Click += (_, _) =>
            {
                CategoryBox.Text = suggestion;
                CategoryBox.CaretIndex = CategoryBox.Text.Length;
            };
            menu.Items.Add(entry);
        }

        menu.IsOpen = true;
    }

    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (NameBox.Text.Trim().Length == 0)
        {
            ShowError("请填写物品名称");
            e.Handled = true;
            return;
        }

        Close();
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
