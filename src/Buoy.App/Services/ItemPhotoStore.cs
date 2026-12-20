using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Buoy.App.Services;

/// <summary>
/// 物品照片文件：统一放在 %APPDATA%\Buoy\item-photos，数据库只存文件名。
/// 照片为可选信息，读取失败时返回 null，界面回落到分类图标。
/// </summary>
public static class ItemPhotoStore
{
    private static readonly string[] AllowedExtensions =
        [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];

    public static string RootDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Buoy",
        "item-photos");

    public static string SupportedFileFilter =>
        "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|所有文件|*.*";

    public static bool IsSupported(string path) =>
        Array.IndexOf(AllowedExtensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;

    /// <summary>导入所选图片，返回要写入数据库的文件名；同 id 旧照片会被替换。</summary>
    public static string Import(string itemId, string sourcePath)
    {
        if (!IsSupported(sourcePath))
        {
            throw new NotSupportedException("不支持的图片格式，请选择 PNG、JPG、BMP、GIF 或 WEBP 图片。");
        }

        Directory.CreateDirectory(RootDirectory);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        var fileName = itemId + extension;
        var destination = Path.Combine(RootDirectory, fileName);

        foreach (var existing in Directory.EnumerateFiles(RootDirectory, itemId + ".*"))
        {
            if (!string.Equals(existing, destination, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(existing);
            }
        }

        File.Copy(sourcePath, destination, overwrite: true);
        return fileName;
    }

    /// <summary>按数据库里的文件名加载照片。</summary>
    public static ImageSource? Load(string? storedFileName) => storedFileName is null
        ? null
        : LoadFile(Path.Combine(RootDirectory, storedFileName));

    /// <summary>加载指定路径的图片；损坏或缺失时返回 null。</summary>
    public static ImageSource? LoadFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public static void Delete(string? storedFileName)
    {
        if (string.IsNullOrWhiteSpace(storedFileName))
        {
            return;
        }

        TryDelete(Path.Combine(RootDirectory, storedFileName));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 文件被占用时忽略，下次导入会覆盖
        }
    }
}
