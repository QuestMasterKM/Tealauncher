using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Tealauncher.Core;

namespace Tealauncher.Services;

public static class WindowPlacer
{
    const double Margin = 14;

    public static void Attach(Window window)
    {
        Apply(window);
        var normal = new PixelRect(window.Position, PixelSize.FromSize(new Size(window.Width, window.Height), 1));
        void Track()
        {
            if (window.WindowState != WindowState.Normal || !window.IsVisible) return;
            var scale = window.RenderScaling;
            normal = new PixelRect(window.Position, PixelSize.FromSize(window.ClientSize, scale));
        }
        window.PositionChanged += (_, _) => Track();
        window.Resized += (_, _) => Track();
        window.Closing += (_, e) =>
        {
            if (e.Cancel) return;
            Track();
            var scale = window.RenderScaling;
            LauncherSettings.Current.MainWindowPlacement = new WindowPlacement
            {
                X = normal.X,
                Y = normal.Y,
                Width = normal.Width / scale,
                Height = normal.Height / scale,
                Maximized = window.WindowState == WindowState.Maximized
            };
            try
            {
                LauncherSettings.Save();
            }
            catch (Exception)
            {
            }
        };
    }

    static void Apply(Window window)
    {
        var screens = window.Screens;
        var saved = LauncherSettings.Current.MainWindowPlacement;
        if (saved != null && saved.Width >= window.MinWidth && saved.Height >= window.MinHeight)
        {
            var center = new PixelPoint(saved.X + 40, saved.Y + 20);
            var screen = screens.ScreenFromPoint(center);
            if (screen != null && screen.WorkingArea.Contains(center))
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Width = Math.Min(saved.Width, screen.WorkingArea.Width / screen.Scaling);
                window.Height = Math.Min(saved.Height, screen.WorkingArea.Height / screen.Scaling);
                window.Position = new PixelPoint(saved.X, saved.Y);
                if (saved.Maximized) window.WindowState = WindowState.Maximized;
                return;
            }
        }
        var primary = screens.Primary ?? screens.All.FirstOrDefault();
        if (primary == null) return;
        var area = primary.WorkingArea;
        var s = primary.Scaling;
        var m = (int)Math.Round(Margin * s);
        var frame = (int)Math.Round(32 * s);
        var border = OperatingSystem.IsWindows() ? (int)Math.Round(7 * s) : 0;
        var edge = OperatingSystem.IsWindows() ? (int)Math.Round(s) : 0;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Width = Math.Max(window.MinWidth, (area.Width - 2 * m - 2 * edge) / s);
        window.Height = Math.Max(window.MinHeight, (area.Height - 2 * m - frame) / s);
        window.Position = new PixelPoint(area.X + m - border, area.Y + m);
    }
}
