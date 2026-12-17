using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Tealauncher.Core;
using Tealauncher.Core.Social;
using Tealauncher.Services;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class HelpWindow : Window
{
    readonly TicketsViewModel? _tickets;
    readonly NewsListViewModel _news;

    public HelpWindow() : this(null, HelpTab.Versions, null)
    {
    }

    public HelpWindow(MainWindowViewModel? main, HelpTab tab, Action<TicketsViewModel>? setup)
    {
        InitializeComponent();
        VersionText.Text = Loc.T("help_currentVersion", AppInfo.Version);
        AboutText.Text = Loc.T("help_about");
        VersionsStatus.Text = Loc.T("help_loading");
        _news = new NewsListViewModel(null, false);
        NewsPanel.DataContext = _news;
        _tickets = new TicketsViewModel(main, main?.Social.Token, false);
        TicketsPanel.DataContext = _tickets;
        Show(tab, setup);
        Opened += async (_, _) =>
        {
            _ = _news.RefreshAsync();
            _ = _tickets.RefreshAsync();
            await LoadAsync();
        };
        Closed += (_, _) => _tickets.Detach();
    }

    public void Show(HelpTab tab, Action<TicketsViewModel>? setup)
    {
        Tabs.SelectedItem = tab switch
        {
            HelpTab.News => NewsTab,
            HelpTab.Tickets => TicketsTab,
            _ => VersionsTab
        };
        if (_tickets != null) setup?.Invoke(_tickets);
    }

    async Task LoadAsync()
    {
        JsonArray releases;
        try
        {
            releases = await SocialApi.ReleasesAsync();
        }
        catch (Exception)
        {
            VersionsStatus.Text = Loc.T("help_offline");
            return;
        }
        VersionsStatus.IsVisible = releases.Count == 0;
        VersionsStatus.Text = Loc.T("help_empty");
        var list = releases.OfType<JsonObject>()
            .Select(r => (Version: r.Str("version") ?? "", Published: DateTimeOffset.TryParse(r.Str("published"), out var d) ? d : (DateTimeOffset?)null, Notes: r.Str("notes") ?? "", Mandatory: r.Bool("mandatory") == true, DateOnly: r.Bool("dateOnly") == true))
            .OrderByDescending(r => Version.TryParse(r.Version, out var v) ? v : new Version(0, 0))
            .ToList();
        foreach (var r in list)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            header.Children.Add(new TextBlock { Text = r.Version, FontWeight = FontWeight.SemiBold, FontSize = 15 });
            if (r.Version == AppInfo.Version)
                header.Children.Add(Badge(Loc.T("help_installed"), "#2F5E8C"));
            if (r.Mandatory)
                header.Children.Add(Badge(Loc.T("update_mandatory"), "#3A6B4A"));
            var when = r.Published == null ? "" : r.DateOnly ? r.Published.Value.ToString("dd.MM.yyyy") : r.Published.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
            var date = new TextBlock { Text = when, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            date.Classes.Add("muted");
            header.Children.Add(date);
            var item = new StackPanel { Spacing = 4, Margin = new Avalonia.Thickness(10, 8) };
            item.Children.Add(header);
            if (r.Notes.Trim().Length > 0)
                item.Children.Add(new SelectableTextBlock { Text = r.Notes.Trim(), TextWrapping = TextWrapping.Wrap });
            Versions.Children.Add(new Border
            {
                Child = item,
                CornerRadius = new Avalonia.CornerRadius(6),
                BorderThickness = new Avalonia.Thickness(0, 0, 0, 1),
                BorderBrush = this.FindResource("BorderSoftBrush") as IBrush
            });
        }
    }

    static Border Badge(string text, string color) => new()
    {
        Background = new SolidColorBrush(Color.Parse(color)),
        CornerRadius = new Avalonia.CornerRadius(8),
        Padding = new Avalonia.Thickness(7, 1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = Brushes.White }
    };

    void OnDiscord(object? sender, RoutedEventArgs e) => Dialogs.OpenUrl(AppInfo.DiscordUrl);

    async void OnCheck(object? sender, RoutedEventArgs e) => await new ConnectionCheckWindow().ShowDialog(this);

    async void OnTerms(object? sender, RoutedEventArgs e) => await new TermsWindow(false).ShowDialog(this);

    void OnFolder(object? sender, RoutedEventArgs e) => Dialogs.OpenPath(AppPaths.Root);

    void OnClose(object? sender, RoutedEventArgs e) => Close();
}
