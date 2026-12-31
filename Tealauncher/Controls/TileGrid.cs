using Avalonia;
using Avalonia.Controls;

namespace Tealauncher.Controls;

public sealed class TileGrid : Panel
{
    public static readonly StyledProperty<double> TileWidthProperty =
        AvaloniaProperty.Register<TileGrid, double>(nameof(TileWidth), 150);

    static TileGrid()
    {
        AffectsMeasure<TileGrid>(TileWidthProperty);
    }

    public double TileWidth
    {
        get => GetValue(TileWidthProperty);
        set => SetValue(TileWidthProperty, value);
    }

    (int Columns, double Width) Split(double available)
    {
        if (double.IsInfinity(available)) return (Math.Max(1, Children.Count), TileWidth);
        var columns = Math.Max(1, (int)(available / TileWidth));
        return (columns, Math.Floor(available / columns));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (columns, width) = Split(availableSize.Width);
        double total = 0, row = 0;
        var index = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
            if (!child.IsVisible) continue;
            if (index > 0 && index % columns == 0)
            {
                total += row;
                row = 0;
            }
            row = Math.Max(row, child.DesiredSize.Height);
            index++;
        }
        return new Size(double.IsInfinity(availableSize.Width) ? columns * width : availableSize.Width, total + row);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, width) = Split(finalSize.Width);
        double y = 0, row = 0;
        var index = 0;
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            if (index > 0 && index % columns == 0)
            {
                y += row;
                row = 0;
            }
            child.Arrange(new Rect(index % columns * width, y, width, child.DesiredSize.Height));
            row = Math.Max(row, child.DesiredSize.Height);
            index++;
        }
        return finalSize;
    }
}
