using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Tealauncher.Appearance;

public static class Textures
{
    public static readonly IReadOnlyList<string> Kinds = ["dirt", "stone", "cobblestone", "planks", "grass", "obsidian"];

    static readonly Dictionary<string, WriteableBitmap> Cache = [];

    public static IBrush Brush(string kind, double darken = 0, int tile = 64)
    {
        var bitmap = Bitmap(kind, darken);
        return new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            DestinationRect = new RelativeRect(0, 0, tile, tile, RelativeUnit.Absolute)
        };
    }

    public static WriteableBitmap Bitmap(string kind, double darken = 0)
    {
        var key = kind + ":" + darken.ToString("0.00");
        if (Cache.TryGetValue(key, out var cached)) return cached;
        const int size = 16;
        const int scale = 4;
        var palette = Palette(kind);
        var pixels = new int[size * scale * size * scale];
        var seed = kind.GetHashCode() & 0x7fff;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                seed = (seed * 1103515245 + 12345) & 0x7fffffff;
                var color = PixelColor(kind, x, y, seed, palette);
                color = Darken(color, darken);
                for (var dy = 0; dy < scale; dy++)
                for (var dx = 0; dx < scale; dx++)
                    pixels[(y * scale + dy) * size * scale + x * scale + dx] = color;
            }
        }
        var bitmap = new WriteableBitmap(new PixelSize(size * scale, size * scale), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bitmap.Lock()) Marshal.Copy(pixels, 0, fb.Address, pixels.Length);
        Cache[key] = bitmap;
        return bitmap;
    }

    static int PixelColor(string kind, int x, int y, int seed, uint[] palette)
    {
        var r = seed >> 16;
        switch (kind)
        {
            case "planks":
                var plank = y / 4;
                var edge = y % 4 == 3 || (x + plank * 5) % 16 == 0;
                return (int)(edge ? palette[3] : palette[r % 3]);
            case "cobblestone":
                var cell = ((x / 4) * 7 + (y / 4) * 3 + (x + y) / 5) % 4;
                var crack = (x + y * 3) % 7 == 0 || (x * 2 + y) % 9 == 0;
                return (int)(crack ? palette[3] : palette[(cell + r) % 3]);
            case "grass":
                return (int)palette[r % palette.Length];
            default:
                return (int)palette[r % palette.Length];
        }
    }

    static uint[] Palette(string kind) => kind switch
    {
        "stone" => [0xFF7D7D7D, 0xFF747474, 0xFF878787, 0xFF6A6A6A],
        "cobblestone" => [0xFF7A7A7A, 0xFF8E8E8E, 0xFF686868, 0xFF4A4A4A],
        "planks" => [0xFFA0824D, 0xFF9A7A45, 0xFFAD8B55, 0xFF6E5530],
        "grass" => [0xFF5E9D34, 0xFF6FB43D, 0xFF4E8A2A, 0xFF7CC447],
        "obsidian" => [0xFF140F1E, 0xFF1E1530, 0xFF2B1F45, 0xFF0C0814],
        _ => [0xFF8B5E3C, 0xFF7A5032, 0xFF9C6B45, 0xFF6B4429]
    };

    static int Darken(int argb, double amount)
    {
        if (amount <= 0) return argb;
        var k = 1 - amount;
        var r = (int)(((argb >> 16) & 0xFF) * k);
        var g = (int)(((argb >> 8) & 0xFF) * k);
        var b = (int)((argb & 0xFF) * k);
        return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
    }
}
