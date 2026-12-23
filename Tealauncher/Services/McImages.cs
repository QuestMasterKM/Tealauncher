using System.IO.Compression;
using Avalonia;
using Avalonia.Media.Imaging;
using Tealauncher.Core;
using Tealauncher.Core.Social;

namespace Tealauncher.Services;

public sealed record HeadImage(Bitmap Face, Bitmap? Hat);

public static class McImages
{
    static readonly BoundedCache<string, Task<HeadImage?>> Heads = new(64, StringComparer.OrdinalIgnoreCase);
    static readonly BoundedCache<string, Bitmap?> Items = new(512);
    static readonly BoundedCache<string, ZipArchive?> Jars = new(2, onEvict: zip => zip?.Dispose());
    static readonly object Gate = new();

    public static Task<HeadImage?> HeadAsync(string name)
    {
        lock (Gate)
        {
            if (!Heads.TryGet(name, out var task))
            {
                task = LoadHeadAsync(name);
                Heads.Set(name, task);
            }
            return task;
        }
    }

    static async Task<HeadImage?> LoadHeadAsync(string name)
    {
        var png = await SkinService.SkinPngAsync(name, CancellationToken.None);
        if (png == null) return null;
        try
        {
            using var stream = new MemoryStream(png);
            using var bitmap = new Bitmap(stream);
            if (bitmap.PixelSize.Width < 64) return null;
            var scale = bitmap.PixelSize.Width / 64;
            var hatRect = new PixelRect(40 * scale, 8 * scale, 8 * scale, 8 * scale);
            return new HeadImage(Scale(bitmap, new PixelRect(8 * scale, 8 * scale, 8 * scale, 8 * scale), 64, true),
                HasTransparency(bitmap, hatRect) ? Scale(bitmap, hatRect, 64) : null);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static Bitmap? Item(string minecraftVersion, string id)
    {
        var key = minecraftVersion + "|" + id;
        lock (Gate)
        {
            if (Items.TryGet(key, out var cached)) return cached;
            Bitmap? result = null;
            try
            {
                var jar = Jar(minecraftVersion);
                var shortId = id.Contains(':') ? id[(id.IndexOf(':') + 1)..] : id;
                foreach (var candidate in new[] { $"item/{shortId}", $"block/{shortId}", $"block/{shortId}_front", $"block/{shortId}_side", $"block/{shortId}_top" })
                {
                    var entry = jar?.GetEntry($"assets/minecraft/textures/{candidate}.png");
                    if (entry == null) continue;
                    using var s = entry.Open();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    ms.Position = 0;
                    using var bmp = new Bitmap(ms);
                    var side = Math.Min(bmp.PixelSize.Width, bmp.PixelSize.Height);
                    result = Scale(bmp, new PixelRect(0, 0, side, side), 32);
                    break;
                }
            }
            catch (Exception)
            {
                result = null;
            }
            Items.Set(key, result);
            return result;
        }
    }

    static ZipArchive? Jar(string version)
    {
        if (Jars.TryGet(version, out var zip)) return zip;
        var path = Path.Combine(AppPaths.Versions, version, version + ".jar");
        try
        {
            zip = File.Exists(path) ? ZipFile.OpenRead(path) : null;
        }
        catch (Exception)
        {
            zip = null;
        }
        Jars.Set(version, zip);
        return zip;
    }

    static unsafe uint[] Pixels(Bitmap source)
    {
        var w = source.PixelSize.Width;
        var h = source.PixelSize.Height;
        var pixels = new uint[w * h];
        fixed (uint* p = pixels)
            source.CopyPixels(new PixelRect(0, 0, w, h), (IntPtr)p, pixels.Length * 4, w * 4);
        return pixels;
    }

    static bool HasTransparency(Bitmap source, PixelRect rect)
    {
        var pixels = Pixels(source);
        var w = source.PixelSize.Width;
        for (var y = rect.Y; y < rect.Bottom; y++)
            for (var x = rect.X; x < rect.Right; x++)
                if (pixels[y * w + x] >> 24 != 0xFF) return true;
        return false;
    }

    public static unsafe Bitmap Scale(Bitmap source, PixelRect rect, int size, bool opaque = false)
    {
        var w = source.PixelSize.Width;
        var h = source.PixelSize.Height;
        var pixels = Pixels(source);
        var target = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), source.Format ?? Avalonia.Platform.PixelFormat.Bgra8888, source.AlphaFormat ?? Avalonia.Platform.AlphaFormat.Premul);
        using var fb = target.Lock();
        var dst = (uint*)fb.Address;
        var rowStride = fb.RowBytes / 4;
        for (var y = 0; y < size; y++)
        {
            var sy = rect.Y + y * rect.Height / size;
            for (var x = 0; x < size; x++)
            {
                var sx = rect.X + x * rect.Width / size;
                var px = sx < w && sy < h ? pixels[sy * w + sx] : 0;
                dst[y * rowStride + x] = opaque ? px | 0xFF000000 : px;
            }
        }
        return target;
    }
}
