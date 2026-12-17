using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Loaders;
using Tealauncher.Core.Servers;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public enum ServerState
{
    Stopped,
    Installing,
    Starting,
    Running,
    Stopping
}

public partial class ServerViewModel : ViewModelBase
{
    static readonly IBrush Normal = new ImmutableSolidColorBrush(Color.Parse("#D4D6DB"));
    static readonly IBrush Warn = new ImmutableSolidColorBrush(Color.Parse("#E3C26B"));
    static readonly IBrush Err = new ImmutableSolidColorBrush(Color.Parse("#FF7B72"));
    static readonly IBrush Info = new ImmutableSolidColorBrush(Color.Parse("#4FD1C1"));

    readonly MainWindowViewModel _main;
    ServerProcess? _process;

    public ServerViewModel(MainWindowViewModel main, ServerInstance server)
    {
        _main = main;
        Server = server;
        LoadSettings();
    }

    public ServerInstance Server { get; }
    public ServerConfig Config => Server.Config;
    public ObservableCollection<LogLine> Log { get; } = [];
    public string Name => Config.Name;
    public string VersionText => Config.Platform != null || Config.Loader == LoaderType.Vanilla
        ? $"{Config.MinecraftVersion} • {ServerCores.Display(Config)}"
        : $"{Config.MinecraftVersion} • {LoaderNames.Display(Config.Loader)} {Config.LoaderVersion?.Replace(Config.MinecraftVersion + "-", "")}";
    public int Port => Config.Port;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(IsRunning), nameof(CanStart), nameof(CanStop), nameof(StateBrush))]
    private ServerState _state;

    [ObservableProperty] private string _command = "";
    [ObservableProperty] private string _motd = "";
    [ObservableProperty] private decimal? _maxPlayers;
    [ObservableProperty] private decimal? _memory;
    [ObservableProperty] private decimal? _portValue;
    [ObservableProperty] private string _difficulty = "normal";
    [ObservableProperty] private string _gameMode = "survival";
    [ObservableProperty] private bool _pvp;
    [ObservableProperty] private bool _share;
    [ObservableProperty] private bool _allowLan;
    [ObservableProperty] private bool _eula;
    [ObservableProperty] private string _savedText = "";

    public IReadOnlyList<string> Difficulties { get; } = ["peaceful", "easy", "normal", "hard"];
    public IReadOnlyList<string> GameModes { get; } = ["survival", "creative", "adventure", "spectator"];

    public bool IsRunning => State == ServerState.Running;
    public bool CanStart => State == ServerState.Stopped;
    public bool CanStop => State is ServerState.Running or ServerState.Starting;
    public string StateText => Loc.T("server_state_" + State.ToString().ToLowerInvariant());
    public IBrush StateBrush => new ImmutableSolidColorBrush(Color.Parse(State switch
    {
        ServerState.Running => "#5BD27A",
        ServerState.Stopped => "#7A7D85",
        _ => "#E3C26B"
    }));

    void LoadSettings()
    {
        Motd = Config.Motd;
        MaxPlayers = Config.MaxPlayers;
        Memory = Config.MaxMemory;
        PortValue = Config.Port;
        Difficulty = Config.Difficulty;
        GameMode = Config.GameMode;
        Pvp = Config.Pvp;
        Share = Config.ShareWithFriends;
        AllowLan = Config.AllowLan;
        Eula = Config.EulaAccepted;
        LoadPanelSettings();
    }

    public void AppendLog(string text, bool launcher = false)
    {
        var brush = launcher ? Info : text.Contains("ERROR") || text.Contains("Exception") ? Err : text.Contains("WARN") ? Warn : Normal;
        Dispatcher.UIThread.Post(() =>
        {
            Log.Add(new LogLine(launcher ? "[Tealauncher] " + text : text, brush));
            while (Log.Count > 5000) Log.RemoveAt(0);
        });
    }

    [RelayCommand]
    private void SaveSettings()
    {
        Config.Motd = string.IsNullOrWhiteSpace(Motd) ? Config.Name : Motd.Trim();
        Config.MaxPlayers = (int)(MaxPlayers ?? 10);
        Config.MaxMemory = (int)(Memory ?? 3072);
        Config.Port = (int)(PortValue ?? 25565);
        Config.Difficulty = Difficulty;
        Config.GameMode = GameMode;
        Config.Pvp = Pvp;
        Config.ShareWithFriends = Share;
        Config.AllowLan = AllowLan;
        Config.EulaAccepted = Eula;
        SavePanelSettings();
        Server.Save();
        if (Config.Installed) ServerInstaller.WriteProperties(Server);
        SavedText = IsRunning ? Loc.T("server_savedRestart") : Loc.T("settings_saved");
        OnPropertyChanged(nameof(Port));
        _main.Social.OnServerChanged(this);
        _ = AfterSaveAsync();
    }

    [RelayCommand]
    private async Task Start()
    {
        if (!CanStart) return;
        if (!Config.EulaAccepted)
        {
            await Dialogs.Info(Loc.T("server_eulaTitle"), Loc.T("server_eulaNeeded"));
            return;
        }
        var sink = new LogSink(this);
        try
        {
            if (!Config.Installed)
            {
                State = ServerState.Installing;
                AppendLog(Loc.T("server_installing", ServerCores.Display(Config)), true);
                await Task.Run(() => ServerInstaller.InstallAsync(Server, sink, CancellationToken.None));
            }
            State = ServerState.Starting;
            var flagged = await Task.Run(() => Core.Security.ModGuard.ScanFolders([Path.Combine(Server.GameDir, "mods"), Path.Combine(Server.GameDir, "plugins")], sink));
            if (flagged.Count > 0 && !await Dialogs.ModThreats(flagged, "server-" + Config.Name))
            {
                State = ServerState.Stopped;
                AppendLog(Loc.T("scan_serverBlocked"), true);
                _content?.ReloadInstalled();
                return;
            }
            var java = await Task.Run(() => ServerInstaller.EnsureJavaAsync(Server, sink, CancellationToken.None));
            await ServerInstaller.EnsureLog4jPatchAsync(Server, CancellationToken.None);
            ServerInstaller.WriteProperties(Server);
            AppendLog(Loc.T("server_starting", Config.Port), true);
            var process = ServerProcess.Start(Server, java);
            _process = process;
            process.Output += line =>
            {
                AppendLog(line);
                OnProcessLine(line);
            };
            process.Ready += () => Dispatcher.UIThread.Post(() =>
            {
                State = ServerState.Running;
                AppendLog(Loc.T("server_ready", Config.Port), true);
                OnServerReady();
                _main.Social.OnServerChanged(this);
            });
            process.Exited += code => Dispatcher.UIThread.Post(() =>
            {
                _process = null;
                State = ServerState.Stopped;
                OnServerExited();
                AppendLog(Loc.T("server_exited", code), true);
                _main.Social.OnServerChanged(this);
            });
        }
        catch (Exception e)
        {
            State = ServerState.Stopped;
            AppendLog(e.Message, true);
            await Dialogs.Error(Loc.T("server_errorTitle"), e.Message);
        }
    }

    [RelayCommand]
    private async Task Stop()
    {
        if (_process == null) return;
        State = ServerState.Stopping;
        await _process.StopAsync();
    }

    [RelayCommand]
    private async Task Restart()
    {
        await Stop();
        while (State != ServerState.Stopped) await Task.Delay(300);
        await Start();
    }

    [RelayCommand]
    private void SendCommand()
    {
        var c = Command.Trim();
        if (c.Length == 0 || _process == null) return;
        AppendLog("> " + c, true);
        _process.SendCommand(c);
        Command = "";
    }

    [RelayCommand] private void OpenFolder() => Dialogs.OpenPath(Server.GameDir);
    [RelayCommand] private void OpenEula() => Dialogs.OpenUrl("https://www.minecraft.net/eula");

    [RelayCommand]
    private async Task Play()
    {
        var source = _main.Instances.FirstOrDefault(i => string.Equals(i.Instance.Dir, Config.SourceInstance, StringComparison.OrdinalIgnoreCase))
            ?? _main.Instances.FirstOrDefault(i => i.Config.MinecraftVersion == Config.MinecraftVersion && (Config.IsModServer ? i.Config.Loader == Config.Loader : i.Config.Loader == LoaderType.Vanilla))
            ?? _main.Instances.FirstOrDefault(i => i.Config.MinecraftVersion == Config.MinecraftVersion && !Config.IsModServer);
        if (source == null)
        {
            await Dialogs.Info(Loc.T("server_errorTitle"), Loc.T("server_noSource"));
            return;
        }
        await _main.LaunchAsync(source, "127.0.0.1:" + Config.Port);
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (State != ServerState.Stopped)
        {
            await Dialogs.Info(Loc.T("common_error"), Loc.T("server_stopFirst"));
            return;
        }
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("server_deleteText", Name))) return;
        try
        {
            if (OperatingSystem.IsWindows())
                Core.RecycleBin.Send(Server.Dir);
            else
                Directory.Delete(Server.Dir, true);
            _main.Servers.Remove(this);
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
    }

    public async Task StopIfRunningAsync()
    {
        if (_process != null) await _process.StopAsync();
    }

    sealed class LogSink(ServerViewModel vm) : IProgressSink
    {
        public void Status(string text) => vm.AppendLog(text, true);
        public void Progress(double fraction) { }
        public void Log(string line) => vm.AppendLog(line);
    }
}

public partial class ServersWindowViewModel : ViewModelBase
{
    public ServersWindowViewModel(MainWindowViewModel main)
    {
        Main = main;
    }

    public MainWindowViewModel Main { get; }
    public ObservableCollection<ServerViewModel> Servers => Main.Servers;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen), nameof(IsListOpen))]
    private ServerViewModel? _opened;

    public bool IsPanelOpen => Opened != null;
    public bool IsListOpen => Opened == null;

    partial void OnOpenedChanged(ServerViewModel? oldValue, ServerViewModel? newValue)
    {
        oldValue?.ClosePanel();
        newValue?.OpenPanel();
    }

    [RelayCommand] private void Open(ServerViewModel server) => Opened = server;

    [RelayCommand]
    private async Task Back()
    {
        if (Opened is { IsFiles: true } s && !await s.Files.ConfirmLeaveEditor()) return;
        Opened = null;
    }

    [RelayCommand] private Task Add() => Main.AddServerAsync(null);

    public void Close() => Opened?.ClosePanel();
}

public partial class CreateServerViewModel : ViewModelBase
{
    CancellationTokenSource? _versionsCts;

    public CreateServerViewModel(IEnumerable<InstanceViewModel> instances, InstanceViewModel? source, IEnumerable<int> takenPorts)
    {
        Instances = instances.ToList();
        _fromInstance = source != null || Instances.Count > 0;
        _selectedInstance = source ?? Instances.FirstOrDefault();
        _name = (_selectedInstance?.Name ?? "Tealauncher") + " - " + Loc.T("server_word");
        _port = ServerStore.FreePort(takenPorts);
        _selectedCore = ServerCores.All[0];
        _ = LoadVersionsAsync();
    }

    public IReadOnlyList<InstanceViewModel> Instances { get; }
    public IReadOnlyList<ServerCore> Cores => ServerCores.All;
    public ObservableCollection<string> Versions { get; } = [];
    public ObservableCollection<Core.Loaders.LoaderVersion> LoaderVersions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew), nameof(CanCreate), nameof(SourceText))]
    private bool _fromInstance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate), nameof(SourceText))]
    private InstanceViewModel? _selectedInstance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsLoader), nameof(CoreHint))]
    private ServerCore _selectedCore;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private string? _selectedVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private Core.Loaders.LoaderVersion? _selectedLoaderVersion;

    [ObservableProperty] private bool _loadingVersions;
    [ObservableProperty] private string _versionsError = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private string _name;

    [ObservableProperty] private decimal? _port;
    [ObservableProperty] private decimal? _memory = 3072;
    [ObservableProperty] private bool _onlineMode;
    [ObservableProperty] private bool _skinsMod = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private bool _eula;

    public bool IsNew
    {
        get => !FromInstance;
        set => FromInstance = !value;
    }

    public bool NeedsLoader => SelectedCore.NeedsLoaderVersion;
    public string CoreHint => Loc.T(SelectedCore.Description);
    public string SourceText => SelectedInstance == null ? "" : Loc.T("server_from", SelectedInstance.Name, SelectedInstance.VersionText);

    public bool CanCreate => Eula && !string.IsNullOrWhiteSpace(Name) && (FromInstance
        ? SelectedInstance != null
        : SelectedVersion != null && (!NeedsLoader || SelectedLoaderVersion != null));

    partial void OnSelectedCoreChanged(ServerCore value) => _ = LoadVersionsAsync();

    partial void OnSelectedVersionChanged(string? value) => _ = LoadLoaderVersionsAsync();

    partial void OnSelectedInstanceChanged(InstanceViewModel? value)
    {
        if (value != null && FromInstance) Name = value.Name + " - " + Loc.T("server_word");
    }

    async Task LoadVersionsAsync()
    {
        _versionsCts?.Cancel();
        var cts = _versionsCts = new CancellationTokenSource();
        LoadingVersions = true;
        VersionsError = "";
        try
        {
            var keep = SelectedVersion;
            var list = await ServerCores.VersionsAsync(SelectedCore, cts.Token);
            if (cts.IsCancellationRequested) return;
            Versions.Clear();
            foreach (var v in list) Versions.Add(v);
            SelectedVersion = keep != null && Versions.Contains(keep) ? keep : Versions.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            VersionsError = e.Message;
        }
        finally
        {
            if (_versionsCts == cts) LoadingVersions = false;
        }
        await LoadLoaderVersionsAsync();
    }

    async Task LoadLoaderVersionsAsync()
    {
        LoaderVersions.Clear();
        SelectedLoaderVersion = null;
        if (!NeedsLoader || SelectedVersion == null) return;
        try
        {
            var core = SelectedCore;
            var version = SelectedVersion;
            var list = await LoaderCatalog.GetVersionsAsync(core.Loader, version, CancellationToken.None);
            if (core != SelectedCore || version != SelectedVersion) return;
            foreach (var v in list) LoaderVersions.Add(v);
            SelectedLoaderVersion = list.FirstOrDefault(v => v.Recommended) ?? list.FirstOrDefault(v => v.Stable) ?? list.FirstOrDefault();
            if (list.Count == 0) VersionsError = Loc.T("server_noLoaderFor", core.Title, version);
        }
        catch (Exception e)
        {
            VersionsError = e.Message;
        }
    }

    [RelayCommand] private void OpenEula() => Dialogs.OpenUrl("https://www.minecraft.net/eula");
}
