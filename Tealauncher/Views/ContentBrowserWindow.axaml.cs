using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Tealauncher.Views;

public partial class ContentBrowserWindow : Window
{
    public ContentBrowserWindow()
    {
        InitializeComponent();
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();
}
