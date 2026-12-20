using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Buoy.App.Services;

/// <summary>
/// 人物头像文件：统一放在 %APPDATA%\Buoy\avatars，数据库只存文件名。
/// 读取失败或文件被删时返回 null，界面自动回落到首字圆形头像。
/// </summary>
public static class PersonAvatarStore
{
    private static readonly string[] AllowedExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif"];

    public static string RootDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Buoy",
        "avatars");

    public static bool IsSupported(string path) =>
        Array.IndexOf(AllowedExtensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;

    /// <summary>导入所选图片，返回数据库要保存的文件名；同名旧头像会被替换。</summary>
    public static string Import(string personId, string sourcePath)
    {
        Directory.CreateDirectory(RootDirectory);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (!IsSupported(sourcePath))
        {
            throw new NotSupportedException($"不支持的图片格式：{extension}");
        }

        var fileName = personId + extension;
        var destination = Path.Combine(RootDirectory, fileName);

        // 换了格式（png → jpg）时清掉旧文件，避免同一人物残留多份
        foreach (var existing in Directory.EnumerateFiles(RootDirectory, personId + ".*"))
        {
            if (!string.Equals(existing, destination, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(existing);
            }
        }

        File.Copy(sourcePath, destination, overwrite: true);
        return fileName;
    }

    /// <summary>按数据库里的文件名加载头像。</summary>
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

        var path = Path.Combine(RootDirectory, storedFileName);
        TryDelete(path);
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
            // 文件被占用时忽略，下次保存会覆盖
        }
    }
}
