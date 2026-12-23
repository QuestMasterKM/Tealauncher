using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Tealauncher.Appearance;
using Tealauncher.Services;

namespace Tealauncher.Controls;

public static class IconStyles
{
    public static readonly IReadOnlyList<string> All = ["color", "mono", "pixel", "win95", "none"];

    static string _current = "color";

    public static string Current
    {
        get => _current;
        set
        {
            _current = All.Contains(value) ? value : "color";
            Changed?.Invoke();
        }
    }

    public static event Action? Changed;
}

public sealed class AppIcon : Control
{
    public static readonly StyledProperty<string?> KindProperty =
        AvaloniaProperty.Register<AppIcon, string?>(nameof(Kind));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<AppIcon, IBrush?>(nameof(Foreground));

    static readonly BoundedCache<string, RenderTargetBitmap> PixelCache = new(128);

    static AppIcon()
    {
        AffectsRender<AppIcon>(KindProperty, ForegroundProperty);
        WidthProperty.OverrideDefaultValue<AppIcon>(16);
        HeightProperty.OverrideDefaultValue<AppIcon>(16);
    }

    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        IconStyles.Changed += OnStyleChanged;
        ThemeManager.Changed += OnStyleChanged;
        IsVisible = IconStyles.Current != "none";
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        IconStyles.Changed -= OnStyleChanged;
        ThemeManager.Changed -= OnStyleChanged;
    }

    void OnStyleChanged()
    {
        IsVisible = IconStyles.Current != "none";
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (string.IsNullOrEmpty(Kind)) return;
        if (Application.Current?.FindResource("Icon" + Kind) is not Geometry geometry) return;
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        var style = IconStyles.Current;
        var color = Foreground is ISolidColorBrush solid && style is "color" or "mono" ? solid.Color : ColorFor(Kind, style);

        if (style is "pixel" or "win95")
        {
            var res = style == "win95" ? 16 : 10;
            var bitmap = Pixelate(Kind, geometry, color, res, style == "win95");
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                context.DrawImage(bitmap, new Rect(0, 0, res, res), new Rect((Bounds.Width - size) / 2, (Bounds.Height - size) / 2, size, size));
            return;
        }

        var scale = size / 24.0;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation((Bounds.Width - size) / 2, (Bounds.Height - size) / 2)))
            context.DrawGeometry(new ImmutableSolidColorBrush(color), null, geometry);
    }

    static RenderTargetBitmap Pixelate(string kind, Geometry geometry, Color color, int res, bool shadow)
    {
        var key = $"{kind}:{res}:{color}:{shadow}";
        if (PixelCache.TryGet(key, out var cached)) return cached;
        var bitmap = new RenderTargetBitmap(new PixelSize(res, res));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            var s = res / 24.0;
            if (shadow)
            {
                using (ctx.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(1, 1)))
                    ctx.DrawGeometry(Brushes.Black, null, geometry);
            }
            using (ctx.PushTransform(Matrix.CreateScale(s, s)))
                ctx.DrawGeometry(new ImmutableSolidColorBrush(color), null, geometry);
        }
        PixelCache.Set(key, bitmap);
        return bitmap;
    }

    static Color ColorFor(string kind, string style)
    {
        var theme = ThemeManager.Current.Colors;
        var accent = ThemeManager.ParseColor(theme.Accent, Colors.Teal);
        var text = ThemeManager.ParseColor(theme.Text, Colors.White);
        if (style == "mono") return ThemeManager.ParseColor(theme.MutedText, Colors.Gray);
        if (style == "win95")
        {
            return kind switch
            {
                "Play" or "Plus" or "Export" or "Shortcut" or "Download" => Color.Parse("#008000"),
                "Stop" or "Delete" => Color.Parse("#C00000"),
                "Folder" or "Help" or "Note" or "Archive" or "Bell" => Color.Parse("#E0C000"),
                _ => Color.Parse("#000080")
            };
        }
        return kind switch
        {
            "Play" or "Plus" or "Export" or "Shortcut" or "Download" => ThemeManager.ParseColor(theme.Success, Colors.Green),
            "Stop" or "Delete" => ThemeManager.ParseColor(theme.Danger, Colors.Red),
            "Folder" or "Help" or "Archive" or "Bell" => ThemeManager.ParseColor(theme.Warning, Colors.Gold),
            "Edit" or "Copy" or "Log" or "Tag" or "Settings" or "Refresh" => text,
            _ => accent
        };
    }
}
