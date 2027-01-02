using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public sealed record LanguageOption(string Code, string Name);

public partial class SoundEventOption(string id, bool isOn) : ViewModelBase
{
    public string Id { get; } = id;
    public string Name => Loc.T("sound_event_" + Id);

    [ObservableProperty] private bool _isOn = isOn;
}

public partial class SettingsViewModel : ViewModelBase
{
    public SettingsViewModel()
    {
        var s = LauncherSettings.Current;
        Languages = Loc.Languages.Select(l => new LanguageOption(l.Code, l.Name)).ToList();
        _selectedLanguage = Languages.FirstOrDefault(l => l.Code == s.Language) ?? Languages[0];
        _minMemory = s.MinMemory;
        _maxMemory = s.MaxMemory;
        _jvmArgs = s.JvmArgs;
        _showConsoleOnLaunch = s.ShowConsoleOnLaunch;
        _closeConsoleOnExit = s.CloseConsoleOnExit;
        _discordPresence = s.DiscordPresence;
        _curseForgeApiKey = s.CurseForgeApiKey ?? "";
        _proxy = s.Proxy ?? "";
        _proxyDownloads = s.ProxyDownloads;
        _proxySocial = s.ProxySocial;
        _proxyGame = s.ProxyGame;
        _overlayWindows = s.OverlayWindows;
        _notificationSound = s.NotificationSound;
        _soundVolume = s.SoundVolume;
        _soundPath = Sounds.Custom;
        SoundEvents = new[] { "chat", "invite", "friends", "comment", "ticket", "news", "game" }.Select(id => new SoundEventOption(id, s.SoundEvents.Contains(id))).ToList();
        foreach (var option in SoundEvents) option.PropertyChanged += (_, _) => OnPropertyChanged(nameof(SoundEvents));
        _backupWorlds = s.BackupWorlds;
        _closeToTray = s.CloseToTray;
        _autostart = OperatingSystem.IsWindows() && Core.Install.Autostart.IsEnabled;
    }

    public IReadOnlyList<LanguageOption> Languages { get; }
    public string DataPath => AppPaths.Root;
    public long TotalRamMb => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024;
    public string RamHint => Loc.T("settings_ramHint", TotalRamMb);

    [ObservableProperty] private LanguageOption _selectedLanguage;
    [ObservableProperty] private decimal? _minMemory;
    [ObservableProperty] private decimal? _maxMemory;
    [ObservableProperty] private string _jvmArgs;
    [ObservableProperty] private bool _showConsoleOnLaunch;
    [ObservableProperty] private bool _closeConsoleOnExit;
    [ObservableProperty] private bool _discordPresence;
    [ObservableProperty] private string _curseForgeApiKey;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProxyInvalid))]
    private string _proxy;
    [ObservableProperty] private bool _proxyDownloads;
    [ObservableProperty] private bool _proxySocial;
    [ObservableProperty] private bool _proxyGame;
    [ObservableProperty] private bool _overlayWindows;
    [ObservableProperty] private bool _notificationSound;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VolumeText))] private double _soundVolume;
    [ObservableProperty] private bool _closeToTray;
    [ObservableProperty] private bool _autostart;
    [ObservableProperty] private bool _backupWorlds;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SoundName), nameof(HasOwnSound))] private string? _soundPath;
    [ObservableProperty] private string _soundError = "";

    public IReadOnlyList<SoundEventOption> SoundEvents { get; }
    public bool HasOwnSound => SoundPath != null;
    public string SoundName => SoundPath == null ? Loc.T("sound_standard") : SoundPath == Sounds.Custom ? Loc.T("sound_own") : Path.GetFileName(SoundPath);

    public string VolumeText => $"{SoundVolume:0}%";

    public bool HasTray => OperatingSystem.IsWindows();

    public bool ProxyInvalid => !AppProxy.IsValid(Proxy);

    public void Apply()
    {
        var s = LauncherSettings.Current;
        s.Language = SelectedLanguage.Code;
        s.MinMemory = (int)(MinMemory ?? 512);
        s.MaxMemory = (int)Math.Max(MaxMemory ?? 4096, s.MinMemory);
        s.JvmArgs = JvmArgs.Trim();
        s.ShowConsoleOnLaunch = ShowConsoleOnLaunch;
        s.CloseConsoleOnExit = CloseConsoleOnExit;
        s.DiscordPresence = DiscordPresence;
        s.CurseForgeApiKey = string.IsNullOrWhiteSpace(CurseForgeApiKey) ? null : CurseForgeApiKey.Trim();
        if (!ProxyInvalid) s.Proxy = string.IsNullOrWhiteSpace(Proxy) ? null : Proxy.Trim();
        s.ProxyDownloads = ProxyDownloads;
        s.ProxySocial = ProxySocial;
        s.ProxyGame = ProxyGame;
        s.OverlayWindows = OverlayWindows;
        s.NotificationSound = NotificationSound;
        s.SoundVolume = (int)SoundVolume;
        s.SoundEvents = SoundEvents.Where(o => o.IsOn).Select(o => o.Id).ToList();
        if (SoundPath == null) s.SoundFile = null;
        else if (SoundPath != Sounds.Custom) s.SoundFile = Sounds.Import(SoundPath) ?? s.SoundFile;
        s.BackupWorlds = BackupWorlds;
        s.CloseToTray = CloseToTray;
        LauncherSettings.Save();
        if (OperatingSystem.IsWindows() && Autostart != Core.Install.Autostart.IsEnabled)
        {
            if (Autostart) Core.Install.Autostart.Enable();
            else Core.Install.Autostart.Disable();
        }
        App.RefreshTray();
        if (Loc.Instance.Language != s.Language) Loc.Instance.SetLanguage(s.Language);
        if (App.MainWindow?.DataContext is MainWindowViewModel main) main.Presence.Refresh();
    }

    public void PickSound(string path)
    {
        SoundError = Sounds.CanPlay(path) ? "" : Loc.T("sound_badFile");
        if (SoundError.Length > 0) return;
        SoundPath = path;
        TestSound();
    }

    [RelayCommand] private void TestSound() => Sounds.Play(false, (int)SoundVolume, SoundPath);

    [RelayCommand]
    private void ResetSound()
    {
        SoundPath = null;
        SoundError = "";
    }

    [RelayCommand] private void OpenDataFolder() => Dialogs.OpenPath(AppPaths.Root);
    [RelayCommand] private void OpenCurseForgeConsole() => Dialogs.OpenUrl("https://console.curseforge.com/");
}
