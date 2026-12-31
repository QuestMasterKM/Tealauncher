using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Tealauncher.Services;

namespace Tealauncher.Controls;

public sealed class PackPicture : Control
{
    const int MaxPixels = 512;
    const int PixelArtSize = 64;

    public static readonly StyledProperty<string?> KindProperty =
        AvaloniaProperty.Register<PackPicture, string?>(nameof(Kind));

    public static readonly StyledProperty<string?> ImagePathProperty =
        AvaloniaProperty.Register<PackPicture, string?>(nameof(ImagePath));

    public static readonly StyledProperty<long> StampProperty =
        AvaloniaProperty.Register<PackPicture, long>(nameof(Stamp));

    public static readonly StyledProperty<double> RadiusProperty =
        AvaloniaProperty.Register<PackPicture, double>(nameof(Radius), 6);

    public static readonly StyledProperty<Bitmap?> PictureProperty =
        AvaloniaProperty.Register<PackPicture, Bitmap?>(nameof(Picture));

    static readonly BoundedCache<string, (long Stamp, Bitmap Bitmap)> Images = new(64);

    static PackPicture()
    {
        AffectsRender<PackPicture>(KindProperty, ImagePathProperty, StampProperty, RadiusProperty, PictureProperty);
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

    public long Stamp
    {
        get => GetValue(StampProperty);
        set => SetValue(StampProperty, value);
    }

    public double Radius
    {
        get => GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    public Bitmap? Picture
    {
        get => GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(availableSize.Width, availableSize.Height);
        return double.IsInfinity(side) ? new Size(140, 140) : new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0) return;
        var area = new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side);
        using var clip = context.PushClip(new RoundedRect(area, Radius));
        if (Kind == "custom" && (Picture ?? Load(ImagePath, Stamp)) is { } image)
        {
            var size = image.Size;
            var crop = Math.Min(size.Width, size.Height);
            var source = new Rect((size.Width - crop) / 2, (size.Height - crop) / 2, crop, crop);
            var mode = crop <= PixelArtSize ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode }))
                context.DrawImage(image, source, area);
            return;
        }
        using (context.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased }))
            BlockIcon.DrawBlock(context, Kind == "custom" ? "dirt" : Kind, area);
    }

    static Bitmap? Load(string? path, long stamp)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (Images.TryGet(path, out var cached) && cached.Stamp == stamp) return cached.Bitmap;
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var bitmap = BitmapLoader.Limited(stream, MaxPixels);
            Images.Set(path, (stamp, bitmap));
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
