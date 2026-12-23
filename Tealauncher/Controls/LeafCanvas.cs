using Avalonia;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

namespace Tealauncher.Controls;

public sealed class LeafCanvas : Canvas
{
    static readonly Geometry LeafShape = Geometry.Parse("M 0,-10 C 6,-7 7,3 0,10 C -7,3 -6,-7 0,-10 Z M 0,-8 L 0,9");
    static readonly IBrush[] Greens = [.. new[] { "#7BC47F", "#5FAF6A", "#9AD39A", "#4E9A5B", "#B5DDA4" }
        .SelectMany(hex => new[] { 0.6, 0.7, 0.8 }.Select(opacity => (IBrush)new ImmutableSolidColorBrush(Color.Parse(hex), opacity)))];
    static readonly IBrush Outline = new ImmutableSolidColorBrush(Color.FromArgb(120, 30, 70, 40));

    sealed class Leaf
    {
        public required Path Shape;
        public readonly RotateTransform Rotation = new();
        public readonly TranslateTransform Offset = new();
        public double X, Y, Speed, Sway, Phase, Spin, Angle, Scale;
    }

    readonly List<Leaf> _leaves = [];
    readonly Random _random = new();
    readonly DispatcherTimer _timer;
    DateTime _last = DateTime.UtcNow;

    public LeafCanvas()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Step());
        AttachedToVisualTree += (_, _) =>
        {
            _last = DateTime.UtcNow;
            _timer.Start();
        };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    Leaf Spawn(bool anywhere)
    {
        var shape = new Path
        {
            Data = LeafShape,
            Fill = Greens[_random.Next(Greens.Length)],
            Stroke = Outline,
            StrokeThickness = 0.8
        };
        Children.Add(shape);
        var w = Math.Max(Bounds.Width, 300);
        var h = Math.Max(Bounds.Height, 300);
        var leaf = new Leaf
        {
            Shape = shape,
            X = _random.NextDouble() * w,
            Y = anywhere ? _random.NextDouble() * h : -20 - _random.NextDouble() * 60,
            Speed = 18 + _random.NextDouble() * 26,
            Sway = 12 + _random.NextDouble() * 22,
            Phase = _random.NextDouble() * Math.PI * 2,
            Spin = (_random.NextDouble() - 0.5) * 70,
            Angle = _random.NextDouble() * 360,
            Scale = 1.0 + _random.NextDouble() * 1.0
        };
        shape.RenderTransform = new TransformGroup { Children = { new ScaleTransform(leaf.Scale, leaf.Scale), leaf.Rotation, leaf.Offset } };
        return leaf;
    }

    void Step()
    {
        var now = DateTime.UtcNow;
        var dt = Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        if (Bounds.Width <= 0) return;
        var target = (int)Math.Clamp(Bounds.Width * Bounds.Height / 22000, 8, 26);
        while (_leaves.Count < target) _leaves.Add(Spawn(_leaves.Count < target / 2));
        foreach (var leaf in _leaves)
        {
            leaf.Phase += dt * 1.3;
            leaf.Y += leaf.Speed * dt;
            leaf.Angle += leaf.Spin * dt;
            var x = leaf.X + Math.Sin(leaf.Phase) * leaf.Sway;
            if (leaf.Y > Bounds.Height + 20)
            {
                leaf.Y = -20;
                leaf.X = _random.NextDouble() * Bounds.Width;
            }
            leaf.Rotation.Angle = leaf.Angle + Math.Sin(leaf.Phase) * 25;
            leaf.Offset.X = x;
            leaf.Offset.Y = leaf.Y;
        }
    }
}
