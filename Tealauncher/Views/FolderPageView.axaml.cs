using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class FolderPageView : UserControl
{
    public FolderPageView()
    {
        InitializeComponent();
        DropZone.AddHandler(DragDrop.DropEvent, OnDrop);
        DropZone.AddHandler(DragDrop.DragOverEvent, OnDragOver);
    }

    FolderPageViewModel? Vm => DataContext as FolderPageViewModel;

    async void OnAdd(object? sender, RoutedEventArgs e)
    {
        var vm = Vm;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (vm == null || storage == null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true, Title = Loc.T("files_add") });
        vm.AddFiles(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    async void OnDownload(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { DownloadKind: { } kind } vm || TopLevel.GetTopLevel(this) is not Window owner) return;
        var window = new ContentBrowserWindow { DataContext = new ContentBrowserViewModel(kind, vm.Instance) };
        await window.ShowDialog(owner);
        vm.Refresh();
    }

    void OnItemDoubleTapped(object? sender, TappedEventArgs e) => Vm?.OpenItemCommand.Execute(null);

    void OnDragOver(object? sender, DragEventArgs e)
    {
#pragma warning disable CS0618
        e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
#pragma warning restore CS0618
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
#pragma warning disable CS0618
        var files = e.Data.GetFiles();
#pragma warning restore CS0618
        if (files == null || Vm == null) return;
        e.Handled = true;
        Vm.AddFiles(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }
}
