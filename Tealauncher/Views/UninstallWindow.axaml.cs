using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.Core;
using Tealauncher.Core.Install;

namespace Tealauncher.Views;

public partial class UninstallWindow : Window
{
    bool _done;

    public UninstallWindow()
    {
        InitializeComponent();
        TitleText.Text = Loc.T("uninstall_title");
        BodyText.Text = Loc.T("uninstall_text");
        DataCheck.Content = Loc.T("uninstall_data");
        DataHint.Text = Loc.T("uninstall_dataHint", AppPaths.Root);
        RemoveText.Text = Loc.T("uninstall_remove");
        CancelText.Text = Loc.T("common_cancel");
    }

    async void OnRemove(object? sender, RoutedEventArgs e)
    {
        if (_done)
        {
            Close();
            return;
        }
        if (!OperatingSystem.IsWindows()) return;
        RemoveButton.IsEnabled = false;
        try
        {
            if (Installer.InstalledDir is { } dir && !await Installer.CloseRunningAsync(dir))
            {
                BodyText.Text = Loc.T("uninstall_closeLauncher");
                return;
            }
            Installer.Uninstall(DataCheck.IsChecked == true);
            _done = true;
            TitleText.Text = Loc.T("uninstall_doneTitle");
            BodyText.Text = Loc.T("uninstall_doneText");
            DataCheck.IsVisible = false;
            DataHint.IsVisible = false;
            CancelButton.IsVisible = false;
            RemoveText.Text = Loc.T("update_close");
        }
        catch (Exception ex)
        {
            BodyText.Text = Loc.T("setup_failed", ex.Message);
        }
        finally
        {
            RemoveButton.IsEnabled = true;
        }
    }

    void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
