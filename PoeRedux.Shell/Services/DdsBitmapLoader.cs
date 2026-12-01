using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Runtime.InteropServices;

namespace PoeRedux.Services;

public static class DdsBitmapLoader
{
    public static Bitmap ToBitmap(DdsImage image)
    {
        var bmp = new WriteableBitmap(
            new PixelSize(image.Width, image.Height),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Unpremul);

        using var fb = bmp.Lock();
        int rowBytes = image.Width * 4;
        if (fb.RowBytes == rowBytes)
        {
            Marshal.Copy(image.RgbaPixels, 0, fb.Address, image.RgbaPixels.Length);
        }
        else
        {
            for (int y = 0; y < image.Height; y++)
                Marshal.Copy(image.RgbaPixels, y * rowBytes, fb.Address + y * fb.RowBytes, rowBytes);
        }
        return bmp;
    }
}
