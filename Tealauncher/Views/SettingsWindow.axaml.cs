using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class SettingsWindow : Window, Services.IOverlayGuard
{
    bool _dirty;

    public bool HasUnsavedChanges => _dirty;
    public bool CanSave => true;

    public void Save()
    {
        if (DataContext is SettingsViewModel vm) vm.Apply();
        _dirty = false;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is SettingsViewModel vm) vm.PropertyChanged += (_, _) => _dirty = true;
    }

    public SettingsWindow()
    {
        InitializeComponent();
    }

    void OnSave(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm) vm.Apply();
        Close();
    }

    void OnCancel(object? sender, RoutedEventArgs e) => Close();

    async void OnPickSound(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("sound_pick"),
            FileTypeFilter = [new FilePickerFileType(Loc.T("sound_files")) { Patterns = Services.Sounds.Extensions.Select(x => "*" + x).ToList() }]
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) vm.PickSound(path);
    }

    async void OnAppearance(object? sender, RoutedEventArgs e)
    {
        if (App.MainWindow?.DataContext is not MainWindowViewModel main) return;
        await new AppearanceWindow { DataContext = new AppearanceViewModel(main) }.ShowDialog(this);
    }

    async void OnRerunWizard(object? sender, RoutedEventArgs e)
    {
        Core.LauncherSettings.Current.FirstRunDone = false;
        Core.LauncherSettings.Save();
        await Services.Dialogs.Info(Loc.T("settings_rerunWizard"), Loc.T("settings_rerunWizardDone"));
    }
}
