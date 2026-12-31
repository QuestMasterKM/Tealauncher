using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Tealauncher.Core;
using Tealauncher.Services;

namespace Tealauncher.Views;

public class DesktopNotifications : Window
{
    static DesktopNotifications? _current;

    readonly NotificationStack _stack = new() { Margin = new Thickness(20) };

    DesktopNotifications()
    {
        Title = AppInfo.Name;
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = _stack;
        Resized += (_, _) => Place();
        Opened += (_, _) => Place();
        Closed += (_, _) =>
        {
            if (_current == this) _current = null;
        };
        _stack.Emptied += Close;
    }

    public static void Show(NotificationItem item, Action onClick)
    {
        var window = _current ??= new DesktopNotifications();
        window._stack.Show(item, onClick);
        if (!window.IsVisible) window.Show();
    }

    void Place()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        var size = PixelSize.FromSize(ClientSize, screen.Scaling);
        Position = new PixelPoint(screen.WorkingArea.Right - size.Width, screen.WorkingArea.Bottom - size.Height);
    }
}
