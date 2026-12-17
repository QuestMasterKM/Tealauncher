using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Tealauncher.Controls;

public sealed class SkinPreview : Control
{
    public static readonly StyledProperty<Bitmap?> SkinProperty = AvaloniaProperty.Register<SkinPreview, Bitmap?>(nameof(Skin));
    public static readonly StyledProperty<Bitmap?> CapeProperty = AvaloniaProperty.Register<SkinPreview, Bitmap?>(nameof(Cape));
    public static readonly StyledProperty<bool> SlimProperty = AvaloniaProperty.Register<SkinPreview, bool>(nameof(Slim));
    public static readonly StyledProperty<bool> AutoRotateProperty = AvaloniaProperty.Register<SkinPreview, bool>(nameof(AutoRotate), true);

    readonly DispatcherTimer _timer;
    double _yaw = 0.55;
    double _pitch = 0.12;
    Point? _drag;
    DateTime _lastInteraction = DateTime.MinValue;

    static SkinPreview()
    {
        AffectsRender<SkinPreview>(SkinProperty, CapeProperty, SlimProperty);
        ClipToBoundsProperty.OverrideDefaultValue<SkinPreview>(true);
    }

    public SkinPreview()
    {
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) =>
        {
            if (!AutoRotate || _drag != null || (DateTime.Now - _lastInteraction).TotalSeconds < 3) return;
            _yaw += 0.015;
            InvalidateVisual();
        });
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
    }

    public Bitmap? Skin { get => GetValue(SkinProperty); set => SetValue(SkinProperty, value); }
    public Bitmap? Cape { get => GetValue(CapeProperty); set => SetValue(CapeProperty, value); }
    public bool Slim { get => GetValue(SlimProperty); set => SetValue(SlimProperty, value); }
    public bool AutoRotate { get => GetValue(AutoRotateProperty); set => SetValue(AutoRotateProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _drag = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag is not { } start) return;
        var p = e.GetPosition(this);
        _yaw += (p.X - start.X) * 0.012;
        _pitch = Math.Clamp(_pitch + (p.Y - start.Y) * 0.008, -0.9, 0.9);
        _drag = p;
        _lastInteraction = DateTime.Now;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = null;
        _lastInteraction = DateTime.Now;
        e.Pointer.Capture(null);
    }

    readonly record struct Face(Bitmap Texture, Rect Source, Vector3 Origin, Vector3 U, Vector3 V, double Depth);

    public override void Render(DrawingContext context)
    {
        var skin = Skin;
        if (skin == null || Bounds.Width < 10 || Bounds.Height < 10) return;
        var legacy = skin.PixelSize.Height * 2 == skin.PixelSize.Width;
        var k = skin.PixelSize.Width / 64.0;
        var arm = Slim ? 3 : 4;
        var faces = new List<Face>();
        var rotation = Matrix4x4.CreateRotationY((float)_yaw) * Matrix4x4.CreateRotationX((float)_pitch);

        void Box(Bitmap tex, double scale, float x0, float y0, float z0, float w, float h, float d, int u, int v, float inflate, bool mirror = false)
        {
            float x1 = x0 + w, y1 = y0 + h, z1 = z0 + d;
            x0 -= inflate; y0 -= inflate; z0 -= inflate; x1 += inflate; y1 += inflate; z1 += inflate;
            var W = x1 - x0;
            var H = y1 - y0;
            var D = z1 - z0;
            Rect R(double ru, double rv, double rw, double rh) => new(ru * scale, rv * scale, rw * scale, rh * scale);
            void Add(Rect src, Vector3 o, Vector3 du, Vector3 dv)
            {
                if (mirror)
                {
                    o += du;
                    du = -du;
                }
                var c = Vector3.Transform(o + du / 2 + dv / 2, rotation);
                faces.Add(new Face(tex, src, o, du, dv, c.Z));
            }
            Add(R(u + d, v + d, w, h), new(x0, y1, z1), new(W, 0, 0), new(0, -H, 0));
            Add(R(u + d + w + d, v + d, w, h), new(x1, y1, z0), new(-W, 0, 0), new(0, -H, 0));
            Add(R(u, v + d, d, h), new(x0, y1, z0), new(0, 0, D), new(0, -H, 0));
            Add(R(u + d + w, v + d, d, h), new(x1, y1, z1), new(0, 0, -D), new(0, -H, 0));
            Add(R(u + d, v, w, d), new(x0, y1, z0), new(W, 0, 0), new(0, 0, D));
            Add(R(u + d + w, v, w, d), new(x0, y0, z1), new(W, 0, 0), new(0, 0, -D));
        }

        const float o = 0.5f;
        Box(skin, k, -4, 24, -4, 8, 8, 8, 0, 0, 0);
        Box(skin, k, -4, 12, -2, 8, 12, 4, 16, 16, 0);
        Box(skin, k, -4 - arm, 12, -2, arm, 12, 4, 40, 16, 0);
        Box(skin, k, -4, 0, -2, 4, 12, 4, 0, 16, 0);
        if (legacy)
        {
            Box(skin, k, 4, 12, -2, arm, 12, 4, 40, 16, 0, true);
            Box(skin, k, 0, 0, -2, 4, 12, 4, 0, 16, 0, true);
        }
        else
        {
            Box(skin, k, 4, 12, -2, arm, 12, 4, 32, 48, 0);
            Box(skin, k, 0, 0, -2, 4, 12, 4, 16, 48, 0);
        }
        Box(skin, k, -4, 24, -4, 8, 8, 8, 32, 0, o);
        if (!legacy)
        {
            Box(skin, k, -4, 12, -2, 8, 12, 4, 16, 32, o * 0.5f);
            Box(skin, k, -4 - arm, 12, -2, arm, 12, 4, 40, 32, o * 0.5f);
            Box(skin, k, 4, 12, -2, arm, 12, 4, 48, 48, o * 0.5f);
            Box(skin, k, -4, 0, -2, 4, 12, 4, 0, 32, o * 0.5f);
            Box(skin, k, 0, 0, -2, 4, 12, 4, 0, 48, o * 0.5f);
        }
        if (Cape is { } cape)
        {
            var ck = cape.PixelSize.Width / 64.0;
            Box(cape, ck, -5, 8, -3.2f, 10, 16, 1, 0, 0, 0);
        }

        var size = Math.Min(Bounds.Width, Bounds.Height);
        var scale = (float)(size / 40.0);
        var center = new Vector2((float)Bounds.Width / 2, (float)Bounds.Height / 2 + 16 * scale);
        Vector2 Project(Vector3 p)
        {
            var r = Vector3.Transform(p, rotation);
            return new Vector2(center.X + r.X * scale, center.Y - r.Y * scale);
        }

        using var _ = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None, EdgeMode = EdgeMode.Aliased });
        foreach (var f in faces.OrderBy(f => f.Depth))
        {
            var po = Project(f.Origin);
            var pu = Project(f.Origin + f.U) - po;
            var pv = Project(f.Origin + f.V) - po;
            if (pu.X * pv.Y - pu.Y * pv.X <= 0.0001f) continue;
            var m = new Matrix(pu.X, pu.Y, pv.X, pv.Y, po.X, po.Y);
            using (context.PushTransform(m))
                context.DrawImage(f.Texture, f.Source, new Rect(0, 0, 1, 1));
        }
    }
}
