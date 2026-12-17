using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class NewsWindow : Window
{
    public NewsWindow()
    {
        InitializeComponent();
    }

    public NewsWindow(NewsItemViewModel news) : this()
    {
        DataContext = news;
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();
}
