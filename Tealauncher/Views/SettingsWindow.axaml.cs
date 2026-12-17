using Avalonia.Controls;
using Avalonia.Interactivity;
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
