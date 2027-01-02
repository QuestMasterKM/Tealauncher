using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class ExportWindow : Window
{
    public ExportWindow()
    {
        InitializeComponent();
        Closing += (_, _) => (DataContext as ExportViewModel)?.CancelCommand.Execute(null);
    }

    async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ExportViewModel vm) return;
        var extension = vm.ForOthers ? "mrpack" : "zip";
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = vm.FileName,
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = ["*." + extension] }]
        });
        if (file?.TryGetLocalPath() is { } path) await vm.ExportAsync(path);
    }
}
