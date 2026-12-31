using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Social;

namespace Tealauncher.ViewModels;

public sealed record AdminFigure(string Value, string Label);

public sealed record AdminFigures(string Title, IReadOnlyList<AdminFigure> Items);

public sealed record PenaltyLength(long Hours, string Name)
{
    public static IReadOnlyList<PenaltyLength> All { get; } =
        new long[] { 1, 24, 72, 168, 720, 0 }.Select(h => new PenaltyLength(h, Text(h))).ToList();

    public static string Text(long hours) => Loc.T("penalty_hours_" + hours);
}

public abstract partial class AdminPageViewModel(SocialViewModel social) : ViewModelBase
{
    int _loadId;

    public SocialViewModel Social { get; } = social;

    [ObservableProperty] private string _error = "";

    protected async Task LoadAsync(Func<string, Task<JsonObject>> load, Action<JsonObject> show)
    {
        if (Social.Token is not { } token) return;
        var id = ++_loadId;
        Error = "";
        try
        {
            var data = await load(token);
            if (id == _loadId) show(data);
        }
        catch (SocialException e)
        {
            if (id == _loadId) Error = e.Code == "server" ? Loc.T("admin_oldServer") : e.Message;
        }
    }
}

public partial class AdminSummaryViewModel(SocialViewModel social) : AdminPageViewModel(social)
{
    public ObservableCollection<AdminFigures> Groups { get; } = [];

    [ObservableProperty] private string _ticketsText = "";
    [ObservableProperty] private string _reportsText = "";
    [ObservableProperty] private bool _isLoaded;

    [RelayCommand]
    public Task Refresh() => LoadAsync(token => SocialApi.AdminSummaryAsync(token), Show);

    void Show(JsonObject data)
    {
        AdminFigure Figure(string key) => new(data.Long(key).ToString("N0"), Loc.T("summary_" + key));
        AdminFigures Group(string title, params string[] keys) => new(Loc.T("summary_" + title), keys.Select(Figure).ToList());
        TicketsText = Loc.T("summary_tickets", data.Long("tickets"));
        ReportsText = Loc.T("summary_reports", data.Long("reports"));
        Groups.Clear();
        Groups.Add(Group("groupPlayers", "players", "online", "playing", "newDay", "newWeek", "activeDay", "activeWeek"));
        Groups.Add(Group("groupTalk", "posts", "postsDay", "comments", "commentsDay", "messages", "messagesDay"));
        Groups.Add(Group("groupPenalties", "banned", "muted"));
        IsLoaded = true;
    }
}

public partial class PenaltyViewModel(SocialViewModel social, string username) : ViewModelBase
{
    public event Action<string, JsonObject>? Applied;

    public IReadOnlyList<PenaltyLength> Lengths => PenaltyLength.All;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsShown), nameof(Title), nameof(Hint))] private string _kind = "";
    [ObservableProperty] private PenaltyLength _length = PenaltyLength.All[1];
    [ObservableProperty] private string _reason = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsShown))] private string _note = "";
    [ObservableProperty] private bool _busy;

    public bool IsOpen => Kind.Length > 0;
    public bool IsShown => IsOpen || Note.Length > 0;
    public string Title => IsOpen ? Loc.T("penalty_title_" + Kind, username) : "";
    public string Hint => IsOpen ? Loc.T("penalty_hint_" + Kind) : "";

    [RelayCommand]
    private void Open(string kind)
    {
        Note = "";
        Kind = Kind == kind ? "" : kind;
    }

    [RelayCommand]
    private void Cancel() => Kind = "";

    [RelayCommand]
    private async Task Apply()
    {
        if (Busy || !IsOpen || social.Token is not { } token) return;
        var reason = Reason.Trim();
        if (reason.Length == 0)
        {
            Note = Loc.T("penalty_needReason");
            return;
        }
        var kind = Kind;
        Busy = true;
        try
        {
            var penalty = await SocialApi.PunishAsync(token, username, kind, Length.Hours, reason);
            Kind = "";
            Reason = "";
            Note = Loc.T("penalty_done_" + kind, username);
            Applied?.Invoke(kind, penalty);
        }
        catch (SocialException e)
        {
            Note = e.Message;
        }
        finally
        {
            Busy = false;
        }
    }
}

public partial class AdminPlayerViewModel : ViewModelBase
{
    readonly AdminPlayersViewModel _owner;

    public AdminPlayerViewModel(AdminPlayersViewModel owner, JsonObject data)
    {
        _owner = owner;
        Username = data.Str("username") ?? "";
        Online = data.Bool("online") == true;
        IsAdmin = data.Bool("admin") == true;
        Status = Online ? Loc.T("friends_online") : Loc.T("players_seen", TimeText.Moment(data.Long("seen")));
        Details = string.Join(", ",
            Loc.T("players_since", TimeText.Moment(data.Long("created"))),
            data["total"] == null ? Loc.T("players_timeHidden") : Loc.T("players_time", TimeText.Short(data.Long("total"))),
            Loc.T("players_posts", data.Long("posts")));
        _banText = Describe("ban", data["ban"]);
        _muteText = Describe("mute", data["mute"]);
        Penalty = new PenaltyViewModel(owner.Social, Username);
        Penalty.Applied += (kind, penalty) => Set(kind, Describe(kind, penalty));
    }

    public string Username { get; }
    public bool Online { get; }
    public bool Offline => !Online;
    public bool IsAdmin { get; }
    public string Status { get; }
    public string Details { get; }
    public PenaltyViewModel Penalty { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBanned), nameof(CanBan))] private string _banText;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMuted), nameof(CanMute))] private string _muteText;

    public bool IsBanned => BanText.Length > 0;
    public bool IsMuted => MuteText.Length > 0;
    public bool CanBan => !IsAdmin && !IsBanned;
    public bool CanMute => !IsAdmin && !IsMuted;

    static string Describe(string kind, JsonNode? penalty) =>
        penalty == null ? "" : Loc.T("players_" + kind, SocialException.UntilText(penalty.Long("until")), penalty.Str("reason") ?? "");

    void Set(string kind, string text)
    {
        if (kind == "ban") BanText = text;
        else MuteText = text;
    }

    [RelayCommand]
    private void OpenPage() => _owner.OpenPage(Username);

    [RelayCommand]
    private async Task Forgive(string kind)
    {
        if (_owner.Social.Token is not { } token) return;
        try
        {
            await SocialApi.ForgiveAsync(token, Username, kind);
            Set(kind, "");
            Penalty.Note = Loc.T("penalty_removed_" + kind, Username);
        }
        catch (SocialException e)
        {
            Penalty.Note = e.Message;
        }
    }
}

public partial class AdminPlayersViewModel : AdminPageViewModel
{
    const int SearchDelay = 350;

    int _searchId;

    public AdminPlayersViewModel(SocialViewModel social) : base(social) =>
        Players.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));

    public event Action<string>? PageRequested;

    public ObservableCollection<AdminPlayerViewModel> Players { get; } = [];

    [ObservableProperty] private string _search = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsAll), nameof(ShowsOnline), nameof(ShowsPunished))] private string _filter = "all";
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty))] private bool _isLoaded;

    public bool ShowsAll => Filter == "all";
    public bool ShowsOnline => Filter == "online";
    public bool ShowsPunished => Filter == "punished";
    public bool IsEmpty => IsLoaded && Players.Count == 0;

    partial void OnSearchChanged(string value) => _ = SearchAsync();

    async Task SearchAsync()
    {
        var id = ++_searchId;
        await Task.Delay(SearchDelay);
        if (id == _searchId) await Refresh();
    }

    public void OpenPage(string username) => PageRequested?.Invoke(username);

    [RelayCommand]
    private Task Show(string filter)
    {
        Filter = filter;
        return Refresh();
    }

    [RelayCommand]
    public Task Refresh() => LoadAsync(0);

    [RelayCommand]
    private Task LoadMore() => LoadAsync(Players.Count);

    Task LoadAsync(int offset) => LoadAsync(token => SocialApi.AdminPlayersAsync(token, Search.Trim(), Filter, offset), data =>
    {
        if (offset == 0) Players.Clear();
        var known = Players.Select(p => p.Username).ToHashSet();
        foreach (var player in (data.Arr("players") ?? []).OfType<JsonObject>())
            if (known.Add(player.Str("username") ?? "")) Players.Add(new AdminPlayerViewModel(this, player));
        HasMore = data.Bool("more") == true;
        IsLoaded = true;
    });
}

public sealed class AdminLogEntry(JsonObject data)
{
    public long Id { get; } = data.Long("id");
    public string Title { get; } = Loc.T("log_" + data.Str("action"), data.Str("target") ?? "");
    public string Detail { get; } = data.Str("action") is "ban" or "mute"
        ? Loc.T("log_penalty", PenaltyLength.Text(data.Long("hours")), data.Str("detail") ?? "")
        : data.Str("detail") ?? "";
    public bool HasDetail => Detail.Length > 0;
    public string When { get; } = $"{data.Str("admin")}, {TimeText.Moment(data.Long("created"))}";
}

public partial class AdminLogViewModel : AdminPageViewModel
{
    public AdminLogViewModel(SocialViewModel social) : base(social) =>
        Entries.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));

    public ObservableCollection<AdminLogEntry> Entries { get; } = [];

    [ObservableProperty] private bool _hasMore;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty))] private bool _isLoaded;

    public bool IsEmpty => IsLoaded && Entries.Count == 0;

    [RelayCommand]
    public Task Refresh() => LoadAsync(null);

    [RelayCommand]
    private Task LoadMore() => LoadAsync(Entries.LastOrDefault()?.Id);

    Task LoadAsync(long? before) => LoadAsync(token => SocialApi.AdminLogAsync(token, before), data =>
    {
        if (before == null) Entries.Clear();
        foreach (var entry in (data.Arr("entries") ?? []).OfType<JsonObject>()) Entries.Add(new AdminLogEntry(entry));
        HasMore = data.Bool("more") == true;
        IsLoaded = true;
    });
}
