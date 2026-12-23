using Avalonia.Media.Imaging;

namespace Tealauncher.Services;

public static class BitmapLoader
{
    public static Bitmap Limited(Stream stream, int maxWidth)
    {
        var bitmap = new Bitmap(stream);
        if (bitmap.PixelSize.Width <= maxWidth) return bitmap;
        bitmap.Dispose();
        stream.Position = 0;
        return Bitmap.DecodeToWidth(stream, maxWidth);
    }
}
