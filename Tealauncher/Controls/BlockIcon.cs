using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Tealauncher.Services;

namespace Tealauncher.Controls;

public sealed class BlockIcon : Control
{
    public static readonly StyledProperty<string?> BadgeProperty =
        AvaloniaProperty.Register<BlockIcon, string?>(nameof(Badge));

    static readonly Dictionary<string, IBrush> BrushCache = [];

    static readonly IBrush[] Grass = [Brush("#5E9D34"), Brush("#6FB43D"), Brush("#4E8A2A"), Brush("#7CC447")];
    static readonly IBrush[] Dirt = [Brush("#8B5E3C"), Brush("#7A5032"), Brush("#9C6B45"), Brush("#6B4429")];

    public static readonly StyledProperty<string?> KindProperty =
        AvaloniaProperty.Register<BlockIcon, string?>(nameof(Kind));

    public static readonly StyledProperty<string?> ImagePathProperty =
        AvaloniaProperty.Register<BlockIcon, string?>(nameof(ImagePath));

    public static readonly IReadOnlyList<string> Kinds = ["grass", "dirt", "stone", "cobblestone", "planks", "obsidian", "tnt", "chest", "diamond"];

    static readonly BoundedCache<string, (DateTime Stamp, Bitmap Bitmap)> ImageCache = new(128);

    static BlockIcon()
    {
        AffectsRender<BlockIcon>(BadgeProperty, KindProperty, ImagePathProperty);
    }

    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string? ImagePath
    {
        get => GetValue(ImagePathProperty);
        set => SetValue(ImagePathProperty, value);
    }

    static Bitmap? LoadImage(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        var stamp = File.GetLastWriteTimeUtc(path);
        if (ImageCache.TryGet(path, out var cached) && cached.Stamp == stamp) return cached.Bitmap;
        try
        {
            using var stream = File.OpenRead(path);
            var bitmap = Bitmap.DecodeToWidth(stream, 128);
            ImageCache.Set(path, (stamp, bitmap));
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public string? Badge
    {
        get => GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        var ox = (Bounds.Width - size) / 2;
        var oy = (Bounds.Height - size) / 2;
        var kind = Kind ?? "grass";
        var image = kind == "custom" ? LoadImage(ImagePath) : null;
        if (image != null)
        {
            context.DrawImage(image, new Rect(ox, oy, size, size));
        }
        else
        {
            DrawBlock(context, kind, new Rect(ox, oy, size, size));
        }

        if (string.IsNullOrEmpty(Badge)) return;
        var d = size * 0.42;
        var center = new Point(ox + size - d / 2, oy + size - d / 2);
        context.DrawEllipse(BadgeBrush(Badge), new Pen(Brush("#1B1C1F"), Math.Max(1, size / 32)), center, d / 2, d / 2);
        var text = new FormattedText(Badge[..1], CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), d * 0.62, Brushes.White);
        context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
    }

    public static void DrawBlock(DrawingContext context, string? kind, Rect area)
    {
        var px = area.Width / 8;
        if (kind == null || kind == "grass" || !Kinds.Contains(kind)) DrawGrass(context, area.X, area.Y, px);
        else DrawPattern(context, kind, area.X, area.Y, px);
    }

    static void DrawGrass(DrawingContext context, double ox, double oy, double px)
    {
        var seed = 7;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                seed = (seed * 1103515245 + 12345) & 0x7fffffff;
                var r = seed >> 16;
                var grassDepth = 2 + ((x * 5 + 3) % 3 == 0 ? 1 : 0);
                var brush = y < grassDepth ? Grass[r % Grass.Length] : Dirt[r % Dirt.Length];
                context.FillRectangle(brush, new Rect(ox + x * px, oy + y * px, Math.Ceiling(px), Math.Ceiling(px)));
            }
        }
    }

    static void DrawPattern(DrawingContext context, string kind, double ox, double oy, double px)
    {
        var seed = kind.Length * 31 + 7;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                seed = (seed * 1103515245 + 12345) & 0x7fffffff;
                var r = seed >> 16;
                var color = kind switch
                {
                    "tnt" => y is 3 or 4 ? (x is 0 or 7 ? "#DDDDDD" : (x + y) % 2 == 0 ? "#222222" : "#EEEEEE") : r % 3 == 0 ? "#B3271B" : "#DB3A28",
                    "chest" => y == 3 ? "#3B2A14" : (y is 2 or 4) && x is 3 or 4 ? "#C9C9C9" : x is 0 or 7 || y is 0 or 7 ? "#5E3F1C" : r % 2 == 0 ? "#A06B2C" : "#B37A36",
                    "diamond" => (x * 3 + y * 5 + r) % 7 == 0 ? "#5DECF5" : r % 4 == 0 ? "#6B6B6B" : "#7D7D7D",
                    "dirt" => (r % 4) switch { 0 => "#8B5E3C", 1 => "#7A5032", 2 => "#9C6B45", _ => "#6B4429" },
                    "stone" => (r % 4) switch { 0 => "#7D7D7D", 1 => "#747474", 2 => "#878787", _ => "#6A6A6A" },
                    "cobblestone" => (x + y * 3) % 5 == 0 ? "#4A4A4A" : r % 3 == 0 ? "#8E8E8E" : "#7A7A7A",
                    "planks" => y % 3 == 2 ? "#6E5530" : r % 3 == 0 ? "#AD8B55" : "#A0824D",
                    "obsidian" => (r % 4) switch { 0 => "#140F1E", 1 => "#1E1530", 2 => "#2B1F45", _ => "#0C0814" },
                    _ => "#888888"
                };
                context.FillRectangle(Brush(color), new Rect(ox + x * px, oy + y * px, Math.Ceiling(px), Math.Ceiling(px)));
            }
        }
    }

    static IBrush BadgeBrush(string badge) => badge switch
    {
        "Forge" => Brush("#3A5A8C"),
        "NeoForge" => Brush("#D9792B"),
        "Fabric" => Brush("#B8A47A"),
        "Quilt" => Brush("#8E5BC9"),
        _ => Brush("#2BB3A3")
    };

    static IBrush Brush(string hex)
    {
        if (!BrushCache.TryGetValue(hex, out var brush))
            BrushCache[hex] = brush = new ImmutableSolidColorBrush(Color.Parse(hex));
        return brush;
    }
}
