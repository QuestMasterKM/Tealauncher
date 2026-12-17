using Avalonia.Controls;
using Avalonia.Input;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class ServersPageView : UserControl
{
    public ServersPageView()
    {
        InitializeComponent();
    }

    void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ServersPageViewModel vm) vm.ConnectCommand.Execute(null);
    }
}
