using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.Services;

namespace Tealauncher.Views;

public partial class NotificationsView : UserControl
{
    public event Action? Navigated;

    public NotificationsView()
    {
        InitializeComponent();
        var center = NotificationCenter.Instance;
        DataContext = center;
        UpdateChips();
        center.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NotificationCenter.Filter)) UpdateChips();
        };
        AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: NotificationItem or NotificationButton } b && !b.Classes.Contains("notifClose"))
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Navigated?.Invoke());
        }, RoutingStrategies.Bubble, true);
    }

    void UpdateChips()
    {
        foreach (var chip in Chips.Children.OfType<Button>())
            chip.Classes.Set("on", (string?)chip.Tag == NotificationCenter.Instance.Filter);
    }
}
