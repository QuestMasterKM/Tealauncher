using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class SkinsWindow : Window
{
    public SkinsWindow()
    {
        InitializeComponent();
    }

    SkinsViewModel? Vm => DataContext as SkinsViewModel;

    async Task<string?> PickPng()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    async void OnUploadSkin(object? sender, RoutedEventArgs e)
    {
        if (Vm != null && await PickPng() is { } path) await Vm.UploadSkinAsync(path);
    }

    async void OnCapeClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || sender is not Control { Tag: CapeOption option }) return;
        if (option.Id == "custom")
        {
            if (await PickPng() is { } path) await Vm.UploadCapeAsync(path);
            return;
        }
        Vm.SelectCapeCommand.Execute(option);
    }
}
