using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Tealauncher.Views;

public partial class InstanceWindow : Window
{
    public InstanceWindow()
    {
        InitializeComponent();
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();
}
