using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class LauncherImportWindow : Window
{
    public LauncherImportWindow()
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            if (DataContext is LauncherImportViewModel { IsImporting: true }) e.Cancel = true;
        };
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();

    async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LauncherImportViewModel vm) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = Loc.T("import_pickFolder") });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            await vm.AddFolderAsync(path);
        }
    }
}
