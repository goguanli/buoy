using System;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Buoy.Data;

namespace Buoy.App.Services;

/// <summary>
/// 物品照片文件：统一放在数据目录下的 item-photos（数据目录跟随程序目录），数据库只存文件名。
/// 照片为可选信息，读取失败时返回 null，界面回落到分类图标。
/// </summary>
public static class ItemPhotoStore
{
    public const int ThumbnailDecodeWidth = 320;

    public const string UnsupportedFormatMessage = "不支持的图片格式，请选择 PNG、JPG、BMP、GIF 或 WEBP 图片。";

    public const string UnreadableMessage = "无法读取这张图片，请换一张 PNG、JPG、BMP、GIF 或 WEBP 图片。";

    private static readonly string[] AllowedExtensions =
        [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];

    public static string RootDirectory => Path.Combine(BuoyPaths.DataRoot, "item-photos");

    public static string SupportedFileFilter =>
        "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|所有文件|*.*";

    public static bool IsSupported(string path) =>
        Array.IndexOf(AllowedExtensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;

    /// <summary>导入所选图片，返回要写入数据库的文件名；同 id 旧照片会被替换。</summary>
    public static string Import(string itemId, string sourcePath)
    {
        if (!IsSupported(sourcePath))
        {
            throw new NotSupportedException(UnsupportedFormatMessage);
        }

        // 先确认图片能解码：坏图不落盘，也不动已有照片
        if (LoadFile(sourcePath) is null)
        {
            throw new NotSupportedException(UnreadableMessage);
        }

        Directory.CreateDirectory(RootDirectory);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        var fileName = itemId + extension;
        var destination = Path.Combine(RootDirectory, fileName);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(sourcePath, temporary, overwrite: true);
            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }

        // 新图落盘后再清掉同 id 的旧扩展名文件，复制失败不会丢失原照片
        foreach (var existing in Directory.EnumerateFiles(RootDirectory, itemId + ".*"))
        {
            if (!string.Equals(existing, destination, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(existing);
            }
        }

        return fileName;
    }

    /// <summary>按数据库里的文件名加载照片缩略图。</summary>
    public static ImageSource? Load(string? storedFileName) => string.IsNullOrWhiteSpace(storedFileName)
        ? null
        : LoadFile(Path.Combine(RootDirectory, storedFileName));

    /// <summary>
    /// 加载指定路径的图片；缺失、损坏或系统无法解码时返回 null。
    /// 按 EXIF 方向转正（手机竖拍照片），并按缩略图尺寸解码，避免每次刷新都解整张大图。
    /// </summary>
    public static ImageSource? LoadFile(string path, int decodePixelWidth = ThumbnailDecodeWidth)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var isJpeg = IsJpeg(path);
            var header = isJpeg ? ReadJpegHeader(path) : null;
            var orientation = header?.Orientation ?? 1;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            if (decodePixelWidth > 0)
            {
                if (isJpeg)
                {
                    // 小图不放大；长边压到上限以内
                    if (header is { } info && Math.Max(info.Width, info.Height) > decodePixelWidth)
                    {
                        if (info.Width >= info.Height)
                        {
                            image.DecodePixelWidth = decodePixelWidth;
                        }
                        else
                        {
                            image.DecodePixelHeight = decodePixelWidth;
                        }
                    }
                }
                else
                {
                    image.DecodePixelWidth = decodePixelWidth;
                }
            }

            image.Rotation = orientation switch
            {
                3 => Rotation.Rotate180,
                5 or 6 or 7 => Rotation.Rotate90,
                8 => Rotation.Rotate270,
                _ => Rotation.Rotate0
            };
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            ImageSource result = image;
            var flipX = orientation is 2 or 5;
            var flipY = orientation is 4 or 7;
            if (flipX || flipY)
            {
                var transform = new ScaleTransform(flipX ? -1 : 1, flipY ? -1 : 1);
                transform.Freeze();
                var flipped = new TransformedBitmap(image, transform);
                flipped.Freeze();
                result = flipped;
            }

            return result;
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

    private static bool IsJpeg(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    }

    private static (int Width, int Height, int Orientation)? ReadJpegHeader(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.None);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            var frame = decoder.Frames[0];
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            if (width <= 0 || height <= 0)
            {
                return null;
            }

            var orientation = 1;
            try
            {
                if (frame.Metadata is BitmapMetadata metadata && metadata.GetQuery("/app1/ifd/{ushort=274}") is { } raw)
                {
                    orientation = Convert.ToInt32(raw, CultureInfo.InvariantCulture);
                }
            }
            catch
            {
                orientation = 1;
            }

            return (width, height, orientation);
        }
        catch
        {
            return null;
        }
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
