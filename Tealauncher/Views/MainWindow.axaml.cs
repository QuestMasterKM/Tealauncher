using Avalonia.Controls;
using Avalonia.Threading;
using Tealauncher.Services;

namespace Tealauncher.Views;

public partial class MainWindow : Window
{
    int _toastId;

    public MainWindow()
    {
        InitializeComponent();
    }

    public async void ShowToast(string text)
    {
        var id = ++_toastId;
        ToastText.Text = text;
        Toast.Opacity = 0;
        Toast.IsVisible = true;
        await Dispatcher.UIThread.InvokeAsync(() => Toast.Opacity = 1, DispatcherPriority.Background);
        await Task.Delay(3000);
        if (id != _toastId) return;
        Toast.Opacity = 0;
        await Task.Delay(300);
        if (id == _toastId) Toast.IsVisible = false;
    }

    public void ShowNotification(NotificationItem item, Action onClick) => NotifyHost.Show(item, onClick);
}
