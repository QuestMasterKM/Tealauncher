using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tealauncher.Core;
using Tealauncher.Core.Update;
using Tealauncher.Services;

namespace Tealauncher.Views;

public partial class AdminWindow : Window, IOverlayGuard
{
    bool _published;

    public bool HasUnsavedChanges => !_published && (!string.IsNullOrWhiteSpace(Notes.Text) || !string.IsNullOrEmpty(ExePath.Text));
    public bool CanSave => false;

    public void Save()
    {
    }

    readonly string? _token;
    string? _version;

    public AdminWindow()
    {
        InitializeComponent();
    }

    ViewModels.TicketsViewModel? _tickets;

    public AdminWindow(string? token) : this()
    {
        _token = token;
        _tickets = new ViewModels.TicketsViewModel(null, token, true);
        TicketsPanel.DataContext = _tickets;
        var news = new ViewModels.NewsListViewModel(token, true);
        NewsPanel.DataContext = news;
        Opened += (_, _) =>
        {
            _ = _tickets.RefreshAsync();
            _ = news.RefreshAsync();
        };
        Closed += (_, _) => _tickets.Detach();
        KeyWarning.IsVisible = !Publisher.HasKey;
        PublishButton.IsEnabled = Publisher.HasKey && token != null;
    }

    public void ShowTicket(long id)
    {
        Tabs.SelectedItem = TicketsTab;
        _tickets?.SelectById(id);
    }

    async void OnPick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("admin_pickExe"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Tealauncher.exe") { Patterns = ["*.exe"] }]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        ExePath.Text = path;
        _version = Publisher.ReadVersion(path);
        VersionInfo.Text = _version == null ? Loc.T("admin_noVersion")
            : Version.Parse(_version) <= Version.Parse(AppInfo.Version) ? Loc.T("admin_versionNotNewer", _version, AppInfo.Version)
            : Loc.T("admin_versionInfo", _version, AppInfo.Version);
    }

    UpdateInfo PreviewInfo() => new(_version ?? "0.0.0", 0, "", Notes.Text ?? "", Mandatory.IsChecked == true);

    async void OnPreview(object? sender, RoutedEventArgs e) => await new UpdateWindow(PreviewInfo(), true).ShowDialog(this);

    async void OnPublish(object? sender, RoutedEventArgs e)
    {
        if (_token == null || ExePath.Text is not { Length: > 0 } exe) return;
        if (_version == null)
        {
            StatusText.Text = Loc.T("admin_noVersion");
            return;
        }
        if (string.IsNullOrWhiteSpace(Notes.Text))
        {
            StatusText.Text = Loc.T("admin_needNotes");
            return;
        }
        var question = Mandatory.IsChecked == true ? Loc.T("admin_confirmMandatory", _version) : Loc.T("admin_confirm", _version);
        if (!await Dialogs.Confirm(Loc.T("admin_title"), question)) return;
        PublishButton.IsEnabled = false;
        Busy.IsVisible = true;
        StatusText.Text = Loc.T("admin_uploading");
        try
        {
            await Publisher.PublishAsync(_token, exe, Notes.Text, Mandatory.IsChecked == true, CancellationToken.None);
            StatusText.Text = Loc.T("admin_done", _version);
            _published = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.T("admin_failed", ex.Message);
        }
        finally
        {
            Busy.IsVisible = false;
            PublishButton.IsEnabled = true;
        }
    }
}
