using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Servers;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public enum ServerSection
{
    Overview,
    Players,
    Lists,
    Settings,
    Content,
    Files,
    Logs,
    Console
}

public sealed record ServerSectionItem(ServerSection Section, string Title, string Icon);

public partial class HeadViewModel : ViewModelBase
{
    public HeadViewModel(string name)
    {
        Name = name;
        _ = LoadAsync();
    }

    public string Name { get; }
    [ObservableProperty] private Avalonia.Media.IImage? _face;
    [ObservableProperty] private Avalonia.Media.IImage? _hat;
    public bool HasFace => Face != null;

    async Task LoadAsync()
    {
        var head = await McImages.HeadAsync(Name);
        if (head == null) return;
        Dispatcher.UIThread.Post(() =>
        {
            Face = head.Face;
            Hat = head.Hat;
            OnPropertyChanged(nameof(HasFace));
        });
    }
}

public sealed partial class OnlinePlayerViewModel(string name) : ViewModelBase
{
    public string Name { get; } = name;
    public HeadViewModel Head { get; } = new(name);
    [ObservableProperty] private bool _online = true;
}

public sealed record SlotViewModel(Bitmap? Icon, string Label, string Count, string Tooltip)
{
    public bool HasIcon => Icon != null;
    public bool HasLabel => Icon == null && Label.Length > 0;
}

public sealed record StatLine(string Title, string Value);

public partial class PlayerCardViewModel : ViewModelBase
{
    readonly ServerViewModel _server;

    public PlayerCardViewModel(ServerViewModel server, string name)
    {
        _server = server;
        Name = name;
        Head = new HeadViewModel(name);
        _ = RefreshAsync();
    }

    public string Name { get; }
    public HeadViewModel Head { get; }
    public IReadOnlyList<string> GameModes { get; } = ["survival", "creative", "adventure", "spectator"];

    [ObservableProperty] private string _uuid = "";
    [ObservableProperty] private bool _online;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private double _health;
    [ObservableProperty] private double _maxHealth = 20;
    [ObservableProperty] private int _food;
    [ObservableProperty] private int _level;
    [ObservableProperty] private double _xpProgress;
    [ObservableProperty] private string _position = "";
    [ObservableProperty] private string _dimension = "";
    [ObservableProperty] private string? _gameMode;
    [ObservableProperty] private bool _whitelisted;
    [ObservableProperty] private bool _banned;
    [ObservableProperty] private bool _op;
    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private string _updated = "";
    [ObservableProperty] private bool _delXp;
    [ObservableProperty] private bool _delInventory;
    [ObservableProperty] private bool _delEnder;
    [ObservableProperty] private bool _delData;
    [ObservableProperty] private bool _delStats;
    [ObservableProperty] private bool _delAdvancements;

    bool _applying;

    public ObservableCollection<bool> Hearts { get; } = [];
    public ObservableCollection<bool> Foods { get; } = [];
    public ObservableCollection<SlotViewModel> MainSlots { get; } = [];
    public ObservableCollection<SlotViewModel> HotbarSlots { get; } = [];
    public ObservableCollection<SlotViewModel> ArmorSlots { get; } = [];
    public ObservableCollection<SlotViewModel> OffhandSlots { get; } = [];
    public ObservableCollection<StatLine> Stats { get; } = [];
    public ObservableCollection<StatLine> Distance { get; } = [];

    public string OnlineText => Online ? Loc.T("server_players_online") : Loc.T("server_players_offline");
    public string LevelText => Loc.T("server_players_level", Level);
    public bool CanAct => Online && _server.IsRunning;

    partial void OnOnlineChanged(bool value)
    {
        OnPropertyChanged(nameof(OnlineText));
        OnPropertyChanged(nameof(CanAct));
    }

    partial void OnLevelChanged(int value) => OnPropertyChanged(nameof(LevelText));

    public void NotifyServerState() => OnPropertyChanged(nameof(CanAct));

    [RelayCommand]
    public async Task RefreshAsync()
    {
        Loading = true;
        Status = "";
        try
        {
            var server = _server.Server;
            Uuid = await ServerPlayers.ResolveUuidAsync(server, Name, CancellationToken.None);
            Online = _server.IsOnline(Name);
            _applying = true;
            Whitelisted = ServerPlayers.Contains(server, ServerList.Whitelist, Name);
            Banned = ServerPlayers.Contains(server, ServerList.BannedPlayers, Name);
            Op = ServerPlayers.Contains(server, ServerList.Ops, Name);
            _applying = false;
            PlayerDetails? details = null;
            if (Online && _server.Process is { } process)
            {
                var reply = await process.RequestAsync("data get entity " + Name, m => m.StartsWith(Name + " has the following entity data", StringComparison.Ordinal), TimeSpan.FromSeconds(4));
                if (reply != null) details = ServerPlayers.FromSnbt(reply);
                process.SendCommand("save-all");
                await Task.Delay(400);
            }
            details ??= await Task.Run(() => ServerPlayers.FromFile(server, Uuid));
            Apply(details);
            var stats = await Task.Run(() => ServerPlayers.Stats(server, Uuid));
            ApplyStats(stats);
            Updated = Loc.T("server_players_updated", DateTime.Now.ToString("HH:mm:ss"));
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        finally
        {
            _applying = false;
            Loading = false;
        }
    }

    void Apply(PlayerDetails? d)
    {
        HasData = d != null;
        Hearts.Clear();
        Foods.Clear();
        MainSlots.Clear();
        HotbarSlots.Clear();
        ArmorSlots.Clear();
        OffhandSlots.Clear();
        if (d == null) return;
        Health = d.Health;
        MaxHealth = d.MaxHealth;
        Food = d.Food;
        Level = d.Level;
        XpProgress = Math.Clamp(d.XpProgress, 0, 1);
        Position = $"X {d.X:0.00}   Y {d.Y:0.00}   Z {d.Z:0.00}";
        Dimension = d.Dimension;
        _applying = true;
        GameMode = GameModes.ElementAtOrDefault(d.GameMode) ?? GameModes[0];
        _applying = false;
        var hearts = (int)Math.Ceiling(d.MaxHealth / 2);
        for (var i = 0; i < Math.Min(hearts, 20); i++) Hearts.Add(d.Health > i * 2);
        for (var i = 0; i < 10; i++) Foods.Add(d.Food > i * 2);
        var mc = _server.Config.MinecraftVersion;
        SlotViewModel Slot(ItemStack? s) => s == null
            ? new SlotViewModel(null, "", "", "")
            : new SlotViewModel(McImages.Item(mc, s.Id), Abbrev(s.ShortId), s.Count > 1 ? s.Count.ToString() : "", s.Id + (s.Count > 1 ? " ×" + s.Count : ""));
        for (var i = 9; i < 36; i++) MainSlots.Add(Slot(d.Inventory.GetValueOrDefault(i)));
        for (var i = 0; i < 9; i++) HotbarSlots.Add(Slot(d.Inventory.GetValueOrDefault(i)));
        foreach (var part in new[] { "head", "chest", "legs", "feet" }) ArmorSlots.Add(Slot(d.Equipment.GetValueOrDefault(part)));
        OffhandSlots.Add(Slot(d.Equipment.GetValueOrDefault("offhand")));
    }

    static string Abbrev(string id)
    {
        var parts = id.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "?" : string.Concat(parts.Take(3).Select(p => char.ToUpperInvariant(p[0])));
    }

    void ApplyStats(PlayerStats? s)
    {
        Stats.Clear();
        Distance.Clear();
        if (s == null) return;
        var time = TimeSpan.FromSeconds(s.PlayTicks / 20.0);
        Stats.Add(new StatLine(Loc.T("server_stats_playtime"), time.TotalMinutes < 1 ? Loc.T("server_stats_lessMinute") : time.TotalHours >= 1 ? $"{(int)time.TotalHours} ч {time.Minutes} мин" : $"{time.Minutes} мин"));
        Stats.Add(new StatLine(Loc.T("server_stats_playerKills"), s.PlayerKills.ToString()));
        Stats.Add(new StatLine(Loc.T("server_stats_deaths"), s.Deaths.ToString()));
        Stats.Add(new StatLine(Loc.T("server_stats_kd"), s.Deaths == 0 ? s.PlayerKills.ToString() : (s.PlayerKills / (double)s.Deaths).ToString("0.00")));
        Stats.Add(new StatLine(Loc.T("server_stats_mobKills"), s.MobKills.ToString()));
        Stats.Add(new StatLine(Loc.T("server_stats_mined"), s.Mined.ToString()));
        Stats.Add(new StatLine(Loc.T("server_stats_used"), s.Used.ToString()));
        Distance.Add(new StatLine(Loc.T("server_stats_total"), (s.TotalCm / 100).ToString()));
        Distance.Add(new StatLine(Loc.T("server_stats_fall"), (s.FallCm / 100).ToString()));
        Distance.Add(new StatLine(Loc.T("server_stats_walk"), (s.WalkCm / 100).ToString()));
        Distance.Add(new StatLine(Loc.T("server_stats_sprint"), (s.SprintCm / 100).ToString()));
    }

    async Task RunAndRefresh(params string[] commands)
    {
        if (_server.Process is not { } p) return;
        foreach (var c in commands) _server.Send(c);
        await Task.Delay(700);
        await RefreshAsync();
    }

    [RelayCommand] private Task Kick() => RunAndRefresh("kick " + Name);
    [RelayCommand] private Task Kill() => RunAndRefresh("kill " + Name);
    [RelayCommand] private Task Starve() => RunAndRefresh($"effect give {Name} minecraft:hunger 20 120");
    [RelayCommand] private Task Heal() => RunAndRefresh($"effect give {Name} minecraft:instant_health 1 10", $"effect give {Name} minecraft:regeneration 3 5");
    [RelayCommand] private Task Feed() => RunAndRefresh($"effect give {Name} minecraft:saturation 2 20");

    [RelayCommand]
    private async Task Teleport()
    {
        var target = await Dialogs.Prompt(Loc.T("server_players_teleport"), Loc.T("server_players_teleportHint"));
        if (string.IsNullOrWhiteSpace(target)) return;
        var clean = Regex.Replace(target.Trim(), @"[^\w\s\.\-~^]", "");
        if (clean.Length == 0) return;
        await RunAndRefresh($"tp {Name} {clean}");
    }

    partial void OnGameModeChanged(string? value)
    {
        if (_applying || value == null || !CanAct) return;
        _ = RunAndRefresh($"gamemode {value} {Name}");
    }

    partial void OnWhitelistedChanged(bool value) => _ = ToggleList(ServerList.Whitelist, value);
    partial void OnBannedChanged(bool value) => _ = ToggleList(ServerList.BannedPlayers, value);
    partial void OnOpChanged(bool value) => _ = ToggleList(ServerList.Ops, value);

    async Task ToggleList(ServerList list, bool add)
    {
        if (_applying) return;
        try
        {
            await _server.EditListAsync(list, Name, add);
            await Task.Delay(500);
            await RefreshAsync();
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private async Task DeleteData()
    {
        if (!(DelXp || DelInventory || DelEnder || DelData || DelStats || DelAdvancements)) return;
        if (!await Dialogs.Confirm(Loc.T("server_players_deleteTitle"), Loc.T("server_players_deleteConfirm", Name))) return;
        var done = new List<string>();
        if (Online && _server.Process != null)
        {
            if (DelXp)
            {
                _server.Send($"xp set {Name} 0 levels");
                _server.Send($"xp set {Name} 0 points");
                done.Add(Loc.T("server_players_delXp"));
            }
            if (DelInventory)
            {
                _server.Send("clear " + Name);
                done.Add(Loc.T("server_players_delInventory"));
            }
            if (DelEnder)
            {
                for (var i = 0; i < 27; i++) _server.Send($"item replace entity {Name} enderchest.{i} with minecraft:air");
                done.Add(Loc.T("server_players_delEnder"));
            }
        }
        if (DelData || DelStats || DelAdvancements)
        {
            if (Online)
            {
                Status = Loc.T("server_players_deleteOnline");
            }
            else
            {
                try
                {
                    done.AddRange(ServerPlayers.DeleteFiles(_server.Server, Uuid, DelData, DelStats, DelAdvancements));
                }
                catch (Exception e)
                {
                    Status = e.Message;
                }
            }
        }
        DelXp = DelInventory = DelEnder = DelData = DelStats = DelAdvancements = false;
        if (done.Count > 0) Status = Loc.T("server_players_deleted", string.Join(", ", done));
        await Task.Delay(500);
        await RefreshAsync();
    }

    [RelayCommand]
    private void SelectAllDelete()
    {
        var all = !(DelXp && DelInventory && DelEnder && DelData && DelStats && DelAdvancements);
        DelXp = DelInventory = DelEnder = DelData = DelStats = DelAdvancements = all;
    }
}

public sealed partial class ListEntryViewModel(ListEntry entry, ServerList list) : ViewModelBase
{
    public ListEntry Entry { get; } = entry;
    public ServerList List { get; } = list;
    public string Key => Entry.Key;
    public string Detail => Entry.Detail;
    public bool IsPlayer => List != ServerList.BannedIps;
    public HeadViewModel? Head { get; } = list != ServerList.BannedIps ? new HeadViewModel(entry.Key) : null;
}

public partial class ServerListsViewModel : ViewModelBase
{
    readonly ServerViewModel _server;

    public ServerListsViewModel(ServerViewModel server)
    {
        _server = server;
        Reload();
    }

    public IReadOnlyList<(ServerList List, string Title)> Kinds { get; } =
    [
        (ServerList.Whitelist, Loc.T("server_lists_whitelist")),
        (ServerList.Ops, Loc.T("server_lists_ops")),
        (ServerList.BannedPlayers, Loc.T("server_lists_banned")),
        (ServerList.BannedIps, Loc.T("server_lists_bannedIps"))
    ];

    [ObservableProperty] private ServerList _current = ServerList.Whitelist;
    [ObservableProperty] private string _newEntry = "";
    [ObservableProperty] private string _status = "";

    public ObservableCollection<ListEntryViewModel> Entries { get; } = [];
    public string Title => Kinds.First(k => k.List == Current).Title;
    public string Watermark => Current == ServerList.BannedIps ? Loc.T("server_lists_ipWatermark") : Loc.T("server_lists_nameWatermark");
    public bool IsWhitelist => Current == ServerList.Whitelist;
    public bool WhitelistOn => _server.WhitelistEnabled;
    public string WhitelistHint => WhitelistOn ? Loc.T("server_lists_whitelistOn") : Loc.T("server_lists_whitelistOff");

    partial void OnCurrentChanged(ServerList value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Watermark));
        OnPropertyChanged(nameof(IsWhitelist));
        Reload();
    }

    [RelayCommand] private void Show(ServerList list) => Current = list;

    public void Reload()
    {
        Entries.Clear();
        foreach (var e in ServerPlayers.Read(_server.Server, Current)) Entries.Add(new ListEntryViewModel(e, Current));
        OnPropertyChanged(nameof(WhitelistOn));
        OnPropertyChanged(nameof(WhitelistHint));
    }

    [RelayCommand]
    private async Task Add()
    {
        var key = NewEntry.Trim();
        if (key.Length == 0) return;
        var valid = Current == ServerList.BannedIps ? IPAddress.TryParse(key, out _) : Regex.IsMatch(key, "^[A-Za-z0-9_]{1,16}$");
        if (!valid)
        {
            Status = Current == ServerList.BannedIps ? Loc.T("server_lists_badIp") : Loc.T("server_lists_badName");
            return;
        }
        await Edit(key, true);
        NewEntry = "";
    }

    [RelayCommand]
    private Task Remove(ListEntryViewModel entry) => Edit(entry.Key, false);

    async Task Edit(string key, bool add)
    {
        Status = "";
        try
        {
            await _server.EditListAsync(Current, key, add);
            await Task.Delay(_server.IsRunning ? 600 : 0);
            Reload();
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private async Task ToggleWhitelist()
    {
        await _server.SetWhitelistAsync(!_server.WhitelistEnabled);
        Reload();
    }
}

public sealed record ServerFileItem(ServerFile File)
{
    public string Name => File.Name;
    public string SizeText => FileEntryHelpers.Size(File.Size);
    public bool Enabled => File.Enabled;
}

public sealed partial class ServerProjectViewModel(ServerProject project) : ViewModelBase
{
    public ServerProject Project { get; } = project;
    public string Title => Project.Title;
    public string Description => Project.Description;
    public string Meta => Loc.T("server_content_meta", Project.Author, FileEntryHelpers.Count(Project.Downloads));
    [ObservableProperty] private Bitmap? _icon;
    [ObservableProperty] private bool _installing;
    [ObservableProperty] private bool _installed;

    public async Task LoadIconAsync()
    {
        if (Project.IconUrl is not { } url || !url.StartsWith("https://", StringComparison.Ordinal)) return;
        try
        {
            var bytes = await Net.Client.GetByteArrayAsync(url);
            var bmp = Bitmap.DecodeToWidth(new MemoryStream(bytes), 48);
            Dispatcher.UIThread.Post(() => Icon = bmp);
        }
        catch (Exception)
        {
        }
    }
}

public partial class ServerContentViewModel : ViewModelBase
{
    readonly ServerViewModel _server;
    CancellationTokenSource? _searchCts;

    public ServerContentViewModel(ServerViewModel server)
    {
        _server = server;
        ReloadInstalled();
        if (Supported) _ = Search();
    }

    public bool Supported => ServerContent.Supported(_server.Config);
    public bool IsPlugins => _server.Config.IsPluginServer;
    public string Title => IsPlugins ? Loc.T("server_content_plugins") : Loc.T("server_content_mods");
    public string InstalledTitle => IsPlugins ? Loc.T("server_content_installedPlugins") : Loc.T("server_content_installedMods");

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _searching;
    [ObservableProperty] private string _status = "";

    public ObservableCollection<ServerFileItem> InstalledFiles { get; } = [];
    public ObservableCollection<ServerProjectViewModel> Results { get; } = [];

    public void ReloadInstalled()
    {
        InstalledFiles.Clear();
        foreach (var f in ServerContent.Installed(_server.Server)) InstalledFiles.Add(new ServerFileItem(f));
    }

    partial void OnQueryChanged(string value) => _ = DebouncedSearch();

    async Task DebouncedSearch()
    {
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(400, cts.Token);
            await Search();
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private async Task Search()
    {
        if (!Supported) return;
        Searching = true;
        Status = "";
        try
        {
            var list = await ServerContent.SearchAsync(_server.Config, Query.Trim(), 0, CancellationToken.None);
            Results.Clear();
            var installed = InstalledFiles.Select(f => f.Name.ToLowerInvariant()).ToList();
            foreach (var p in list)
            {
                var vm = new ServerProjectViewModel(p) { Installed = installed.Any(n => n.Contains(p.Slug.ToLowerInvariant())) };
                Results.Add(vm);
                _ = vm.LoadIconAsync();
            }
            if (Results.Count == 0) Status = Loc.T("server_content_nothing");
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        finally
        {
            Searching = false;
        }
    }

    [RelayCommand]
    private async Task Install(ServerProjectViewModel project)
    {
        project.Installing = true;
        Status = "";
        try
        {
            var files = await Task.Run(() => ServerContent.InstallAsync(_server.Server, project.Project.Id, new StatusSink(this), CancellationToken.None));
            project.Installed = true;
            Status = files.Count == 0 ? Loc.T("server_content_already") : Loc.T("server_content_installed", string.Join(", ", files)) + (_server.IsRunning ? " " + Loc.T("server_savedRestart") : "");
            ReloadInstalled();
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        finally
        {
            project.Installing = false;
        }
    }

    [RelayCommand]
    private void Toggle(ServerFileItem item)
    {
        try
        {
            ServerContent.SetEnabled(item.File, !item.Enabled);
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        ReloadInstalled();
    }

    [RelayCommand]
    private async Task Delete(ServerFileItem item)
    {
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("files_deleteText", item.Name))) return;
        try
        {
            if (OperatingSystem.IsWindows()) RecycleBin.Send(item.File.Path);
            else File.Delete(item.File.Path);
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        ReloadInstalled();
    }

    [RelayCommand] private void OpenFolder() => Dialogs.OpenPath(ServerContent.Folder(_server.Server));
    [RelayCommand] private void OpenPage(ServerProjectViewModel project) => Dialogs.OpenUrl(project.Project.PageUrl);

    sealed class StatusSink(ServerContentViewModel vm) : IProgressSink
    {
        public void Status(string text) => Dispatcher.UIThread.Post(() => vm.Status = text);
        public void Progress(double fraction) { }
        public void Log(string line) => Dispatcher.UIThread.Post(() => vm.Status = line);
    }
}

public sealed record PanelEntry(string Name, string Path, bool IsDirectory, long Size, DateTime Modified)
{
    public string SizeText => IsDirectory ? "" : FileEntryHelpers.Size(Size);
    public string ModifiedText => Modified.ToString("dd.MM.yyyy HH:mm");
    public string Icon => IsDirectory ? "Folder" : "Note";
}

public partial class ServerFilesViewModel : ViewModelBase
{
    static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".properties", ".json", ".json5", ".yml", ".yaml", ".txt", ".toml", ".cfg", ".conf", ".ini", ".log", ".mcmeta", ".snbt", ".md", ".csv", ".xml", ".sk", ".js"
    };

    readonly ServerViewModel _server;
    string _savedText = "";

    public ServerFilesViewModel(ServerViewModel server)
    {
        _server = server;
        Reload();
    }

    string Root => _server.Server.GameDir;

    [ObservableProperty] private string _relative = "";
    [ObservableProperty] private PanelEntry? _selected;
    [ObservableProperty] private string? _editingPath;
    [ObservableProperty] private string _editorText = "";
    [ObservableProperty] private string _status = "";

    public ObservableCollection<PanelEntry> Entries { get; } = [];
    public string PathText => "/" + Relative.Replace('\\', '/');
    public bool IsEditing => EditingPath != null;
    public string EditingName => EditingPath == null ? "" : Path.GetRelativePath(Root, EditingPath).Replace('\\', '/');
    public bool Dirty => IsEditing && EditorText != _savedText;
    public bool CanGoUp => Relative.Length > 0;

    partial void OnRelativeChanged(string value)
    {
        OnPropertyChanged(nameof(PathText));
        OnPropertyChanged(nameof(CanGoUp));
    }

    partial void OnEditingPathChanged(string? value)
    {
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(EditingName));
        OnPropertyChanged(nameof(Dirty));
    }

    partial void OnEditorTextChanged(string value) => OnPropertyChanged(nameof(Dirty));

    string Current => (Relative.Length == 0 ? Root : SafePaths.Combine(Root, Relative)) ?? Root;

    [RelayCommand]
    public void Reload()
    {
        Entries.Clear();
        Status = "";
        var dir = Current;
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(Root);
            Relative = "";
            dir = Root;
        }
        try
        {
            foreach (var d in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase))
                Entries.Add(new PanelEntry(Path.GetFileName(d), d, true, 0, Directory.GetLastWriteTime(d)));
            foreach (var f in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
            {
                var info = new FileInfo(f);
                Entries.Add(new PanelEntry(info.Name, f, false, info.Length, info.LastWriteTime));
            }
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private void Up()
    {
        if (!CanGoUp) return;
        var parent = Path.GetDirectoryName(Relative);
        Relative = parent ?? "";
        Reload();
    }

    [RelayCommand]
    private async Task Open(PanelEntry? entry)
    {
        entry ??= Selected;
        if (entry == null) return;
        if (entry.IsDirectory)
        {
            Relative = Path.GetRelativePath(Root, entry.Path);
            if (Relative == ".") Relative = "";
            Reload();
            return;
        }
        if (!await ConfirmLeaveEditor()) return;
        if (TextExtensions.Contains(Path.GetExtension(entry.Name)) && entry.Size < 4 * 1024 * 1024)
        {
            try
            {
                using var s = new FileStream(entry.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(s, Encoding.UTF8);
                _savedText = await r.ReadToEndAsync();
                EditorText = _savedText;
                EditingPath = entry.Path;
            }
            catch (Exception e)
            {
                Status = e.Message;
            }
            return;
        }
        Dialogs.RevealInFolder(entry.Path);
    }

    public async Task<bool> ConfirmLeaveEditor()
    {
        if (!Dirty) return true;
        var choice = await Dialogs.Choice(Loc.T("overlay_unsavedTitle"), Loc.T("overlay_unsavedText"), Loc.T("overlay_save"), Loc.T("overlay_discard"), Loc.T("common_cancel"));
        if (choice == 0) return await SaveFile();
        return choice == 1;
    }

    [RelayCommand]
    public async Task<bool> SaveFile()
    {
        if (EditingPath == null) return true;
        try
        {
            await File.WriteAllTextAsync(EditingPath, EditorText, new UTF8Encoding(false));
            _savedText = EditorText;
            OnPropertyChanged(nameof(Dirty));
            Status = Loc.T("settings_saved") + (_server.IsRunning ? " " + Loc.T("server_savedRestart") : "");
            if (Path.GetFileName(EditingPath).Equals("server.properties", StringComparison.OrdinalIgnoreCase)) _server.ReloadFromProperties();
            return true;
        }
        catch (Exception e)
        {
            Status = e.Message;
            return false;
        }
    }

    [RelayCommand]
    private async Task CloseEditor()
    {
        if (!await ConfirmLeaveEditor()) return;
        EditingPath = null;
        EditorText = "";
        _savedText = "";
        Reload();
    }

    [RelayCommand]
    private async Task Delete(PanelEntry? entry)
    {
        entry ??= Selected;
        if (entry == null) return;
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("files_deleteText", entry.Name))) return;
        try
        {
            if (OperatingSystem.IsWindows()) RecycleBin.Send(entry.Path);
            else if (entry.IsDirectory) Directory.Delete(entry.Path, true);
            else File.Delete(entry.Path);
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        Reload();
    }

    [RelayCommand]
    private async Task Rename(PanelEntry? entry)
    {
        entry ??= Selected;
        if (entry == null) return;
        var name = await Dialogs.Prompt(Loc.T("server_files_rename"), Loc.T("new_name"), entry.Name);
        if (string.IsNullOrWhiteSpace(name) || name == entry.Name) return;
        if (!SafePaths.IsPlainFileName(name.Trim()))
        {
            Status = Loc.T("server_files_badName");
            return;
        }
        try
        {
            var target = Path.Combine(Path.GetDirectoryName(entry.Path)!, name.Trim());
            if (entry.IsDirectory) Directory.Move(entry.Path, target);
            else File.Move(entry.Path, target);
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        Reload();
    }

    [RelayCommand]
    private async Task NewFolder()
    {
        var name = await Dialogs.Prompt(Loc.T("server_files_newFolder"), Loc.T("new_name"));
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!SafePaths.IsPlainFileName(name.Trim()))
        {
            Status = Loc.T("server_files_badName");
            return;
        }
        Directory.CreateDirectory(Path.Combine(Current, name.Trim()));
        Reload();
    }

    public void Upload(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                var name = Path.GetFileName(path);
                if (File.Exists(path)) File.Copy(path, Path.Combine(Current, name), true);
            }
            catch (Exception e)
            {
                Status = e.Message;
            }
        }
        Reload();
    }

    [RelayCommand] private void OpenInExplorer() => Dialogs.OpenPath(Current);
}

public partial class ServerLogsViewModel : ViewModelBase
{
    readonly ServerViewModel _server;

    public ServerLogsViewModel(ServerViewModel server)
    {
        _server = server;
        Reload();
    }

    public ObservableCollection<PanelEntry> Files { get; } = [];
    [ObservableProperty] private PanelEntry? _selected;
    [ObservableProperty] private string _content = "";

    partial void OnSelectedChanged(PanelEntry? value) => _ = LoadAsync(value);

    [RelayCommand]
    public void Reload()
    {
        var keep = Selected?.Name;
        Files.Clear();
        var dir = Path.Combine(_server.Server.GameDir, "logs");
        if (Directory.Exists(dir))
        {
            foreach (var f in Directory.GetFiles(dir).Where(f => f.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".log.gz", StringComparison.OrdinalIgnoreCase))
                         .Select(f => new FileInfo(f)).OrderByDescending(f => f.Name == "latest.log").ThenByDescending(f => f.LastWriteTime))
                Files.Add(new PanelEntry(f.Name, f.FullName, false, f.Length, f.LastWriteTime));
        }
        Selected = Files.FirstOrDefault(f => f.Name == keep) ?? Files.FirstOrDefault();
        if (Selected != null) _ = LoadAsync(Selected);
    }

    async Task LoadAsync(PanelEntry? entry)
    {
        if (entry == null)
        {
            Content = "";
            return;
        }
        try
        {
            var text = await Task.Run(() =>
            {
                using var file = new FileStream(entry.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                Stream s = entry.Name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(file, CompressionMode.Decompress) : file;
                using var r = new StreamReader(s, Encoding.UTF8);
                var all = r.ReadToEnd();
                return all.Length > 400_000 ? all[^400_000..] : all;
            });
            Content = text;
        }
        catch (Exception e)
        {
            Content = e.Message;
        }
    }

    [RelayCommand] private void OpenFolder() => Dialogs.OpenPath(Path.Combine(_server.Server.GameDir, "logs"));
}

public static class FileEntryHelpers
{
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} КБ",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} МБ",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.##} ГБ"
    };

    public static string Count(long n) => n switch
    {
        >= 1_000_000 => $"{n / 1_000_000.0:0.#}M",
        >= 1_000 => $"{n / 1_000.0:0.#}K",
        _ => n.ToString()
    };

    public static IEnumerable<string> LanAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString())
                .Distinct()
                .ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }
}
