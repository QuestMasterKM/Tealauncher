using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Tealauncher.Views;

public partial class AdminSummaryView : UserControl
{
    public AdminSummaryView()
    {
        InitializeComponent();
    }

    public event Action? TicketsRequested;
    public event Action? ReportsRequested;

    void OnTickets(object? sender, RoutedEventArgs e) => TicketsRequested?.Invoke();

    void OnReports(object? sender, RoutedEventArgs e) => ReportsRequested?.Invoke();
}
