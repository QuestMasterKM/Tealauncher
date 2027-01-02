using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Launch;
using Tealauncher.Core.Loaders;

namespace Tealauncher.ViewModels;

public sealed record LogLine(string Text, IBrush Brush, bool IsError = false);

public partial class InstanceViewModel : ViewModelBase
{
    const int MaxLogLines = 5000;
    static readonly IBrush NormalBrush = new ImmutableSolidColorBrush(Color.Parse("#D4D6DB"));
    static readonly IBrush ErrorBrush = new ImmutableSolidColorBrush(Color.Parse("#FF7B72"));
    static readonly IBrush WarnBrush = new ImmutableSolidColorBrush(Color.Parse("#E3C26B"));
    static readonly IBrush LauncherBrush = new ImmutableSolidColorBrush(Color.Parse("#4FD1C1"));

    readonly MainWindowViewModel _main;
    public MainWindowViewModel Main => _main;
    readonly ConcurrentQueue<LogLine> _pendingLog = new();
    int _flushScheduled;
    GameSession? _session;

    public InstanceViewModel(MainWindowViewModel main, Instance instance)
    {
        _main = main;
        Instance = instance;
    }

    public Instance Instance { get; }
    public InstanceConfig Config => Instance.Config;
    public ObservableCollection<LogLine> LogLines { get; } = [];
    public CancellationTokenSource? PrepareCts { get; set; }

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isMatch = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanLaunch))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanLaunch))]
    private bool _isPreparing;

    public bool IsBusy => IsRunning || IsPreparing;
    public bool CanLaunch => !IsBusy;

    public string Name => Config.Name;
    public string IconKind => Config.Icon;
    public string IconImagePath => Instance.IconPath;
    public string Group => Config.Group;
    public string? LoaderBadge => Config.Loader == LoaderType.Vanilla ? null : Config.Loader.ToString();

    public string VersionText => Config.Loader == LoaderType.Vanilla
        ? Config.MinecraftVersion
        : $"{Config.MinecraftVersion} • {LoaderNames.Display(Config.Loader)} {ShortLoaderVersion}";

    string ShortLoaderVersion
    {
        get
        {
            var v = Config.LoaderVersion ?? "";
            var prefix = Config.MinecraftVersion + "-";
            return v.StartsWith(prefix, StringComparison.Ordinal) ? v[prefix.Length..] : v;
        }
    }

    public string InfoText
    {
        get
        {
            var parts = new List<string> { "Minecraft " + Config.MinecraftVersion };
            if (Config.Loader != LoaderType.Vanilla) parts.Add($"{LoaderNames.Display(Config.Loader)} {ShortLoaderVersion}");
            if (Config.LastPlayed is { } last)
                parts.Add(Loc.T("instance_lastPlayed", last.LocalDateTime.ToString("dd.MM.yyyy HH:mm"), TimeText.Duration(Config.LastSessionSeconds)));
            parts.Add(Loc.T("instance_totalPlayed", TimeText.Duration(Config.TotalPlaySeconds)));
            return string.Join(", ", parts);
        }
    }

    public long IconStamp => File.Exists(Instance.IconPath) ? File.GetLastWriteTimeUtc(Instance.IconPath).Ticks : 0;

    public string ShortVersion => Config.Loader == LoaderType.Vanilla
        ? Config.MinecraftVersion
        : $"{Config.MinecraftVersion} {LoaderNames.Display(Config.Loader)}";

    public string ContentText => ModCount is > 0 and var count ? Loc.T("packs_mods", ShortVersion, count) : ShortVersion;

    int ModCount
    {
        get
        {
            var dir = Path.Combine(Instance.GameDir, "mods");
            return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.jar").Count() : 0;
        }
    }

    public string PlayedText
    {
        get
        {
            if (Config.LastPlayed is not { } last) return Loc.T("packs_neverPlayed");
            var days = (DateTime.Today - last.LocalDateTime.Date).Days;
            var when = days switch
            {
                <= 0 => Loc.T("packs_today"),
                1 => Loc.T("packs_yesterday"),
                _ => last.LocalDateTime.ToString("dd.MM.yyyy")
            };
            return Loc.T("packs_played", TimeText.Short(Config.TotalPlaySeconds), when);
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Group));
        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(InfoText));
        OnPropertyChanged(nameof(LoaderBadge));
        OnPropertyChanged(nameof(IconKind));
        OnPropertyChanged(nameof(IconImagePath));
        OnPropertyChanged(nameof(IconStamp));
        OnPropertyChanged(nameof(ShortVersion));
        OnPropertyChanged(nameof(ContentText));
        OnPropertyChanged(nameof(PlayedText));
    }

    [RelayCommand] private void Select() => _main.Select(this);
    [RelayCommand] private Task Launch() => _main.LaunchAsync(this);
    [RelayCommand] private void Stop() => _main.Stop(this);
    [RelayCommand] private void Edit() => _main.OpenInstanceWindow(this, InstancePage.Settings);
    [RelayCommand] private void OpenConsole() => _main.OpenInstanceWindow(this, InstancePage.Log);
    [RelayCommand] private void OpenFolder() => Services.Dialogs.OpenPath(Instance.GameDir);
    [RelayCommand] private Task Copy() => _main.CopyAsync(this);
    [RelayCommand] private Task Delete() => _main.DeleteAsync(this);
    [RelayCommand] private Task Archive() => _main.ArchiveManyAsync([this]);
    [RelayCommand] private Task ChangeGroup() => _main.ChangeGroupAsync(this);
    [RelayCommand] private Task Rename() => _main.RenameAsync(this);
    [RelayCommand] private Task Shortcut() => _main.CreateShortcutAsync(this);
    [RelayCommand] private Task Export() => _main.ExportAsync(this);
    [RelayCommand] private Task ChangeIcon() => _main.ChangeIconAsync(this);
    [RelayCommand] private Task CreateServer() => _main.CreateServerAsync(this);

    public void AttachSession(GameSession session)
    {
        _session = session;
        KilledByUser = false;
        IsRunning = true;
        var rejected = false;
        session.Output += (line, isError) =>
        {
            AppendLog(line, isError);
            if (rejected || !line.Contains("Incompatible mods found!", StringComparison.Ordinal)) return;
            rejected = true;
            Dispatcher.UIThread.Post(() => _ = _main.OnModsRejectedAsync(this, session));
        };
        session.Exited += code => Dispatcher.UIThread.Post(() => OnExited(session, code));
    }

    public bool KilledByUser { get; private set; }

    public void KillSession()
    {
        if (_session != null) KilledByUser = true;
        _session?.Kill();
    }

    void OnExited(GameSession session, int code)
    {
        IsRunning = false;
        _session = null;
        var seconds = (long)(DateTimeOffset.Now - session.Started).TotalSeconds;
        PlayLog.Add(_main.Instances.Select(i => i.Config).ToList(), seconds);
        Config.LastPlayed = session.Started;
        Config.LastSessionSeconds = seconds;
        Config.TotalPlaySeconds += seconds;
        Instance.Save();
        AppendLauncherLine(Loc.T("log_exited", code), code != 0);
        Refresh();
        _main.OnGameExited(this, code, session.Started);
    }

    public void AppendLauncherLine(string text, bool isError = false) =>
        Enqueue(new LogLine("[Tealauncher] " + text, isError ? ErrorBrush : LauncherBrush, isError));

    public void AppendLog(string text, bool isError = false)
    {
        IBrush brush = NormalBrush;
        if (text.Contains("/ERROR]") || text.Contains("/FATAL]") || text.Contains("Exception") || text.TrimStart().StartsWith("at ") || text.StartsWith("Caused by") || text.StartsWith("\t..."))
            brush = ErrorBrush;
        else if (text.Contains("/WARN]"))
            brush = WarnBrush;
        else if (isError)
            brush = WarnBrush;
        Enqueue(new LogLine(text, brush, brush == ErrorBrush));
    }

    void Enqueue(LogLine line)
    {
        _pendingLog.Enqueue(line);
        if (Interlocked.Exchange(ref _flushScheduled, 1) == 0)
            Dispatcher.UIThread.Post(FlushLog, DispatcherPriority.Background);
    }

    void FlushLog()
    {
        Interlocked.Exchange(ref _flushScheduled, 0);
        while (_pendingLog.TryDequeue(out var line)) LogLines.Add(line);
        while (LogLines.Count > MaxLogLines) LogLines.RemoveAt(0);
    }

    public string LogText()
    {
        FlushLog();
        return string.Join("\n", LogLines.Select(l => l.Text));
    }

    public void ClearLog() => LogLines.Clear();
}
