using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class CreateServerWindow : Window
{
    public CreateServerWindow()
    {
        InitializeComponent();
    }

    void OnCreate(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CreateServerViewModel { CanCreate: true } vm) Close(vm);
    }

    void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
