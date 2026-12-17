using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tealauncher.Core;
using Tealauncher.Core.Update;

namespace Tealauncher.Views;

public partial class UpdateWindow : Window
{
    readonly UpdateInfo? _info;
    readonly bool _preview;
    bool _busy;

    public UpdateWindow()
    {
        InitializeComponent();
    }

    public UpdateWindow(UpdateInfo info, bool preview) : this()
    {
        _info = info;
        _preview = preview;
        Services.OverlayHost.SetDismissible(this, preview);
        TitleText.Text = Loc.T("update_windowTitle", info.Version);
        VersionText.Text = Loc.T("update_yourVersion", AppInfo.Version);
        NotesText.Text = string.IsNullOrWhiteSpace(info.Notes) ? Loc.T("update_noNotes") : info.Notes;
        MandatoryBadge.IsVisible = info.Mandatory;
        CloseText.Text = info.Mandatory && !preview ? Loc.T("update_exit") : Loc.T("update_close");
        Closing += (_, e) =>
        {
            if (_busy) e.Cancel = true;
        };
    }

    public bool Installed { get; private set; }

    void OnTerms(object? sender, RoutedEventArgs e) => _ = new TermsWindow(false).ShowDialog(this);

    void OnClose(object? sender, RoutedEventArgs e)
    {
        if (!_busy) Close();
    }

    async void OnDownload(object? sender, RoutedEventArgs e)
    {
        if (_info == null || _busy) return;
        if (_preview)
        {
            Close();
            return;
        }
        _busy = true;
        DownloadButton.IsEnabled = false;
        CloseButton.IsEnabled = false;
        StatusText.IsVisible = false;
        Progress.IsVisible = true;
        DownloadText.Text = Loc.T("update_downloadingShort");
        try
        {
            var progress = new Progress<double>(p => Dispatcher.UIThread.Post(() => Progress.Value = p));
            await Updater.InstallAsync(_info, progress, CancellationToken.None);
            LauncherSettings.Current.AcceptedTermsVersion = Terms.Version;
            LauncherSettings.Save();
            Installed = true;
            _busy = false;
            Close();
        }
        catch (Exception ex)
        {
            _busy = false;
            Progress.IsVisible = false;
            StatusText.Text = Loc.T("update_failedText", ex.Message);
            StatusText.IsVisible = true;
            DownloadText.Text = Loc.T("update_retry");
            DownloadButton.IsEnabled = true;
            CloseButton.IsEnabled = true;
        }
    }
}
