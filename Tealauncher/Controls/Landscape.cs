using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Tealauncher.Controls;

public sealed class Landscape : Control
{
    static readonly Dictionary<string, IBrush> Brushes = [];

    static IBrush B(string hex)
    {
        if (!Brushes.TryGetValue(hex, out var brush)) Brushes[hex] = brush = new ImmutableSolidColorBrush(Color.Parse(hex));
        return brush;
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        context.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#4C8FD6"), 0), new GradientStop(Color.Parse("#BFE1F7"), 1) }
        }, new Rect(0, 0, w, h));

        const double s = 24;
        context.FillRectangle(B("#FFF3B0"), new Rect(w * 0.78, h * 0.12, s * 2.5, s * 2.5));
        foreach (var (cx, cy, len) in new[] { (0.12, 0.14, 5), (0.42, 0.08, 7), (0.62, 0.2, 4) })
        {
            context.FillRectangle(B("#F4F8FB"), new Rect(w * cx, h * cy, s * len, s));
            context.FillRectangle(B("#F4F8FB"), new Rect(w * cx + s, h * cy - s * 0.6, s * (len - 2), s * 0.6));
        }

        var columns = (int)Math.Ceiling(w / s) + 1;
        var baseRow = h * 0.62;
        var seed = 12345;
        for (var col = 0; col < columns; col++)
        {
            var x = col * s;
            var height = Math.Round((Math.Sin(col * 0.23) * 2.2 + Math.Sin(col * 0.07 + 1.3) * 3 + Math.Sin(col * 0.51) * 0.8) / 1.0);
            var top = Math.Floor(baseRow / s + height) * s;
            for (var y = top; y < h; y += s)
            {
                seed = (seed * 1103515245 + 12345) & 0x7fffffff;
                var r = (seed >> 16) % 4;
                var depth = (y - top) / s;
                var color = depth switch
                {
                    0 => r < 2 ? "#5E9D34" : "#6FB43D",
                    < 4 => r switch { 0 => "#8B5E3C", 1 => "#7A5032", 2 => "#9C6B45", _ => "#86593A" },
                    _ => r switch { 0 => "#7D7D7D", 1 => "#747474", 2 => "#878787", _ => "#6A6A6A" }
                };
                context.FillRectangle(B(color), new Rect(x, y, s + 0.5, s + 0.5));
            }
            if (col % 11 == 4 && top > s * 5)
            {
                for (var t = 1; t <= 3; t++) context.FillRectangle(B("#6B4E2E"), new Rect(x, top - t * s, s + 0.5, s + 0.5));
                for (var lx = -2; lx <= 2; lx++)
                for (var ly = 3; ly <= 5; ly++)
                {
                    if (Math.Abs(lx) == 2 && ly == 5) continue;
                    context.FillRectangle(B((lx + ly) % 2 == 0 ? "#3F8B2C" : "#4A9A33"), new Rect(x + lx * s, top - ly * s, s + 0.5, s + 0.5));
                }
            }
        }
    }
}
