using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Tealauncher.Services;

namespace Tealauncher.Controls;

public sealed class PlayerFace : Control
{
    static readonly string[] DefaultRows =
    [
        "hhhhhhhh",
        "hhhhhhhh",
        "hsssssgh",
        "ssssssss",
        "sweggews",
        "sssnnsss",
        "ssmmmmss",
        "ssssssss"
    ];

    static readonly Dictionary<char, IBrush> DefaultColors = new()
    {
        ['h'] = Brush.Parse("#5B3A1E"),
        ['s'] = Brush.Parse("#D9A77C"),
        ['g'] = Brush.Parse("#D9A77C"),
        ['w'] = Brushes.White,
        ['e'] = Brush.Parse("#2BAFA0"),
        ['n'] = Brush.Parse("#A98262"),
        ['m'] = Brush.Parse("#7A4334")
    };

    public static readonly StyledProperty<string?> UsernameProperty =
        AvaloniaProperty.Register<PlayerFace, string?>(nameof(Username));

    HeadImage? _head;

    static PlayerFace()
    {
        AffectsRender<PlayerFace>(UsernameProperty);
    }

    public string? Username
    {
        get => GetValue(UsernameProperty);
        set => SetValue(UsernameProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == UsernameProperty) _ = LoadAsync(Username);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _ = LoadAsync(Username);
    }

    async Task LoadAsync(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            _head = null;
            return;
        }
        var head = await McImages.HeadAsync(name);
        if (Username != name) return;
        _head = head;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        if (_head is { } head)
        {
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            {
                context.DrawImage(head.Face, area);
                if (head.Hat != null) context.DrawImage(head.Hat, area);
            }
            return;
        }
        using (context.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased }))
        {
            var cell = area.Width / 8;
            for (var y = 0; y < 8; y++)
                for (var x = 0; x < 8; x++)
                    context.FillRectangle(DefaultColors[DefaultRows[y][x]], new Rect(x * cell, y * cell, cell, cell));
        }
    }
}
