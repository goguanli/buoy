using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Buoy.App.Controls;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Windows;

/// <summary>
/// 人物卡编辑（配置类）：名称有效即创建/更新，改动即时生效，窗口只负责关闭。
/// 头像保存在本机 avatars 目录，其余资料写入人物卡；从人物页签与任务编辑器共用。
/// </summary>
public partial class PersonEditorWindow : Window
{
    private const long MaxAvatarBytes = 8 * 1024 * 1024;

    private readonly BoardViewModel _viewModel;
    private PersonViewModel? _person;
    private string _color;
    private string? _avatarPath;
    private string? _pendingAvatarSource;
    private bool _createdNow;

    public PersonEditorWindow(BoardViewModel viewModel, PersonViewModel? person)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _person = person;
        _color = person?.Color ?? viewModel.NextPersonColor();
        _avatarPath = person?.AvatarPath;

        TitleText.Text = person is null ? "新建人物卡" : "编辑人物卡";
        SubText.Text = person is null
            ? "填个名字就创建；头像、职位和联系方式随时补充，改动即时生效。"
            : "头像、职位和联系方式都可以随时修改，任务里的显示会同步更新。";
        NameBox.Text = person?.Name ?? "";
        TitleBox.Text = person?.Title ?? "";
        DepartmentBox.Text = person?.Department ?? "";
        PhoneBox.Text = person?.Phone ?? "";
        EmailBox.Text = person?.Email ?? "";
        NoteBox.Text = person?.Note ?? "";
        DrawColors();
        ApplyAvatarPreview();

        NameBox.TextChanged += (_, _) => Apply();
        TitleBox.TextChanged += (_, _) => Apply();
        DepartmentBox.TextChanged += (_, _) => Apply();
        PhoneBox.TextChanged += (_, _) => Apply();
        EmailBox.TextChanged += (_, _) => Apply();
        NoteBox.TextChanged += (_, _) => Apply();

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    /// <summary>新建模式下创建出的人物卡，供调用方自动选中。</summary>
    public PersonViewModel? CreatedPerson => _createdNow ? _person : null;

    private PersonEdit CurrentEdit(string name) => new(
        name,
        _color,
        TitleBox.Text,
        DepartmentBox.Text,
        PhoneBox.Text,
        EmailBox.Text,
        NoteBox.Text,
        _avatarPath);

    private void Apply()
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError("请填写姓名");
            return;
        }

        if (_person is null)
        {
            _person = _viewModel.AddPerson(CurrentEdit(name));
            if (_person is null)
            {
                ShowError("创建失败，请检查姓名。");
                return;
            }

            _createdNow = true;
            ImportPendingAvatar();
        }
        else if (!_viewModel.UpdatePerson(_person, CurrentEdit(name)))
        {
            ShowError("保存失败，请检查姓名。");
            return;
        }

        ShowError(null);
    }

    private void ImportPendingAvatar()
    {
        if (_pendingAvatarSource is null || _person is null)
        {
            return;
        }

        var source = _pendingAvatarSource;
        _pendingAvatarSource = null;
        try
        {
            _avatarPath = PersonAvatarStore.Import(_person.Id, source);
            _viewModel.UpdatePerson(_person, CurrentEdit(NameBox.Text.Trim()));
            ApplyAvatarPreview();
        }
        catch (Exception ex)
        {
            ShowAvatarError("头像保存失败，换一张图片再试试。", ex);
        }
    }

    private void PickAvatar_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择头像",
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (!PersonAvatarStore.IsSupported(dialog.FileName))
        {
            ShowAvatarError("这个文件不是支持的图片格式，请选择 PNG、JPG、BMP 或 GIF。", null);
            return;
        }

        try
        {
            if (new FileInfo(dialog.FileName).Length > MaxAvatarBytes)
            {
                ShowAvatarError("图片太大（超过 8 MB），换一张小一点的吧。", null);
                return;
            }
        }
        catch (Exception ex)
        {
            ShowAvatarError("读取图片失败，换一张再试试。", ex);
            return;
        }

        if (_person is null)
        {
            // 还没填姓名：先记住选择，创建人物卡后自动导入
            _pendingAvatarSource = dialog.FileName;
            ClearAvatarError();
            ApplyAvatarPreview();
            return;
        }

        try
        {
            _avatarPath = PersonAvatarStore.Import(_person.Id, dialog.FileName);
            _viewModel.UpdatePerson(_person, CurrentEdit(NameBox.Text.Trim()));
            ClearAvatarError();
            ApplyAvatarPreview();
        }
        catch (Exception ex)
        {
            ShowAvatarError("头像保存失败，换一张图片再试试。", ex);
        }
    }

    private void RemoveAvatar_Click(object sender, RoutedEventArgs e)
    {
        _pendingAvatarSource = null;
        var old = _avatarPath;
        _avatarPath = null;

        if (_person is not null)
        {
            _viewModel.UpdatePerson(_person, CurrentEdit(NameBox.Text.Trim()));
        }

        PersonAvatarStore.Delete(old);
        ClearAvatarError();
        ApplyAvatarPreview();
    }

    private void ApplyAvatarPreview()
    {
        AvatarCircle.Background = UiPalette.Get(_color);
        var initial = NameBox.Text.Trim();
        AvatarInitial.Text = initial.Length == 0 ? "?" : initial[..1];

        var image = _pendingAvatarSource is not null
            ? PersonAvatarStore.LoadFile(_pendingAvatarSource)
            : PersonAvatarStore.Load(_avatarPath);
        if (image is null)
        {
            AvatarImageBrush.ImageSource = null;
            AvatarImageBorder.Visibility = Visibility.Collapsed;
            AvatarInitial.Visibility = Visibility.Visible;
            AvatarClearButton.Visibility = Visibility.Collapsed;
            return;
        }

        AvatarImageBrush.ImageSource = image;
        AvatarImageBorder.Visibility = Visibility.Visible;
        AvatarInitial.Visibility = Visibility.Collapsed;
        AvatarClearButton.Visibility = Visibility.Visible;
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
                DrawColors();
                ApplyAvatarPreview();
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
        var name = NameBox.Text.Trim();
        var picker = new ColorPickerWindow(_color, new ColorPickerOptions
        {
            Title = "自定义人物颜色",
            PreviewTitle = "人物颜色预览",
            PreviewSubtitle = "头像与人物卡使用同一颜色",
            PreviewGlyph = name.Length > 0 ? name[..1] : "人"
        }) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedColor is not { } hex)
        {
            return;
        }

        _color = hex;
        DrawColors();
        ApplyAvatarPreview();
        Apply();
    }

    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (NameBox.Text.Trim().Length == 0)
        {
            ShowError("请填写姓名");
            e.Handled = true;
            return;
        }

        Close();
        e.Handled = true;
    }

    private void ShowError(string? message)
    {
        if (message is null)
        {
            UiHint.ClearErrors(this);
            return;
        }

        UiHint.ShowError(NameBox, message);
    }

    private void ShowAvatarError(string message, Exception? details)
    {
        AvatarHint.Text = details is null ? message : $"{message}\n{details.Message}";
        AvatarHint.Visibility = Visibility.Visible;
    }

    private void ClearAvatarError()
    {
        AvatarHint.Text = "";
        AvatarHint.Visibility = Visibility.Collapsed;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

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
