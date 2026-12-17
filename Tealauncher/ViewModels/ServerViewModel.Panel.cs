using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Servers;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class ServerViewModel
{
    static readonly Regex Joined = new(@"^([A-Za-z0-9_]{1,16})(?:\[[^\]]*\])? joined the game", RegexOptions.Compiled);
    static readonly Regex Left = new(@"^([A-Za-z0-9_]{1,16}) left the game", RegexOptions.Compiled);
    static readonly Regex ListReply = new(@"^There are \d+ of a max(?: of)? \d+ players online:(.*)$", RegexOptions.Compiled);

    DispatcherTimer? _timer;
    ServerPlayersPage? _players;
    ServerListsViewModel? _lists;
    ServerContentViewModel? _content;
    ServerFilesViewModel? _files;
    ServerLogsViewModel? _logs;

    public ServerProcess? Process => _process;
    public ObservableCollection<OnlinePlayerViewModel> OnlinePlayers { get; } = [];

    public IReadOnlyList<ServerSectionItem> Sections { get; } =
    [
        new(ServerSection.Overview, Loc.T("server_section_overview"), "Server"),
        new(ServerSection.Players, Loc.T("server_section_players"), "Friends"),
        new(ServerSection.Lists, Loc.T("server_section_lists"), "Account"),
        new(ServerSection.Settings, Loc.T("server_section_settings"), "Settings"),
        new(ServerSection.Content, Loc.T("server_section_content"), "Puzzle"),
        new(ServerSection.Files, Loc.T("server_section_files"), "Folder"),
        new(ServerSection.Logs, Loc.T("server_section_logs"), "Note"),
        new(ServerSection.Console, Loc.T("server_section_console"), "Log")
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverview), nameof(IsPlayers), nameof(IsLists), nameof(IsSettings), nameof(IsContent), nameof(IsFiles), nameof(IsLogs), nameof(IsConsole), nameof(SectionTitle))]
    private ServerSectionItem? _section;

    [ObservableProperty] private bool _onlineModeSetting;
    [ObservableProperty] private bool _whitelistSetting;
    [ObservableProperty] private decimal? _worldBorder;
    [ObservableProperty] private bool _skinsMod;
    [ObservableProperty] private string _memoryText = "";
    [ObservableProperty] private string _uptimeText = "";

    public bool IsOverview => Section?.Section == ServerSection.Overview;
    public bool IsPlayers => Section?.Section == ServerSection.Players;
    public bool IsLists => Section?.Section == ServerSection.Lists;
    public bool IsSettings => Section?.Section == ServerSection.Settings;
    public bool IsContent => Section?.Section == ServerSection.Content;
    public bool IsFiles => Section?.Section == ServerSection.Files;
    public bool IsLogs => Section?.Section == ServerSection.Logs;
    public bool IsConsole => Section?.Section == ServerSection.Console;
    public string SectionTitle => Section?.Title ?? "";

    public ServerPlayersPage PlayersPage => _players ??= new ServerPlayersPage(this);
    public ServerListsViewModel Lists => _lists ??= new ServerListsViewModel(this);
    public ServerContentViewModel Content => _content ??= new ServerContentViewModel(this);
    public ServerFilesViewModel Files => _files ??= new ServerFilesViewModel(this);
    public ServerLogsViewModel Logs => _logs ??= new ServerLogsViewModel(this);

    public bool WhitelistEnabled => Config.Whitelist;
    public bool FilesDirty => _files?.Dirty == true;
    public string CoreText => ServerCores.Display(Config);
    public string AddressText => "localhost:" + Config.Port;
    public string LanText => Config.AllowLan ? string.Join(", ", FileEntryHelpers.LanAddresses().Select(a => a + ":" + Config.Port)) : Loc.T("server_overview_lanOff");
    public string PlayersCountText => Loc.T("server_overview_players", OnlinePlayers.Count, Config.MaxPlayers);
    public string ModeText => Config.OnlineMode ? Loc.T("server_overview_online") : Loc.T("server_overview_offline");
    public bool SupportsContent => ServerContent.Supported(Config);
    public bool SkinsModAvailable => ServerContent.SkinsProject(Config) != null;
    public string SkinsModName => ServerContent.SkinsProject(Config) == "skinsrestorer" ? "SkinsRestorer" : "SkinRestorer";

    partial void OnSectionChanged(ServerSectionItem? value)
    {
        switch (value?.Section)
        {
            case ServerSection.Lists:
                Lists.Reload();
                break;
            case ServerSection.Content:
                Content.ReloadInstalled();
                break;
            case ServerSection.Logs:
                Logs.Reload();
                break;
            case ServerSection.Files:
                if (!Files.IsEditing) Files.Reload();
                break;
            case ServerSection.Players:
                PlayersPage.ReloadKnown();
                break;
        }
    }

    [RelayCommand] private void ShowSection(ServerSectionItem item) => Section = item;

    public void OpenPanel()
    {
        Section ??= Sections[0];
        LoadPanelSettings();
        _timer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => UpdateStats());
        _timer.Start();
        UpdateStats();
    }

    public void ClosePanel() => _timer?.Stop();

    void LoadPanelSettings()
    {
        OnlineModeSetting = Config.OnlineMode;
        WhitelistSetting = Config.Whitelist;
        WorldBorder = Config.WorldBorder > 0 ? Config.WorldBorder : null;
        SkinsMod = Config.SkinsMod;
    }

    void UpdateStats()
    {
        if (_process is { } p)
        {
            MemoryText = FileEntryHelpers.Size(p.MemoryBytes);
            var up = DateTimeOffset.Now - p.Started;
            UptimeText = up.TotalHours >= 1 ? $"{(int)up.TotalHours} ч {up.Minutes} мин" : $"{up.Minutes} мин {up.Seconds} с";
        }
        else
        {
            MemoryText = "-";
            UptimeText = "-";
        }
    }

    public bool IsOnline(string name) => OnlinePlayers.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public void Send(string command)
    {
        if (_process == null) return;
        AppendLog("> " + command, true);
        _process.SendCommand(command);
    }

    void OnProcessLine(string line)
    {
        var m = ServerProcess.Message(line);
        Match match;
        if ((match = Joined.Match(m)).Success)
        {
            var name = match.Groups[1].Value;
            Dispatcher.UIThread.Post(() => SetOnline(name, true));
        }
        else if ((match = Left.Match(m)).Success)
        {
            var name = match.Groups[1].Value;
            Dispatcher.UIThread.Post(() => SetOnline(name, false));
        }
        else if ((match = ListReply.Match(m)).Success)
        {
            var names = match.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(n => Regex.Replace(n, @"\s*\(.*\)$", "")).Where(n => Regex.IsMatch(n, "^[A-Za-z0-9_]{1,16}$")).ToList();
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var p in OnlinePlayers.Where(p => !names.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).ToList()) OnlinePlayers.Remove(p);
                foreach (var n in names) SetOnline(n, true);
            });
        }
    }

    void SetOnline(string name, bool online)
    {
        var existing = OnlinePlayers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (online && existing == null) OnlinePlayers.Add(new OnlinePlayerViewModel(name));
        if (!online && existing != null) OnlinePlayers.Remove(existing);
        OnPropertyChanged(nameof(PlayersCountText));
        _players?.OnOnlineChanged(name);
    }

    void OnServerReady()
    {
        if (Config.WorldBorder > 0) _process?.SendCommand("worldborder set " + Config.WorldBorder);
        _process?.SendCommand("list");
        _players?.Card?.NotifyServerState();
    }

    void OnServerExited()
    {
        OnlinePlayers.Clear();
        OnPropertyChanged(nameof(PlayersCountText));
        _players?.Card?.NotifyServerState();
        UpdateStats();
    }

    public async Task EditListAsync(ServerList list, string key, bool add)
    {
        if (IsRunning && _process != null)
        {
            Send(ServerPlayers.Command(list, key, add));
            return;
        }
        await ServerPlayers.EditFileAsync(Server, list, key, add, CancellationToken.None);
    }

    public async Task SetWhitelistAsync(bool on)
    {
        Config.Whitelist = on;
        WhitelistSetting = on;
        Server.Save();
        if (Config.Installed) ServerInstaller.WriteProperties(Server);
        if (IsRunning) Send(on ? "whitelist on" : "whitelist off");
        OnPropertyChanged(nameof(WhitelistEnabled));
        await Task.CompletedTask;
    }

    void SavePanelSettings()
    {
        var liveCommands = new List<string>();
        if (IsRunning)
        {
            if (Difficulty != Config.Difficulty) liveCommands.Add("difficulty " + Difficulty);
            if (GameMode != Config.GameMode) liveCommands.Add("defaultgamemode " + GameMode);
            if (WhitelistSetting != Config.Whitelist) liveCommands.Add(WhitelistSetting ? "whitelist on" : "whitelist off");
            var border = (int)(WorldBorder ?? 0);
            if (border != Config.WorldBorder) liveCommands.Add("worldborder set " + (border > 0 ? border : 59999968));
        }
        Config.OnlineMode = OnlineModeSetting;
        Config.Whitelist = WhitelistSetting;
        Config.WorldBorder = Math.Max(0, (int)(WorldBorder ?? 0));
        Config.SkinsMod = SkinsMod;
        foreach (var c in liveCommands) Send(c);
        OnPropertyChanged(nameof(WhitelistEnabled));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(LanText));
        OnPropertyChanged(nameof(AddressText));
        OnPropertyChanged(nameof(PlayersCountText));
    }

    async Task AfterSaveAsync()
    {
        if (Config.SkinsMod && Config.Installed && SkinsModAvailable && !ServerContent.HasSkinsMod(Server))
        {
            await Task.Run(() => ServerContent.EnsureSkinsModAsync(Server, new LogSink(this), CancellationToken.None));
            _content?.ReloadInstalled();
        }
    }

    public void ReloadFromProperties()
    {
        var path = Path.Combine(Server.GameDir, "server.properties");
        if (!File.Exists(path)) return;
        foreach (var line in File.ReadAllLines(path))
        {
            var i = line.IndexOf('=');
            if (i <= 0 || line.StartsWith('#')) continue;
            var key = line[..i].Trim();
            var value = line[(i + 1)..].Trim();
            switch (key)
            {
                case "online-mode": Config.OnlineMode = value == "true"; break;
                case "white-list": Config.Whitelist = value == "true"; break;
                case "max-players" when int.TryParse(value, out var mp): Config.MaxPlayers = mp; break;
                case "difficulty" when Difficulties.Contains(value): Config.Difficulty = value; break;
                case "gamemode" when GameModes.Contains(value): Config.GameMode = value; break;
                case "pvp": Config.Pvp = value == "true"; break;
                case "motd": Config.Motd = value; break;
                case "server-port" when int.TryParse(value, out var port): Config.Port = port; break;
            }
        }
        Server.Save();
        LoadSettings();
        LoadPanelSettings();
    }
}

public partial class ServerPlayersPage : ViewModelBase
{
    readonly ServerViewModel _server;

    public ServerPlayersPage(ServerViewModel server)
    {
        _server = server;
        ReloadKnown();
    }

    public ObservableCollection<OnlinePlayerViewModel> Online => _server.OnlinePlayers;
    public ObservableCollection<OnlinePlayerViewModel> Known { get; } = [];

    [ObservableProperty] private PlayerCardViewModel? _card;
    [ObservableProperty] private string _search = "";

    public bool HasCard => Card != null;
    public bool NoOnline => Online.Count == 0;

    partial void OnCardChanged(PlayerCardViewModel? value) => OnPropertyChanged(nameof(HasCard));

    partial void OnSearchChanged(string value) => ReloadKnown();

    public void ReloadKnown()
    {
        Known.Clear();
        var filter = Search.Trim();
        foreach (var name in ServerPlayers.KnownPlayers(_server.Server))
        {
            if (filter.Length > 0 && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            Known.Add(new OnlinePlayerViewModel(name) { Online = _server.IsOnline(name) });
        }
        OnPropertyChanged(nameof(NoOnline));
    }

    public void OnOnlineChanged(string name)
    {
        OnPropertyChanged(nameof(NoOnline));
        foreach (var k in Known.Where(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase))) k.Online = _server.IsOnline(name);
        if (Card != null && string.Equals(Card.Name, name, StringComparison.OrdinalIgnoreCase)) _ = Card.RefreshAsync();
        if (!Known.Any(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase))) ReloadKnown();
    }

    [RelayCommand] private void Open(OnlinePlayerViewModel player) => Card = new PlayerCardViewModel(_server, player.Name);

    [RelayCommand]
    private async Task OpenByName()
    {
        var name = await Dialogs.Prompt(Loc.T("server_players_find"), Loc.T("server_lists_nameWatermark"));
        if (string.IsNullOrWhiteSpace(name) || !Regex.IsMatch(name.Trim(), "^[A-Za-z0-9_]{1,16}$")) return;
        Card = new PlayerCardViewModel(_server, name.Trim());
    }

    [RelayCommand] private void Back() => Card = null;
}

public static class ServerListsHelper
{
    public static ServerList Whitelist => ServerList.Whitelist;
    public static ServerList Ops => ServerList.Ops;
    public static ServerList BannedPlayers => ServerList.BannedPlayers;
    public static ServerList BannedIps => ServerList.BannedIps;
}
