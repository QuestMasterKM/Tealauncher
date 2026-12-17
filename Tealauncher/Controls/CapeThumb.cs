using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Tealauncher.Controls;

public sealed class CapeThumb : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<CapeThumb, Bitmap?>(nameof(Source));

    static CapeThumb()
    {
        AffectsRender<CapeThumb>(SourceProperty);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Source is not { } bitmap) return;
        var k = bitmap.PixelSize.Width / 64.0;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            context.DrawImage(bitmap, new Rect(1 * k, 1 * k, 10 * k, 16 * k), new Rect(0, 0, Bounds.Width, Bounds.Height));
    }
}
