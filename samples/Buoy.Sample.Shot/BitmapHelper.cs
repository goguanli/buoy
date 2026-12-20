using System;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace Buoy.Sample.Shot;

internal static class ShotBitmap
{
    public static BitmapSource ToBitmapSource(Drawing.Bitmap bitmap)
    {
        var bounds = new Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
        Drawing.Bitmap? normalized = null;
        try
        {
            var source = bitmap;
            if (bitmap.PixelFormat != Drawing.Imaging.PixelFormat.Format32bppArgb)
            {
                normalized = bitmap.Clone(bounds, Drawing.Imaging.PixelFormat.Format32bppArgb);
                source = normalized;
            }

            var data = source.LockBits(bounds, Drawing.Imaging.ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var stride = Math.Abs(data.Stride);
                BitmapSource image;
                if (data.Stride >= 0)
                {
                    image = BitmapSource.Create(
                        source.Width,
                        source.Height,
                        96,
                        96,
                        PixelFormats.Bgra32,
                        null,
                        data.Scan0,
                        stride * source.Height,
                        stride);
                }
                else
                {
                    var pixels = new byte[stride * source.Height];
                    for (var y = 0; y < source.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, (source.Height - 1 - y) * data.Stride), pixels, y * stride, stride);
                    }

                    image = BitmapSource.Create(
                        source.Width,
                        source.Height,
                        96,
                        96,
                        PixelFormats.Bgra32,
                        null,
                        pixels,
                        stride);
                }

                image.Freeze();
                return image;
            }
            finally
            {
                source.UnlockBits(data);
            }
        }
        finally
        {
            normalized?.Dispose();
        }
    }
}
