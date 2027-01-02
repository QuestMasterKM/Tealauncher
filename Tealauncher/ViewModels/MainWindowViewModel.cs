using Avalonia.Platform.Storage;
using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Accounts;
using Tealauncher.Core.Content;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Launch;
using Tealauncher.Services;
using Tealauncher.Views;

namespace Tealauncher.ViewModels;

public partial class InstanceGroupViewModel : ViewModelBase
{
    public InstanceGroupViewModel(string key, IEnumerable<InstanceViewModel> items, bool expanded)
    {
        Key = key;
        Items = new ObservableCollection<InstanceViewModel>(items);
        _isExpanded = expanded;
    }

    public string Key { get; }
    public string Title => string.IsNullOrEmpty(Key) ? Loc.T("main_noGroup") : Key;
    public ObservableCollection<InstanceViewModel> Items { get; }

    [ObservableProperty] private bool _isExpanded;

    partial void OnIsExpandedChanged(bool value)
    {
        var collapsed = LauncherSettings.Current.CollapsedGroups;
        collapsed.Remove(Key);
        if (!value) collapsed.Add(Key);
        LauncherSettings.Save();
    }
}

public partial class MainWindowViewModel : ViewModelBase
{
    readonly List<InstanceViewModel> _instances = [];
    readonly Dictionary<InstanceViewModel, InstanceWindow> _windows = [];
    AccountData _accountData;

    public MainWindowViewModel()
    {
        foreach (var instance in InstanceStore.LoadAll())
            _instances.Add(new InstanceViewModel(this, instance));
        RebuildGroups();
        LoadArchived();
        var last = _instances.Where(i => i.Config.LastPlayed != null).OrderByDescending(i => i.Config.LastPlayed).FirstOrDefault() ?? InstanceList.FirstOrDefault();
        if (last != null) Selected = last;

        _accountData = AccountStore.Load();
        foreach (var a in _accountData.Accounts) Accounts.Add(a);
        _selectedAccount = Accounts.FirstOrDefault(a => a.Id == _accountData.SelectedId) ?? Accounts.FirstOrDefault();

        foreach (var server in Core.Servers.ServerStore.LoadAll()) Servers.Add(new ServerViewModel(this, server));
        Social = new SocialViewModel(this);
        Community = new CommunityViewModel(this, Social);
        Social.Refresh();
        Presence = new DiscordPresence(this);

        Loc.Instance.LanguageChanged += () =>
        {
            foreach (var i in _instances) i.Refresh();
            RebuildGroups();
            OnPropertyChanged(nameof(AccountButtonText));
            OnPropertyChanged(nameof(TotalPlaytimeText));
            OnPropertyChanged(nameof(SelectedInfo));
            OnPropertyChanged(nameof(PlayButtonText));
        };
    }

    public ObservableCollection<InstanceViewModel> InstanceList { get; } = [];

    public string PlayButtonText => Selected?.IsBusy == true ? Loc.T("action_stop") : Loc.T("play_button");
    public bool CanPlay => Selected != null;

    partial void OnSelectedChanged(InstanceViewModel? oldValue, InstanceViewModel? newValue)
    {
        if (oldValue != null) oldValue.PropertyChanged -= OnSelectedInstanceChanged;
        if (newValue != null) newValue.PropertyChanged += OnSelectedInstanceChanged;
        ApplySelection(oldValue, newValue);
        OnPropertyChanged(nameof(PlayButtonText));
        OnPropertyChanged(nameof(CanPlay));
    }

    void OnSelectedInstanceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InstanceViewModel.IsBusy) or nameof(InstanceViewModel.IsRunning) or nameof(InstanceViewModel.IsPreparing))
            OnPropertyChanged(nameof(PlayButtonText));
        if (e.PropertyName is nameof(InstanceViewModel.InfoText) or nameof(InstanceViewModel.Name))
            OnPropertyChanged(nameof(SelectedInfo));
    }

    [RelayCommand]
    private Task PlayOrStop()
    {
        if (Selected == null) return Task.CompletedTask;
        if (Selected.IsBusy)
        {
            Stop(Selected);
            return Task.CompletedTask;
        }
        return LaunchAsync(Selected);
    }

    [RelayCommand]
    private async Task OpenAppearance()
    {
        var window = new AppearanceWindow { DataContext = new AppearanceViewModel(this) };
        await window.ShowDialog(App.MainWindow!);
    }

    [RelayCommand]
    public async Task OpenLauncherImport()
    {
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner == null) return;
        await new LauncherImportWindow { DataContext = new LauncherImportViewModel(this) }.ShowDialog(owner);
    }

    [RelayCommand] private Task IconSelected() => Selected != null ? ChangeIconAsync(Selected) : Task.CompletedTask;

    public async Task ChangeIconAsync(InstanceViewModel vm)
    {
        var owner = App.ActiveWindow;
        if (owner == null) return;
        var result = await IconPicker.ShowAsync(owner, vm.Config.Icon);
        if (result is not { } picked) return;
        try
        {
            if (picked.ImageFile != null) File.Copy(picked.ImageFile, vm.Instance.IconPath, true);
            vm.Config.Icon = picked.Kind;
            vm.Instance.Save();
            vm.Refresh();
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
    }

    public ObservableCollection<InstanceGroupViewModel> Groups { get; } = [];
    public ObservableCollection<Account> Accounts { get; } = [];
    public IReadOnlyList<InstanceViewModel> Instances => _instances;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectedInfo))]
    private InstanceViewModel? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountButtonText))]
    private Account? _selectedAccount;

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isProgressIndeterminate;
    [ObservableProperty] private bool _isBusy;

    public bool HasSelection => Selected != null;
    public string SelectedInfo => Selected?.InfoText ?? "";
    public string AccountButtonText => SelectedAccount?.Name ?? Loc.T("main_noAccount");
    public string TotalPlaytimeText => Loc.T("main_totalPlaytime", TimeText.Duration(_instances.Sum(i => i.Config.TotalPlaySeconds)));
    public string Title => $"{AppInfo.Name} {AppInfo.Version}";

    public SocialViewModel Social { get; }
    public CommunityViewModel Community { get; }

    [ObservableProperty] private bool _communityOpen;
    public DiscordPresence Presence { get; }
    public ObservableCollection<ServerViewModel> Servers { get; } = [];
    ServersWindow? _serversWindow;

    [RelayCommand]
    public void OpenServers()
    {
        if (_serversWindow != null)
        {
            _serversWindow.Activate();
            return;
        }
        _serversWindow = new ServersWindow { DataContext = new ServersWindowViewModel(this) };
        _serversWindow.Closed += (_, _) => _serversWindow = null;
        if (App.MainWindow is { } serversOwner) _serversWindow.Show(serversOwner);
        else _serversWindow.Show();
    }

    [RelayCommand] private Task ServerSelected() => Selected != null ? CreateServerAsync(Selected) : Task.CompletedTask;

    public Task CreateServerAsync(InstanceViewModel source) => AddServerAsync(source);

    public async Task AddServerAsync(InstanceViewModel? source)
    {
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner == null) return;
        var vm = new CreateServerViewModel(Instances, source, Servers.Select(s => s.Port));
        var result = await new CreateServerWindow { DataContext = vm }.ShowDialog<CreateServerViewModel?>(owner);
        if (result == null) return;
        Core.Servers.ServerInstance server;
        if (result.FromInstance && result.SelectedInstance != null)
            server = Core.Servers.ServerStore.Create(result.SelectedInstance.Instance, result.Name.Trim(), (int)(result.Port ?? 25565));
        else
            server = Core.Servers.ServerStore.CreateNew(result.Name.Trim(), result.SelectedVersion!, result.SelectedCore.Loader, result.SelectedLoaderVersion?.Id, result.SelectedCore.Platform, (int)(result.Port ?? 25565));
        server.Config.MaxMemory = (int)(result.Memory ?? 3072);
        server.Config.EulaAccepted = result.Eula;
        server.Config.OnlineMode = result.OnlineMode;
        server.Config.SkinsMod = result.SkinsMod;
        server.Save();
        var svm = new ServerViewModel(this, server);
        Servers.Add(svm);
        OpenServers();
        if (_serversWindow?.DataContext is ServersWindowViewModel w) w.Opened = svm;
        await svm.StartCommand.ExecuteAsync(null);
    }
    FriendsWindow? _friendsWindow;

    [RelayCommand]
    public void OpenFriends() => OpenCommunity(CommunityViewModel.Feed);

    [RelayCommand]
    private void ShowPacks() => CommunityOpen = false;

    public void OpenCommunity(string section)
    {
        Community.Open(section);
        if (Appearance.LayoutManager.Current.Zone("top").Any(b => b.Type == "menu"))
        {
            CommunityOpen = true;
            return;
        }
        if (_friendsWindow != null)
        {
            _friendsWindow.Activate();
            return;
        }
        _friendsWindow = new FriendsWindow { DataContext = Community };
        _friendsWindow.Closed += (_, _) => _friendsWindow = null;
        if (App.MainWindow is { } friendsOwner) _friendsWindow.Show(friendsOwner);
        else _friendsWindow.Show();
    }

    [RelayCommand]
    private Task OpenAdmin() => OpenAdminAsync();

    AdminWindow? _adminWindow;

    public async Task OpenAdminAsync(long ticketId = 0, bool reports = false)
    {
        if (_adminWindow != null)
        {
            if (ticketId > 0) _adminWindow.ShowTicket(ticketId);
            if (reports) _adminWindow.ShowReports();
            _adminWindow.Activate();
            return;
        }
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner == null || !Social.IsAdmin) return;
        var window = new AdminWindow(Social);
        _adminWindow = window;
        window.Closed += (_, _) =>
        {
            if (_adminWindow == window) _adminWindow = null;
        };
        if (ticketId > 0) window.ShowTicket(ticketId);
        if (reports) window.ShowReports();
        await window.ShowDialog(owner);
    }

    [RelayCommand]
    public async Task OpenSkins()
    {
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner == null) return;
        await new SkinsWindow { DataContext = new SkinsViewModel(this) }.ShowDialog(owner);
    }

    public InstanceViewModel AddInstance(Instance instance)
    {
        var ivm = new InstanceViewModel(this, instance);
        _instances.Add(ivm);
        RebuildGroups();
        return ivm;
    }

    partial void OnSelectedAccountChanged(Account? value)
    {
        Social?.Refresh();
        _accountData.SelectedId = value?.Id;
        AccountStore.Save(_accountData);
    }

    async Task EnsureVerifiedNameAsync(Account account, InstanceViewModel vm)
    {
        if (account.Type != AccountType.Tealauncher || account.SocialToken is not { } token) return;
        string? real = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            real = await Core.Social.SocialApi.UsernameAsync(token, cts.Token);
        }
        catch (Exception)
        {
        }
        var name = real ?? account.VerifiedName;
        if (string.IsNullOrEmpty(name)) return;
        if (account.Name == name && account.VerifiedName == name && account.Uuid == AccountStore.OfflineUuid(name)) return;
        if (account.Name != name) vm.AppendLauncherLine(Loc.T("account_nameRestored", account.Name, name), true);
        account.Name = name;
        account.VerifiedName = name;
        account.Uuid = AccountStore.OfflineUuid(name);
        SaveAccounts();
    }

    public void SaveAccounts()
    {
        _accountData.Accounts = Accounts.ToList();
        if (SelectedAccount != null && !Accounts.Contains(SelectedAccount)) SelectedAccount = Accounts.FirstOrDefault();
        if (SelectedAccount == null && Accounts.Count > 0) SelectedAccount = Accounts[0];
        _accountData.SelectedId = SelectedAccount?.Id;
        AccountStore.Save(_accountData);
        OnPropertyChanged(nameof(AccountButtonText));
        Social?.Refresh();
    }

    public IReadOnlyList<string> GroupNames =>
        _instances.Select(i => i.Config.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().OrderBy(g => g).ToList();

    public void RebuildGroups()
    {
        Groups.Clear();
        var collapsed = LauncherSettings.Current.CollapsedGroups;
        var byGroup = _instances.GroupBy(i => i.Config.Group ?? "").ToDictionary(g => g.Key, g => g.ToList());
        foreach (var folder in LauncherSettings.Current.Folders)
            if (!string.IsNullOrWhiteSpace(folder) && !byGroup.ContainsKey(folder)) byGroup[folder] = [];
        foreach (var g in byGroup.OrderBy(g => g.Key == "" ? 0 : 1).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
            Groups.Add(new InstanceGroupViewModel(g.Key, g.Value.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase), !collapsed.Contains(g.Key)) { ShowHeader = g.Key != "" || byGroup.Count > 1 });
        ApplyPackSearch();
        var ordered = _instances.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!ordered.SequenceEqual(InstanceList))
        {
            var keep = Selected;
            InstanceList.Clear();
            foreach (var i in ordered) InstanceList.Add(i);
            if (keep != null && InstanceList.Contains(keep)) Selected = keep;
        }
        OnPropertyChanged(nameof(TotalPlaytimeText));
    }

    public void Select(InstanceViewModel vm) => Selected = vm;

    [RelayCommand] private Task AddInstance() => ShowNewInstanceAsync(0);
    [RelayCommand] private Task ImportPack() => ShowNewInstanceAsync(1);

    async Task ShowNewInstanceAsync(int page)
    {
        var vm = new NewInstanceViewModel(AllGroupNames) { PageIndex = page };
        var window = new NewInstanceWindow { DataContext = vm };
        var result = await window.ShowDialog<NewInstanceResult?>(App.MainWindow!);
        if (result == null) return;
        if (result.ModpackArchive != null || result.ModpackFile != null)
        {
            await CreateFromModpackAsync(result);
            return;
        }
        Select(AddInstance(InstanceStore.Create(result.Config)));
    }

    [RelayCommand] private Task LaunchSelected() => Selected != null ? LaunchAsync(Selected) : Task.CompletedTask;
    [RelayCommand] private void StopSelected() { if (Selected != null) Stop(Selected); }
    [RelayCommand] private void EditSelected() { if (Selected != null) OpenInstanceWindow(Selected, InstancePage.Settings); }
    [RelayCommand] private void ModsSelected() { if (Selected != null) OpenInstanceWindow(Selected, InstancePage.Mods); }
    [RelayCommand] private void ConsoleSelected() { if (Selected != null) OpenInstanceWindow(Selected, InstancePage.Log); }
    [RelayCommand] private void FolderSelected() { if (Selected != null) Dialogs.OpenPath(Selected.Instance.GameDir); }
    [RelayCommand] private Task CopySelected() => Selected != null ? CopyAsync(Selected) : Task.CompletedTask;
    [RelayCommand] private Task DeleteSelected() => DeleteManyAsync(ActionTargets());
    [RelayCommand] private Task GroupSelected() => ActionTargets() is { Count: > 1 } many ? ChangeGroupManyAsync(many) : Selected != null ? ChangeGroupAsync(Selected) : Task.CompletedTask;
    [RelayCommand] private Task ExportSelected() => Selected != null ? ExportAsync(Selected) : Task.CompletedTask;
    [RelayCommand] private Task ShortcutSelected() => Selected != null ? CreateShortcutAsync(Selected) : Task.CompletedTask;
    [RelayCommand] private Task RenameSelected() => Selected != null ? RenameAsync(Selected) : Task.CompletedTask;

    [RelayCommand] private void OpenInstancesFolder() => Dialogs.OpenPath(AppPaths.Instances);
    [RelayCommand] private void OpenRootFolder() => Dialogs.OpenPath(AppPaths.Root);
    [RelayCommand] private void OpenJavaFolder() => Dialogs.OpenPath(AppPaths.Runtimes);

    [RelayCommand]
    private void ReloadInstances()
    {
        var running = _instances.Where(i => i.IsBusy).ToList();
        _instances.Clear();
        _instances.AddRange(running);
        foreach (var instance in InstanceStore.LoadAll())
        {
            if (running.Any(r => string.Equals(r.Instance.Dir, instance.Dir, StringComparison.OrdinalIgnoreCase))) continue;
            _instances.Add(new InstanceViewModel(this, instance));
        }
        Selected = null;
        RebuildGroups();
        LoadArchived();
    }

    [RelayCommand]
    private async Task OpenSettings()
    {
        var window = new SettingsWindow { DataContext = new SettingsViewModel() };
        await window.ShowDialog(App.MainWindow!);
    }

    [RelayCommand]
    private async Task OpenAccounts()
    {
        var window = new AccountsWindow { DataContext = new AccountsViewModel(this) };
        await window.ShowDialog(App.MainWindow!);
    }

    [RelayCommand]
    private Task About() => OpenHelpAsync(HelpTab.Versions, null);

    HelpWindow? _helpWindow;

    public async Task OpenHelpAsync(HelpTab tab, Action<TicketsViewModel>? setup)
    {
        if (_helpWindow != null)
        {
            _helpWindow.Show(tab, setup);
            _helpWindow.Activate();
            return;
        }
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner == null) return;
        var window = new HelpWindow(this, tab, setup);
        _helpWindow = window;
        window.Closed += (_, _) =>
        {
            if (_helpWindow == window) _helpWindow = null;
        };
        await window.ShowDialog(owner);
    }

    [RelayCommand]
    private void OpenNotifications()
    {
    }

    public async Task LaunchAsync(InstanceViewModel vm, string? joinServer = null, string? joinWorld = null, bool silent = false)
    {
        if (vm.IsBusy) return;
        if (SelectedAccount == null)
        {
            await OpenAccounts();
            if (SelectedAccount == null) return;
        }
        var account = SelectedAccount;
        if (vm.IsBusy) return;
        vm.IsPreparing = true;
        IsBusy = true;
        StatusText = Loc.T("status.preparing");
        if (LauncherSettings.Current.ShowConsoleOnLaunch && !silent) OpenInstanceWindow(vm, InstancePage.Log);

        var cts = new CancellationTokenSource();
        vm.PrepareCts = cts;
        var sink = new UiProgressSink(this, vm);
        try
        {
            await EnsureVerifiedNameAsync(account, vm);
            vm.AppendLauncherLine(Loc.T("log_launching", vm.Name, account.Name));
            var flagged = await Task.Run(() => Core.Security.ModGuard.ScanFolders([vm.Instance.Subfolder("mods")], sink));
            if (flagged.Count > 0 && !await Dialogs.ModThreats(flagged, vm.Name)) throw new OperationCanceledException();
            var bridge = await Task.Run(() => Core.Bridge.TealMod.Sync(vm.Instance)) ? new Core.Bridge.GameBridge() : null;
            if (LauncherSettings.Current.BackupWorlds)
            {
                sink.Status(Loc.T("world_backupWorking"));
                try
                {
                    await Task.Run(() => WorldBackups.CreateDue(vm.Instance.GameDir));
                }
                catch (Exception e)
                {
                    vm.AppendLauncherLine(Loc.T("world_backupFailed", e.Message), true);
                }
            }
            GameSession session;
            try
            {
                session = await Task.Run(() => GameLauncher.LaunchAsync(vm.Instance, account, sink, cts.Token, joinServer, joinWorld, bridge?.JvmArgs(LauncherSettings.Current.Language)));
            }
            catch
            {
                bridge?.Dispose();
                throw;
            }
            if (bridge != null) Social.AttachBridge(vm, bridge);
            vm.AttachSession(session);
            Presence.Track(vm, session, Social.IsJoinProxyActive(vm), joinServer != null);
            session.LanChanged += port => Dispatcher.UIThread.Post(() =>
            {
                Social.OnLanChanged(vm, port);
                Presence.OnLanChanged();
            });
            Social.OnGameStateChanged(vm);
            session.Begin();
        }
        catch (OperationCanceledException)
        {
            vm.AppendLauncherLine(Loc.T("log_cancelled"), true);
        }
        catch (Exception e)
        {
            Program.WriteCrash(e);
            vm.AppendLauncherLine(e.Message, true);
            await Dialogs.Error(Loc.T("error_launchTitle"), e.Message);
        }
        finally
        {
            vm.PrepareCts = null;
            vm.IsPreparing = false;
            IsBusy = _instances.Any(i => i.IsPreparing);
            sink.Done();
            vm.Refresh();
            OnPropertyChanged(nameof(SelectedInfo));
        }
    }

    public void LaunchByFolder(string folder) => _ = LaunchByFolderAsync(folder, false);

    public InstanceViewModel? FindByFolder(string folder) =>
        _instances.FirstOrDefault(i => string.Equals(i.Instance.FolderName, folder, StringComparison.OrdinalIgnoreCase));

    public async Task<bool> LaunchByFolderAsync(string folder, bool silent)
    {
        var vm = FindByFolder(folder);
        if (vm == null) return false;
        Select(vm);
        await LaunchAsync(vm, silent: silent);
        return vm.IsRunning;
    }

    public async Task CreateShortcutAsync(InstanceViewModel vm)
    {
        try
        {
            var path = Shortcuts.CreateDesktopShortcut(vm.Name, vm.Instance.FolderName);
            await Dialogs.Info(Loc.T("shortcut_title"), Loc.T("shortcut_done", path));
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
    }

    public void Stop(InstanceViewModel vm)
    {
        vm.PrepareCts?.Cancel();
        vm.KillSession();
    }

    public event Action? GameExited;

    public void OnGameExited(InstanceViewModel vm, int code, DateTimeOffset started)
    {
        Social.OnGameStateChanged(vm);
        _ = Community.SendStatsAsync();
        GameExited?.Invoke();
        OnPropertyChanged(nameof(TotalPlaytimeText));
        OnPropertyChanged(nameof(SelectedInfo));
        if (code == 0 && LauncherSettings.Current.CloseConsoleOnExit && _windows.TryGetValue(vm, out var w)) w.Close();
        if (code != 0 && !vm.KilledByUser)
        {
            if (_explained != started) _ = ReportCrashAsync(vm, code, started);
        }
    }

    DateTimeOffset? _explained;

    public async Task OnModsRejectedAsync(InstanceViewModel vm, GameSession session)
    {
        await Task.Delay(1500);
        if (!vm.IsRunning || _explained == session.Started) return;
        _explained = session.Started;
        await ReportCrashAsync(vm, 1, session.Started);
    }

    async Task ReportCrashAsync(InstanceViewModel vm, int code, DateTimeOffset started)
    {
        var log = vm.LogText();
        var reason = await Task.Run(() => CrashReport.Explain(log, vm.Instance.GameDir, started));
        if (reason != null) vm.AppendLauncherLine(reason.Text, true);
        var folder = vm.Instance.FolderName;
        Services.NotificationCenter.Instance.Push("crash", $"crash:{folder}:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}",
            Loc.T("notif_crashTitle", vm.Name), reason?.Text ?? Loc.T("notif_crashText", code), "console:" + folder, null,
            [new Services.NotificationButton(Loc.T("notif_console"), "console:" + folder), new Services.NotificationButton(Loc.T("notif_createTicket"), "crashticket:" + folder)]);
        if (reason == null || App.OnScreen == null) return;
        var options = new List<string> { Loc.T("notif_console"), Loc.T("common_close") };
        if (reason.ModFile != null) options.Insert(0, Loc.T("crash_disableMod"));
        if (reason.MissingMod != null) options.Insert(0, Loc.T("crash_getMod"));
        var choice = await Dialogs.Choice(Loc.T("notif_crashTitle", vm.Name), reason.Text, options.ToArray());
        if (choice < 0) return;
        if (options[choice] == Loc.T("notif_console")) OpenInstanceWindow(vm, InstancePage.Log);
        if (options[choice] == Loc.T("crash_getMod")) await GetMissingModAsync(vm, reason.MissingMod!);
        if (options[choice] != Loc.T("crash_disableMod") || reason.ModFile is not { } mod) return;
        try
        {
            await StopAndWaitAsync(vm);
            File.Move(mod, mod + ".disabled", true);
            vm.Refresh();
            App.OnScreen?.ShowToast(Loc.T("crash_disabled", Path.GetFileName(mod)));
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
    }

    static async Task StopAndWaitAsync(InstanceViewModel vm)
    {
        if (!vm.IsRunning) return;
        vm.KillSession();
        for (var i = 0; i < 50 && vm.IsRunning; i++) await Task.Delay(100);
    }

    async Task GetMissingModAsync(InstanceViewModel vm, string id)
    {
        try
        {
            await StopAndWaitAsync(vm);
            var (project, plan) = await Task.Run(async () =>
            {
                var source = ModrinthSource.Instance;
                if (await source.GetProjectAsync(id, CancellationToken.None) is not { } found) return (null, new List<PlannedInstall>());
                var file = (await source.GetFilesAsync(found.Id, ContentKind.Mod, vm.Config.MinecraftVersion, vm.Config.Loader, CancellationToken.None)).FirstOrDefault(f => f.IsDownloadable);
                if (file == null) return (null, new List<PlannedInstall>());
                var needed = new List<PlannedInstall> { new(found, file) };
                needed.AddRange(await ContentInstaller.ResolveMissingDependenciesAsync(source, vm.Instance, ContentKind.Mod, file, CancellationToken.None));
                return ((ContentProject?)found, needed);
            });
            if (project == null)
            {
                await Dialogs.Info(Loc.T("crash_getMod"), Loc.T("crash_modNotFound", id));
                return;
            }
            var list = string.Join("\n", plan.Select(p => $"{p.Project.Title} ({p.File.FileName})"));
            if (!await Dialogs.Confirm(Loc.T("crash_getMod"), Loc.T("crash_getModText", list))) return;
            await Task.Run(async () =>
            {
                foreach (var item in plan) await ContentInstaller.InstallAsync(vm.Instance, ContentKind.Mod, item.Project, item.File, CancellationToken.None);
            });
            vm.Refresh();
            App.OnScreen?.ShowToast(Loc.T("crash_modReady", project.Title));
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
    }

    public void OpenInstanceWindow(InstanceViewModel vm, InstancePage page)
    {
        if (_windows.TryGetValue(vm, out var existing))
        {
            if (existing.DataContext is InstanceWindowViewModel evm) evm.ShowPage(page);
            existing.Activate();
            return;
        }
        var window = new InstanceWindow { DataContext = new InstanceWindowViewModel(this, vm, page) };
        window.Closed += (_, _) =>
        {
            if (window.DataContext is InstanceWindowViewModel closed) closed.Close();
            _windows.Remove(vm);
            vm.Refresh();
            RebuildGroups();
            OnPropertyChanged(nameof(SelectedInfo));
        };
        _windows[vm] = window;
        window.Show();
    }

    async Task CreateFromModpackAsync(NewInstanceResult result)
    {
        IsBusy = true;
        IsProgressIndeterminate = true;
        InstanceViewModel? ivm = null;
        try
        {
            var archive = result.ModpackArchive;
            if (result.ModpackFile is { } file)
            {
                if (!SafePaths.IsPlainFileName(file.FileName)) throw new InvalidDataException(Loc.T("security_badFileName", file.FileName));
                StatusText = Loc.T("status.modpackDownload", result.ModpackProject?.Title ?? file.FileName);
                archive = Path.Combine(AppPaths.Cache, "modpacks", file.FileName);
                await Task.Run(() => Net.DownloadFileAsync(new DownloadItem(file.Url!, archive, file.Sha1, file.Size)));
            }
            var info = ModpackInstaller.ReadInfo(archive!);
            var config = result.Config;
            config.MinecraftVersion = info.MinecraftVersion;
            config.Loader = info.Loader;
            config.LoaderVersion = info.LoaderVersion;
            var instance = InstanceStore.Create(config);
            ivm = new InstanceViewModel(this, instance) { IsPreparing = true };
            _instances.Add(ivm);
            RebuildGroups();
            Select(ivm);
            ivm.AppendLauncherLine(Loc.T("log_modpackInstalling", info.Name));
            var sink = new UiProgressSink(this, ivm);
            var blocked = await Task.Run(() => ModpackInstaller.InstallAsync(archive!, instance, sink, CancellationToken.None));
            sink.Done();
            ivm.AppendLauncherLine(Loc.T("log_modpackDone"));
            Services.NotificationCenter.Instance.Push("modpack", "modpack:" + instance.FolderName, Loc.T("notif_modpackTitle"), ivm.Name, "instance:" + instance.FolderName);
            if (blocked.Count > 0)
            {
                foreach (var b in blocked) ivm.AppendLauncherLine($"{b.Title} ({b.FileName}): {b.PageUrl}", true);
                var list = string.Join("\n", blocked.Select(b => $"• {b.Title} - {b.FileName}\n  {b.PageUrl}"));
                await Dialogs.Info(Loc.T("modpack_blockedTitle"), Loc.T("modpack_blockedText", list, Path.Combine(instance.GameDir, "mods")));
            }
        }
        catch (Exception e)
        {
            Program.WriteCrash(e);
            ivm?.AppendLauncherLine(e.Message, true);
            await Dialogs.Error(Loc.T("modpack_errorTitle"), e.Message);
        }
        finally
        {
            if (ivm != null)
            {
                ivm.IsPreparing = false;
                ivm.Refresh();
            }
            IsBusy = false;
            IsProgressIndeterminate = false;
            StatusText = "";
            Progress = 0;
        }
    }

    public async Task ExportAsync(InstanceViewModel vm)
    {
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner != null) await new ExportWindow { DataContext = new ExportViewModel(vm) }.ShowDialog(owner);
    }

    public async Task CopyAsync(InstanceViewModel vm)
    {
        var name = await Dialogs.Prompt(Loc.T("dialog_copyTitle"), Loc.T("dialog_newName"), vm.Name + " (copy)");
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            IsBusy = true;
            IsProgressIndeterminate = true;
            StatusText = Loc.T("status.copying");
            var copy = await Task.Run(() => InstanceStore.Copy(vm.Instance, name.Trim()));
            var cvm = new InstanceViewModel(this, copy);
            _instances.Add(cvm);
            RebuildGroups();
            Select(cvm);
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        finally
        {
            IsBusy = false;
            IsProgressIndeterminate = false;
            StatusText = "";
        }
    }

    public async Task DeleteAsync(InstanceViewModel vm)
    {
        if (vm.IsBusy)
        {
            await Dialogs.Info(Loc.T("common_error"), Loc.T("error_instanceRunning"));
            return;
        }
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("dialog_deleteText", vm.Name))) return;
        try
        {
            if (_windows.TryGetValue(vm, out var w)) w.Close();
            InstanceStore.Delete(vm.Instance);
            _instances.Remove(vm);
            if (Selected == vm) Selected = null;
            RebuildGroups();
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
    }

    public async Task ChangeGroupManyAsync(IReadOnlyCollection<InstanceViewModel> items)
    {
        var group = await Dialogs.Prompt(Loc.T("dialog_groupTitle"), Loc.T("dialog_groupLabel"), items.First().Config.Group);
        if (group == null) return;
        MoveToGroup(items, group.Trim());
    }

    public async Task ChangeGroupAsync(InstanceViewModel vm)
    {
        var group = await Dialogs.Prompt(Loc.T("dialog_groupTitle"), Loc.T("dialog_groupLabel"), vm.Config.Group);
        if (group == null) return;
        vm.Config.Group = group.Trim();
        vm.Instance.Save();
        vm.Refresh();
        RebuildGroups();
    }

    public async Task RenameAsync(InstanceViewModel vm)
    {
        var name = await Dialogs.Prompt(Loc.T("dialog_renameTitle"), Loc.T("dialog_newName"), vm.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        vm.Config.Name = name.Trim();
        vm.Instance.Save();
        vm.Refresh();
        RebuildGroups();
        OnPropertyChanged(nameof(SelectedInfo));
    }

    public IProgressSink CreateSink(InstanceViewModel instance) => new UiProgressSink(this, instance);

    public sealed class UiProgressSink(MainWindowViewModel main, InstanceViewModel instance, PackInstall? install = null) : IProgressSink
    {
        string? _status;
        string? _size;
        double _progress;
        int _scheduled;
        bool _done;

        public void Status(string text)
        {
            _status = text;
            Schedule();
        }

        public void Progress(double fraction)
        {
            _progress = fraction;
            Schedule();
        }

        public void Bytes(long done, long total)
        {
            _size = total == 0 ? null : FileSize.Of(done, total);
            Schedule();
        }

        public void Log(string line) => instance.AppendLog(line);

        public void Done()
        {
            _done = true;
            main.StatusText = "";
            main.Progress = 0;
            main.IsProgressIndeterminate = false;
        }

        void Schedule()
        {
            if (Interlocked.Exchange(ref _scheduled, 1) == 1) return;
            Dispatcher.UIThread.Post(async () =>
            {
                await Task.Delay(60);
                Interlocked.Exchange(ref _scheduled, 0);
                if (_done) return;
                var text = _size == null ? _status : $"{_status}, {_size}";
                if (text != null) main.StatusText = text;
                install?.Show(text ?? "", _progress);
                main.IsProgressIndeterminate = _progress < 0;
                main.Progress = Math.Max(0, _progress) * 100;
            }, DispatcherPriority.Background);
        }
    }
}
