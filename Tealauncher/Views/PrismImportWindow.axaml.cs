using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class PrismImportWindow : Window
{
    public PrismImportWindow()
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            if (DataContext is PrismImportViewModel { IsImporting: true }) e.Cancel = true;
        };
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();

    async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PrismImportViewModel vm) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = Loc.T("prism_folder") });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            vm.RootPath = path;
            vm.Scan();
        }
    }
}
