using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class AccountsWindow : Window
{
    public AccountsWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is AccountsViewModel vm) vm.LoggedIn += OnLoggedIn;
        };
    }

    void OnLoggedIn(string name)
    {
        Close();
        App.ShowToast(Loc.T("toast_loggedIn", name));
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();

    void OnNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is AccountsViewModel vm) vm.AddOfflineCommand.Execute(null);
    }

    async void OnCheckConnection(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => await new ConnectionCheckWindow().ShowDialog(this);
}
