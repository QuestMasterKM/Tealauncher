using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.Services;

namespace Tealauncher.Views;

public partial class NotificationCard : UserControl
{
    public static readonly StyledProperty<bool> IsToastProperty = AvaloniaProperty.Register<NotificationCard, bool>(nameof(IsToast));

    public bool IsToast
    {
        get => GetValue(IsToastProperty);
        set => SetValue(IsToastProperty, value);
    }

    public event Action? CloseRequested;

    public NotificationCard()
    {
        InitializeComponent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsToastProperty && UnreadDot != null) UnreadDot.Opacity = IsToast ? 0 : 1;
    }

    void OnClose(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsToast) CloseRequested?.Invoke();
        else if (DataContext is NotificationItem item) item.RemoveCommand.Execute(null);
    }
}
