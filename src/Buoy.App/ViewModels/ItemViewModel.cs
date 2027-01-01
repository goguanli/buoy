using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Buoy.App.Services;
using Buoy.Core;

namespace Buoy.App.ViewModels;

public sealed class CabinetViewModel : ObservableObject
{
    private bool _isSelected;

    public CabinetViewModel(
        Cabinet cabinet,
        int itemCount,
        int depth = 0,
        bool hasChildren = false,
        bool isExpanded = true,
        string? displayPath = null)
    {
        Id = cabinet.Id;
        ParentId = cabinet.ParentId;
        Name = cabinet.Name;
        Color = cabinet.Color;
        SortOrder = cabinet.SortOrder;
        Count = itemCount;
        Depth = depth;
        HasChildren = hasChildren;
        IsExpanded = isExpanded;
        DisplayPath = displayPath ?? cabinet.Name;
    }

    public long Id { get; }
    public long? ParentId { get; }
    public string Name { get; }
    public string Color { get; }
    public int SortOrder { get; }
    public int Count { get; }
    public int ChildCount { get; init; }
    public int Depth { get; }
    public bool HasChildren { get; }
    public bool IsExpanded { get; }
    public string DisplayPath { get; }
    public Thickness Indent => new(Depth * 14, 0, 0, 0);
    public string ToggleGlyph => HasChildren ? (IsExpanded ? "▾" : "▸") : "";
    public string CountText => Count.ToString(CultureInfo.InvariantCulture);
    public string MetaText => $"{Count} 件 · {ChildCount} 个子柜";
    public Brush ColorBrush => UiPalette.Get(Color);
    public Brush ColorSoftBrush => UiPalette.Soft(Color);

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed class ItemViewModel : ObservableObject
{
    private static readonly string[] CategoryPalette =
        ["#4C8DFF", "#B07CFF", "#33D69F", "#F5A524", "#FF7A5C"];

    private static readonly Brush UnfiledBrush = UiPalette.Get("#7F8EA6");
    private static readonly Brush UnfiledSoftBrush = UiPalette.Soft("#7F8EA6");
    private static readonly Brush NormalBrush = UiPalette.Get("#14855F");
    private static readonly Brush NormalSoftBrush = UiPalette.Soft("#14855F", 0x1F);
    private static readonly Brush ShortBrush = UiPalette.Get("#B26B00");
    private static readonly Brush ShortSoftBrush = UiPalette.Soft("#B26B00", 0x1F);

    private bool _isSelected;

    public ItemViewModel(Item item, string cabinetName)
    {
        Id = item.Id;
        CabinetId = item.CabinetId;
        CabinetName = cabinetName;
        Name = item.Name;
        Spot = item.Spot ?? "";
        Quantity = item.Quantity ?? "";
        Note = item.Note ?? "";
        Category = item.Category ?? "";
        Photo = item.Photo ?? "";
        Status = ItemStatus.Normalize(item.Status);
        HasSpot = Spot.Length > 0;
        HasQuantity = Quantity.Length > 0;
        HasNote = Note.Length > 0;
        HasCategory = Category.Length > 0;
        IsOutOfStock = Status == ItemStatus.OutOfStock;
        UpdatedAt = item.UpdatedAt;
        TimeText = item.UpdatedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        SearchText = $"{Name}\n{Spot}\n{Quantity}\n{Note}\n{Category}\n{CabinetName}";

        if (Photo.Length > 0 && ItemPhotoStore.Load(Photo) is { } photo)
        {
            var brush = new ImageBrush(photo) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            PhotoBrush = brush;
        }

        HasPhoto = PhotoBrush is not null;

        if (HasCategory)
        {
            var hex = CategoryPalette[StableHash(Category) % CategoryPalette.Length];
            CategoryBrush = UiPalette.Get(hex);
            CategorySoftBrush = UiPalette.Soft(hex, 0x1C);
        }
        else
        {
            CategoryBrush = UnfiledBrush;
            CategorySoftBrush = UnfiledSoftBrush;
        }

        StatusBrush = IsOutOfStock ? ShortBrush : NormalBrush;
        StatusSoftBrush = IsOutOfStock ? ShortSoftBrush : NormalSoftBrush;
    }

    public string Id { get; }
    public long CabinetId { get; }
    public string CabinetName { get; }
    public string Name { get; }
    public string Spot { get; }
    public string Quantity { get; }
    public string Note { get; }
    public string Category { get; }
    public string Photo { get; }
    public string Status { get; }
    public bool HasSpot { get; }
    public bool HasQuantity { get; }
    public bool HasNote { get; }
    public bool HasCategory { get; }
    public bool HasPhoto { get; }
    public bool IsOutOfStock { get; }
    public DateTimeOffset UpdatedAt { get; }
    public string TimeText { get; }
    public string SearchText { get; }

    /// <summary>有照片时用于缩略图的圆角图像；无照片或加载失败时为 null，界面回落分类图标。</summary>
    public Brush? PhotoBrush { get; }

    public string CategoryText => HasCategory ? Category : "未分类";
    public string QuantityText => HasQuantity ? Quantity : "—";
    public string SpotText => HasSpot ? Spot : "—";
    public string StatusText => IsOutOfStock ? ItemStatus.OutOfStock : ItemStatus.Normal;
    public Brush CategoryBrush { get; }
    public Brush CategorySoftBrush { get; }
    public Brush StatusBrush { get; }
    public Brush StatusSoftBrush { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    private static int StableHash(string value)
    {
        unchecked
        {
            var hash = 17;
            foreach (var ch in value)
            {
                hash = hash * 31 + ch;
            }

            return hash & 0x7FFFFFFF;
        }
    }
}

/// <summary>下拉筛选项：Value 为空表示“全部”。</summary>
public sealed class ItemFilterOption(string value, string label)
{
    public string Value { get; } = value;
    public string Label { get; } = label;

    public override string ToString() => Label;
}

/// <summary>文件柜下拉项：Id 为 0 表示“（顶层）”。Path 为完整层级路径。</summary>
public sealed class CabinetOption(long id, string path)
{
    public long Id { get; } = id;
    public string Path { get; } = path;

    public override string ToString() => Path;
}
