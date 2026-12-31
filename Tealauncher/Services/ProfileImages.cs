using SkiaSharp;

namespace Tealauncher.Services;

public static class ProfileImages
{
    const int CoverWidth = 1200;
    const int CoverHeight = 360;
    const int PackSide = 128;
    const int MaxSourceSide = 8192;
    const int MaxPackBytes = 64 * 1024;
    const int SharedSide = 1600;
    const int MaxSharedBytes = 1000 * 1024;

    static SKBitmap? Open(string path)
    {
        using var codec = SKCodec.Create(path);
        if (codec == null || codec.Info.Width > MaxSourceSide || codec.Info.Height > MaxSourceSide) return null;
        return SKBitmap.Decode(codec);
    }

    static byte[] Render(SKBitmap source, int width, int height, SKEncodedImageFormat format, int quality = 86)
    {
        var scale = Math.Max((float)width / source.Width, (float)height / source.Height);
        var crop = SKRect.Create((source.Width - width / scale) / 2, (source.Height - height / scale) / 2, width / scale, height / scale);
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
        surface.Canvas.DrawBitmap(source, crop, SKRect.Create(width, height), paint);
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(format, quality);
        return data.ToArray();
    }

    public static byte[]? Cover(string path)
    {
        using var source = Open(path);
        return source == null ? null : Render(source, CoverWidth, CoverHeight, SKEncodedImageFormat.Jpeg);
    }

    public static byte[]? Shared(string path)
    {
        using var source = Open(path);
        if (source == null) return null;
        var scale = Math.Min(1f, (float)SharedSide / Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)(source.Width * scale));
        var height = Math.Max(1, (int)(source.Height * scale));
        foreach (var quality in new[] { 88, 75, 60, 40 })
        {
            var image = Render(source, width, height, SKEncodedImageFormat.Jpeg, quality);
            if (image.Length <= MaxSharedBytes) return image;
        }
        return null;
    }

    public static byte[]? Pack(string path)
    {
        try
        {
            using var source = Open(path);
            if (source == null) return null;
            var side = Math.Min(PackSide, Math.Min(source.Width, source.Height));
            var png = Render(source, side, side, SKEncodedImageFormat.Png);
            return png.Length <= MaxPackBytes ? png : Render(source, side, side, SKEncodedImageFormat.Jpeg);
        }
        catch (IOException)
        {
            return null;
        }
    }
}
