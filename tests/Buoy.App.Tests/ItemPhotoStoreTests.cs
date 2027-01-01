using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Tests;

/// <summary>物品照片读取：坏图回落、EXIF 方向转正、缩略图解码尺寸。</summary>
public sealed class ItemPhotoStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), $"buoy-photo-test-{Guid.NewGuid():N}");

    public ItemPhotoStoreTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void LoadFile_MissingOrCorrupt_ReturnsNull()
    {
        var result = RunSta(() =>
        {
            var corrupt = Path.Combine(_directory, "corrupt.png");
            File.WriteAllText(corrupt, "not an image");
            return (Missing: ItemPhotoStore.LoadFile(Path.Combine(_directory, "missing.png")),
                Corrupt: ItemPhotoStore.LoadFile(corrupt));
        });

        Assert.Null(result.Missing);
        Assert.Null(result.Corrupt);
    }

    [Fact]
    public void LoadFile_Png_LoadsAtRequestedDecodeWidth()
    {
        var path = Path.Combine(_directory, "sample.png");
        var result = RunSta(() =>
        {
            SavePng(path, 4, 2);
            var native = ItemPhotoStore.LoadFile(path, 0) as BitmapSource;
            var thumb = ItemPhotoStore.LoadFile(path) as BitmapSource;
            return (NativeW: native?.PixelWidth, NativeH: native?.PixelHeight,
                ThumbW: thumb?.PixelWidth, ThumbH: thumb?.PixelHeight);
        });

        Assert.Equal((4, 2, ItemPhotoStore.ThumbnailDecodeWidth, 160), result);
    }

    [Fact]
    public void LoadFile_Jpeg_CapsLongSideAndDoesNotUpscaleSmallImages()
    {
        var big = Path.Combine(_directory, "big.jpg");
        var portrait = Path.Combine(_directory, "portrait.jpg");
        var small = Path.Combine(_directory, "small.jpg");
        var result = RunSta(() =>
        {
            SaveJpeg(big, 800, 400, (_, _) => Colors.Gray, exifOrientation: null);
            SaveJpeg(portrait, 400, 800, (_, _) => Colors.Gray, exifOrientation: null);
            SaveJpeg(small, 16, 8, (_, _) => Colors.Gray, exifOrientation: null);
            var bigThumb = ItemPhotoStore.LoadFile(big) as BitmapSource;
            var portraitThumb = ItemPhotoStore.LoadFile(portrait) as BitmapSource;
            var smallThumb = ItemPhotoStore.LoadFile(small) as BitmapSource;
            return (Big: (bigThumb?.PixelWidth ?? 0, bigThumb?.PixelHeight ?? 0),
                Portrait: (portraitThumb?.PixelWidth ?? 0, portraitThumb?.PixelHeight ?? 0),
                Small: (smallThumb?.PixelWidth ?? 0, smallThumb?.PixelHeight ?? 0));
        });

        Assert.Equal((320, 160), result.Big);
        Assert.Equal((160, 320), result.Portrait);
        Assert.Equal((16, 8), result.Small);
    }

    [Fact]
    public void LoadFile_Jpeg_AppliesExifOrientation()
    {
        var plain = Path.Combine(_directory, "plain.jpg");
        var rotated = Path.Combine(_directory, "rotated.jpg");
        var result = RunSta(() =>
        {
            // 32×16：左半红、右半蓝；orientation=6 需顺时针转 90°，转正后变为 16×32 上半红、下半蓝
            SaveJpeg(plain, 32, 16, (x, _) => x < 16 ? Colors.Red : Colors.Blue, exifOrientation: null);
            SaveJpeg(rotated, 32, 16, (x, _) => x < 16 ? Colors.Red : Colors.Blue, exifOrientation: 6);
            var unchanged = ItemPhotoStore.LoadFile(plain, 0) as BitmapSource;
            var upright = ItemPhotoStore.LoadFile(rotated, 0) as BitmapSource;
            return (Plain: (unchanged?.PixelWidth ?? 0, unchanged?.PixelHeight ?? 0),
                Upright: (upright?.PixelWidth ?? 0, upright?.PixelHeight ?? 0),
                Top: SamplePixel(upright, 8, 4),
                Bottom: SamplePixel(upright, 8, 28));
        });

        Assert.Equal((32, 16), result.Plain);
        Assert.Equal((16, 32), result.Upright);
        Assert.True(result.Top is { R: > 200, G: < 60, B: < 60 }, $"top={result.Top}");
        Assert.True(result.Bottom is { R: < 60, G: < 60, B: > 200 }, $"bottom={result.Bottom}");
    }

    [Fact]
    public void ItemViewModel_UnreadablePhoto_FallsBackToCategoryIcon()
    {
        var result = RunSta(() =>
        {
            var item = new Item
            {
                Id = "item-1",
                CabinetId = 1,
                Name = "测试物品",
                Photo = "missing-" + Guid.NewGuid().ToString("N") + ".png",
                UpdatedAt = DateTimeOffset.Now
            };
            var viewModel = new ItemViewModel(item, "文件柜");
            return (viewModel.Photo, viewModel.HasPhoto, viewModel.PhotoBrush);
        });

        Assert.StartsWith("missing-", result.Photo);
        Assert.False(result.HasPhoto);
        Assert.Null(result.Item3);
    }

    private static (byte R, byte G, byte B) SamplePixel(BitmapSource? source, int x, int y)
    {
        if (source is null)
        {
            return (0, 0, 0);
        }

        var bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        bgra.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return (pixel[2], pixel[1], pixel[0]);
    }

    private static void SavePng(string path, int width, int height)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        Array.Fill(pixels, (byte)200);
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        source.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void SaveJpeg(string path, int width, int height, Func<int, int, Color> colorAt, int? exifOrientation)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var color = colorAt(x, y);
                var offset = y * stride + x * 4;
                pixels[offset] = color.B;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.R;
                pixels[offset + 3] = 255;
            }
        }

        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        source.Freeze();
        var encoder = new JpegBitmapEncoder { QualityLevel = 100 };
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        var bytes = stream.ToArray();
        File.WriteAllBytes(path, exifOrientation is { } orientation ? InsertExifOrientation(bytes, orientation) : bytes);
    }

    private static byte[] InsertExifOrientation(byte[] jpeg, int orientation)
    {
        // APP1(EXIF)：TIFF 头 + 1 个 IFD0 条目（0x0112 Orientation, SHORT）
        var tiff = new byte[8 + 2 + 12 + 4];
        tiff[0] = (byte)'I';
        tiff[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(10), 0x0112);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(18), (ushort)orientation);

        var payload = new byte[6 + tiff.Length];
        payload[0] = (byte)'E';
        payload[1] = (byte)'x';
        payload[2] = (byte)'i';
        payload[3] = (byte)'f';
        tiff.CopyTo(payload, 6);

        var segmentLength = payload.Length + 2;
        var result = new byte[6 + payload.Length + (jpeg.Length - 2)];
        result[0] = 0xFF;
        result[1] = 0xD8;
        result[2] = 0xFF;
        result[3] = 0xE1;
        result[4] = (byte)(segmentLength >> 8);
        result[5] = (byte)(segmentLength & 0xFF);
        payload.CopyTo(result, 6);
        Array.Copy(jpeg, 2, result, 6 + payload.Length, jpeg.Length - 2);
        return result;
    }

    private static T RunSta<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            throw new InvalidOperationException("STA test body failed", error);
        }

        return result;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
