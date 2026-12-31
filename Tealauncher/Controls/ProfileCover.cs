using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Tealauncher.Controls;

public sealed class ProfileCover : Control
{
    const int Rows = 13;

    static readonly int[] Trees = [9, 16, 47, 71, 78, 102, 131, 140];

    static readonly IBrush Sky = Brush.Parse("#8FC1E9");
    static readonly IBrush Hills = Brush.Parse("#6E9F7B");
    static readonly IBrush Grass = Brush.Parse("#5DA63A");
    static readonly IBrush Wood = Brush.Parse("#5E3C20");

    public static readonly StyledProperty<Bitmap?> PictureProperty =
        AvaloniaProperty.Register<ProfileCover, Bitmap?>(nameof(Picture));

    static ProfileCover()
    {
        AffectsRender<ProfileCover>(PictureProperty);
        ClipToBoundsProperty.OverrideDefaultValue<ProfileCover>(true);
    }

    public Bitmap? Picture
    {
        get => GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        if (area.Width <= 0 || area.Height <= 0) return;
        if (Picture is { } picture)
        {
            var scale = Math.Max(area.Width / picture.Size.Width, area.Height / picture.Size.Height);
            var size = new Size(area.Width / scale, area.Height / scale);
            var source = new Rect(new Point((picture.Size.Width - size.Width) / 2, (picture.Size.Height - size.Height) / 2), size);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
                context.DrawImage(picture, source, area);
            return;
        }
        using (context.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased }))
            DrawLandscape(context, area);
    }

    static void DrawLandscape(DrawingContext context, Rect area)
    {
        context.FillRectangle(Sky, area);
        var cell = area.Height / Rows;
        var columns = (int)Math.Ceiling(area.Width / cell);
        void Fill(IBrush brush, double x, double y, double width, double height) =>
            context.FillRectangle(brush, new Rect(x * cell, y * cell, width * cell, height * cell));
        for (var x = 0; x < columns; x++)
        {
            var top = Math.Round(5.5 + 4.2 * Math.Sin(x * 0.085 + 3.6) + 1.2 * Math.Sin(x * 0.31));
            Fill(Hills, x, top, 1, Rows - top);
        }
        Fill(Grass, 0, Rows - 1, columns, 1);
        foreach (var x in Trees.TakeWhile(x => x < columns))
        {
            Fill(Wood, x + 2, 7, 1, 5);
            Fill(Grass, x, 5.5, 5, 2.5);
            Fill(Grass, x + 1, 4, 3, 1.5);
        }
    }
}
