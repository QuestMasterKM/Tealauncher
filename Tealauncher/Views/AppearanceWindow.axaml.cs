using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Tealauncher.Views;

public partial class AppearanceWindow : Window
{
    public AppearanceWindow()
    {
        InitializeComponent();
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();
}
