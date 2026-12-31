using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Tealauncher.Core;
using Tealauncher.Core.Install;

namespace Tealauncher.Views;

public partial class InstallerWindow : Window
{
    string? _installedExe;
    bool _busy;

    public InstallerWindow()
    {
        InitializeComponent();
        if (OperatingSystem.IsWindows())
        {
            FolderBox.Text = Installer.InstalledDir ?? Installer.DefaultDir;
            AutostartCheck.IsChecked = Installer.InstalledDir == null || Autostart.IsEnabled;
        }
        ApplyTexts();
        Closing += (_, e) =>
        {
            if (_busy) e.Cancel = true;
        };
    }

    void ApplyTexts()
    {
        var update = OperatingSystem.IsWindows() && Installer.InstalledDir != null;
        TitleText.Text = Loc.T(update ? "setup_titleUpdate" : "setup_title");
        SubtitleText.Text = Loc.T("setup_subtitle", AppInfo.Version);
        FolderLabel.Text = Loc.T("setup_folder");
        BrowseButton.Content = Loc.T("setup_browse");
        DesktopCheck.Content = Loc.T("setup_desktop");
        StartMenuCheck.Content = Loc.T("setup_startMenu");
        AutostartCheck.Content = Loc.T("settings_autostart");
        LaunchCheck.Content = Loc.T("setup_launch");
        TermsCheck.Content = Loc.T("setup_termsAccept");
        TermsLinkText.Text = Loc.T("terms_title");
        InstallText.Text = Loc.T(update ? "setup_updateButton" : "setup_install");
        CancelText.Text = Loc.T("common_cancel");
        DoneTitle.Text = Loc.T("setup_doneTitle");
        DoneText.Text = Loc.T("setup_doneText");
        FinishText.Text = Loc.T("setup_finish");
        RuButton.Opacity = LauncherSettings.Current.Language == "ru" ? 1 : 0.55;
        EnButton.Opacity = LauncherSettings.Current.Language == "en" ? 1 : 0.55;
    }

    void SetLanguage(string lang)
    {
        LauncherSettings.Current.Language = lang;
        Loc.Instance.SetLanguage(lang);
        ApplyTexts();
    }

    void OnRu(object? sender, RoutedEventArgs e) => SetLanguage("ru");

    void OnEn(object? sender, RoutedEventArgs e) => SetLanguage("en");

    void OnTermsChanged(object? sender, RoutedEventArgs e) => InstallButton.IsEnabled = TermsCheck.IsChecked == true && !_busy;

    async void OnTerms(object? sender, RoutedEventArgs e) => await new TermsWindow(false).ShowDialog(this);

    async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("setup_folder"), AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } path) return;
        FolderBox.Text = Path.GetFileName(path.TrimEnd('\\', '/')).Equals("Tealauncher", StringComparison.OrdinalIgnoreCase) ? path : Path.Combine(path, "Tealauncher");
    }

    void OnCancel(object? sender, RoutedEventArgs e)
    {
        if (!_busy) Close();
    }

    async void OnInstall(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || _busy || TermsCheck.IsChecked != true) return;
        var dir = (FolderBox.Text ?? "").Trim();
        if (dir.Length == 0 || !Path.IsPathFullyQualified(dir))
        {
            ShowError(Loc.T("setup_badFolder"));
            return;
        }
        if (!Path.GetFileName(dir.TrimEnd('\\', '/')).Equals("Tealauncher", StringComparison.OrdinalIgnoreCase)) dir = Path.Combine(dir, "Tealauncher");
        _busy = true;
        InstallButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        StatusText.IsVisible = false;
        if (!await Installer.CloseRunningAsync(dir))
        {
            _busy = false;
            InstallButton.IsEnabled = TermsCheck.IsChecked == true;
            CancelButton.IsEnabled = true;
            ShowError(Loc.T("setup_closeLauncher"));
            return;
        }
        Progress.IsVisible = true;
        try
        {
            var progress = new Progress<double>(p => Dispatcher.UIThread.Post(() => Progress.Value = p));
            _installedExe = await Installer.InstallAsync(dir, DesktopCheck.IsChecked == true, StartMenuCheck.IsChecked == true, AutostartCheck.IsChecked == true, progress);
            LauncherSettings.Current.AcceptedTermsVersion = Terms.Version;
            LauncherSettings.Save();
            SetupPage.IsVisible = false;
            DonePage.IsVisible = true;
            FinishText.Text = Loc.T(LaunchCheck.IsChecked == true ? "setup_launchNow" : "setup_finish");
        }
        catch (Exception ex)
        {
            ShowError(Loc.T("setup_failed", ex.Message));
            InstallButton.IsEnabled = TermsCheck.IsChecked == true;
            CancelButton.IsEnabled = true;
            Progress.IsVisible = false;
        }
        finally
        {
            _busy = false;
        }
    }

    void ShowError(string text)
    {
        StatusText.Text = text;
        StatusText.IsVisible = true;
    }

    void OnFinish(object? sender, RoutedEventArgs e)
    {
        if (LaunchCheck.IsChecked == true && _installedExe != null)
            Process.Start(new ProcessStartInfo(_installedExe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(_installedExe) });
        Close();
    }
}
