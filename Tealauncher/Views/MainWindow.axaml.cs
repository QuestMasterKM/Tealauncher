using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Tealauncher.Services;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class MainWindow : Window
{
    int _toastId;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    static void OnDragOver(object? sender, DragEventArgs e)
    {
#pragma warning disable CS0618
        if (e.Data.Contains(DataFormats.Files)) e.DragEffects = DragDropEffects.Copy;
#pragma warning restore CS0618
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
#pragma warning disable CS0618
        var files = e.Data.GetFiles();
#pragma warning restore CS0618
        if (e.Handled || files == null || DataContext is not MainWindowViewModel vm) return;
        e.Handled = true;
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        Dispatcher.UIThread.Post(() => _ = vm.DropFilesAsync(paths));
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
