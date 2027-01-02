using Avalonia.Platform.Storage;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class NewInstanceWindow : Window
{
    public NewInstanceWindow()
    {
        InitializeComponent();
    }

    void OnOk(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NewInstanceViewModel { CanCreate: true } vm) Close(vm.BuildResult());
    }

    async void OnBrowseImport(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not NewInstanceViewModel vm) return;
        var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Modpack") { Patterns = ["*.mrpack", "*.zip"] }]
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) vm.ImportPath = path;
    }

    void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    void OnLauncherImport(object? sender, RoutedEventArgs e)
    {
        Close(null);
        if (App.MainWindow?.DataContext is MainWindowViewModel main) main.OpenLauncherImportCommand.Execute(null);
    }

    async void OnRefreshVersions(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NewInstanceViewModel vm) await vm.LoadVersionsAsync(true);
    }
}
