using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Tealauncher.Services;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class ServersWindow : Window, IOverlayGuard
{
    INotifyCollectionChanged? _hooked;

    public ServersWindow()
    {
        InitializeComponent();
        Closed += (_, _) => (DataContext as ServersWindowViewModel)?.Close();
    }

    ServersWindowViewModel? Vm => DataContext as ServersWindowViewModel;

    public bool HasUnsavedChanges => Vm?.Opened?.FilesDirty == true;
    public bool CanSave => true;

    public void Save() => _ = Vm?.Opened?.Files.SaveFile();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is ServersWindowViewModel vm)
        {
            vm.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(ServersWindowViewModel.Opened)) Hook(vm.Opened); };
            Hook(vm.Opened);
        }
    }

    void Hook(ServerViewModel? server)
    {
        if (_hooked != null) _hooked.CollectionChanged -= OnLog;
        _hooked = server?.Log;
        if (_hooked != null) _hooked.CollectionChanged += OnLog;
        ScrollDown();
    }

    void OnLog(object? sender, NotifyCollectionChangedEventArgs e) => ScrollDown();

    void ScrollDown() => Dispatcher.UIThread.Post(() =>
    {
        if (ConsoleList.ItemCount > 0) ConsoleList.ScrollIntoView(ConsoleList.ItemCount - 1);
    }, DispatcherPriority.Background);

    void OnCommandKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Vm?.Opened is { } s) s.SendCommandCommand.Execute(null);
    }

    void OnListKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Vm?.Opened is { } s) s.Lists.AddCommand.Execute(null);
    }

    void OnEditorKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control) && Vm?.Opened is { } s)
        {
            e.Handled = true;
            _ = s.Files.SaveFile();
        }
    }

    void OnFileDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Vm?.Opened is { } s && s.Files.Selected is { } entry) s.Files.OpenCommand.Execute(entry);
    }

    async void OnUpload(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Opened is not { } s) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Loc.T("server_files_upload"), AllowMultiple = true });
        s.Files.Upload(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }
}
