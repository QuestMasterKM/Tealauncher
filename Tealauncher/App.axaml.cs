using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Tealauncher.Appearance;
using Tealauncher.Controls;
using Tealauncher.Core;
using Tealauncher.Services;
using Tealauncher.ViewModels;
using Tealauncher.Views;

namespace Tealauncher;

public partial class App : Application
{
    public static Window? MainWindow { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Program.WriteCrash(e.Exception);
            e.Handled = true;
            if (_mainShown) ShowToast(Loc.T("common_error") + ": " + e.Exception.Message);
        };
        AppPaths.EnsureCreated();
        Services.OverlayHost.Init();
        TextCaret.Register();
        LauncherSettings.Load();
        Loc.Instance.SetLanguage(LauncherSettings.Current.Language);
        ApplyAppearance();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime setupLifetime && OperatingSystem.IsWindows()
            && (Program.UninstallMode || Core.Install.Installer.IsSetupFile))
        {
            setupLifetime.MainWindow = Program.UninstallMode ? new UninstallWindow() : new InstallerWindow();
            base.OnFrameworkInitializationCompleted();
            return;
        }
        if (OperatingSystem.IsWindows())
        {
            Core.Install.Installer.RefreshRegisteredVersion();
            Core.Install.Autostart.Refresh();
        }
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel();
            _desktop = desktop;
            _vm = vm;
            if (!LauncherSettings.Current.FirstRunDone && Program.LaunchFolder == null)
            {
                var wizardVm = new FirstRunViewModel(vm);
                var wizard = new FirstRunWindow { DataContext = wizardVm };
                desktop.MainWindow = wizard;
                wizard.Finished += () =>
                {
                    ShowMain(desktop, vm);
                    wizard.Close();
                    if (wizardVm.ImportOthersAfter)
                        MainWindow!.Opened += (_, _) => vm.OpenLauncherImportCommand.Execute(null);
                };
            }
            else if (Program.LaunchFolder is { } folder && vm.FindByFolder(folder) != null)
            {
                StartSilent(desktop, vm, folder);
            }
            else if (Program.TrayMode && Terms.Accepted)
            {
                StartInTray(desktop, vm);
            }
            else
            {
                ShowMain(desktop, vm);
            }
            desktop.Exit += (_, _) => vm.Presence.Shutdown();
            SingleInstance.Listen(message => Avalonia.Threading.Dispatcher.UIThread.Post(() => OnRemoteMessage(desktop, vm, message)));
        }
        base.OnFrameworkInitializationCompleted();
    }

    static bool _mainShown;
    static bool _resident;
    static bool _exiting;
    static DateTime _updateChecked;
    static TrayIcon? _tray;
    static IClassicDesktopStyleApplicationLifetime? _desktop;
    static MainWindowViewModel? _vm;

    static bool KeepInTray => OperatingSystem.IsWindows() && LauncherSettings.Current.CloseToTray;

    public static MainWindow? OnScreen => MainWindow is MainWindow { IsVisible: true } main && main.WindowState != WindowState.Minimized ? main : null;

    static void OnRemoteMessage(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm, string message)
    {
        if (message.StartsWith("launch\n", StringComparison.Ordinal))
        {
            var folder = message[7..].Trim();
            if (MainWindow is { IsVisible: true }) vm.LaunchByFolder(folder);
            else _ = SilentLaunchAsync(desktop, vm, folder);
            return;
        }
        if (message == SingleInstance.Exit)
        {
            if (MainWindow is { IsVisible: false }) _ = ExitAsync();
            return;
        }
        RevealMain(desktop, vm);
    }

    static void StartSilent(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm, string folder)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        MainWindow = CreateMain(desktop, vm);
        ShowTray(true);
        vm.GameExited += () => ShutdownIfIdle(desktop, vm);
        _ = SilentLaunchAsync(desktop, vm, folder);
    }

    static void StartInTray(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _resident = true;
        MainWindow = CreateMain(desktop, vm);
        ShowTray(true);
        Core.Update.Updater.CleanupOld();
        _ = ConnectAsync(vm);
    }

    static async Task ConnectAsync(MainWindowViewModel vm)
    {
        await Core.Social.SocialApi.SelectServerAsync();
        NotificationCenter.Instance.Start(vm);
    }

    public static void RefreshTray() => ShowTray(KeepInTray);

    static void ShowTray(bool visible)
    {
        if (_tray == null)
        {
            if (!visible) return;
            var open = new NativeMenuItem(Loc.T("tray_open"));
            open.Click += (_, _) => Reveal();
            var exit = new NativeMenuItem(Loc.T("tray_exit"));
            exit.Click += (_, _) => _ = ExitAsync();
            _tray = new TrayIcon
            {
                Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Tealauncher/Assets/icon.ico"))),
                ToolTipText = AppInfo.Name,
                Menu = new NativeMenu { Items = { open, exit } }
            };
            _tray.Clicked += (_, _) => Reveal();
            Loc.Instance.LanguageChanged += () =>
            {
                open.Header = Loc.T("tray_open");
                exit.Header = Loc.T("tray_exit");
            };
            TrayIcon.SetIcons(Current!, [_tray]);
        }
        _tray.IsVisible = visible;
    }

    static async Task ExitAsync()
    {
        if (_exiting || _desktop == null || _vm == null) return;
        _exiting = true;
        await StopServersAsync(_vm);
        _desktop.Shutdown();
    }

    static async Task StopServersAsync(MainWindowViewModel vm)
    {
        var running = vm.Servers.Where(s => s.State != ServerState.Stopped).ToList();
        await Task.WhenAll(running.Select(s => s.StopCommand.ExecuteAsync(null)));
        for (var i = 0; i < 450 && running.Any(s => s.State != ServerState.Stopped); i++) await Task.Delay(100);
    }

    static void HideToTray(IClassicDesktopStyleApplicationLifetime desktop, Window window)
    {
        foreach (var owned in window.OwnedWindows.ToList()) owned.Close();
        if (window.OwnedWindows.Count > 0) return;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ShowTray(true);
        window.Hide();
        if (LauncherSettings.Current.TrayHintShown) return;
        LauncherSettings.Current.TrayHintShown = true;
        LauncherSettings.Save();
        NotificationCenter.Hint(Loc.T("tray_hintTitle"), Loc.T("tray_hintText"));
    }

    static async Task SilentLaunchAsync(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm, string folder)
    {
        var instance = vm.FindByFolder(folder);
        if (instance == null)
        {
            ShutdownIfIdle(desktop, vm);
            return;
        }
        if (!Terms.Accepted || vm.SelectedAccount == null)
        {
            RevealMain(desktop, vm);
            vm.Select(instance);
            return;
        }
        var splash = new LaunchSplashWindow(instance.Name) { DataContext = vm };
        splash.Show();
        try
        {
            var info = await Core.Update.Updater.CheckAsync(CancellationToken.None);
            if (info is { Mandatory: true })
            {
                splash.Close();
                RevealMain(desktop, vm);
                return;
            }
        }
        catch (Exception e)
        {
            Program.WriteCrash(e);
        }
        await vm.LaunchByFolderAsync(folder, true);
        splash.Close();
        ShutdownIfIdle(desktop, vm);
    }

    static void ShutdownIfIdle(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm)
    {
        if (_mainShown || _resident) return;
        if (vm.Instances.Any(i => i.IsBusy) || vm.Servers.Any(s => s.State != ServerState.Stopped)) return;
        desktop.Shutdown();
    }

    public static Window? Reveal()
    {
        if (_desktop != null && _vm != null) RevealMain(_desktop, _vm);
        return MainWindow;
    }

    static void RevealMain(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm)
    {
        if (MainWindow == null || _exiting) return;
        if (!MainWindow.IsVisible)
        {
            _mainShown = true;
            desktop.MainWindow = MainWindow;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
            RefreshTray();
        }
        if (MainWindow.WindowState == WindowState.Minimized) MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    static Window CreateMain(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm)
    {
        var window = new MainWindow { DataContext = vm };
        var stopping = false;
        window.Closing += async (sender, e) =>
        {
            if (KeepInTray && !stopping && e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown))
            {
                e.Cancel = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => HideToTray(desktop, window));
                return;
            }
            if (stopping || vm.Servers.All(s => s.State == ServerState.Stopped)) return;
            e.Cancel = true;
            stopping = true;
            await StopServersAsync(vm);
            ((Window)sender!).Close();
        };
        WindowPlacer.Attach(window);
        window.Opened += (_, _) =>
        {
            if (DateTime.UtcNow - _updateChecked < TimeSpan.FromHours(3)) return;
            var first = _updateChecked == default;
            _updateChecked = DateTime.UtcNow;
            if (first && FileGuard.Restored.Count > 0)
                _ = Dialogs.Info(Loc.T("guard_title"), Loc.T("guard_text", string.Join(", ", FileGuard.Restored.Distinct())));
            _ = CheckForUpdateAsync(desktop, vm);
        };
        return window;
    }

    static void ShowMain(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm)
    {
        MainWindow = CreateMain(desktop, vm);
        desktop.MainWindow = MainWindow;
        _mainShown = true;
        RefreshTray();
        if (Program.LaunchFolder is { } folder)
            MainWindow.Opened += (_, _) => vm.LaunchByFolder(folder);
        MainWindow.Show();
        Core.Update.Updater.CleanupOld();
    }

    static async Task CheckForUpdateAsync(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel vm)
    {
        if (MainWindow == null) return;
        if (!Terms.Accepted)
        {
            var terms = new TermsWindow(true);
            await terms.ShowDialog(MainWindow);
            if (!terms.Accepted)
            {
                desktop.Shutdown();
                return;
            }
        }
        Core.Update.UpdateInfo? info;
        try
        {
            await Core.Social.SocialApi.SelectServerAsync();
            info = await Core.Update.Updater.CheckAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            Program.WriteCrash(e);
            Services.NotificationCenter.Instance.Start(vm);
            return;
        }
        Services.NotificationCenter.Instance.Start(vm);
        if (info == null) return;
        if (!info.Mandatory)
            Services.NotificationCenter.Instance.Push("update", "update:" + info.Version, Loc.T("notif_updateTitle", info.Version), Loc.T("notif_updateText"), "update", popup: false);
        var window = new UpdateWindow(info, false);
        await window.ShowDialog(MainWindow);
        if (window.Installed || info.Mandatory) desktop.Shutdown();
    }

    public static void ApplyAppearance()
    {
        var s = LauncherSettings.Current;
        IconStyles.Current = s.IconStyle;
        ThemeManager.Apply(ThemeManager.Find(s.ThemeId));
        LayoutManager.Apply(LayoutManager.Find(s.LayoutId));
    }

    public static void ShowToast(string text)
    {
        if (MainWindow is Views.MainWindow main) main.ShowToast(text);
    }

    public static async Task ShowUpdateAsync()
    {
        if (MainWindow == null || Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        Core.Update.UpdateInfo? info;
        try
        {
            info = await Core.Update.Updater.CheckAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            return;
        }
        if (info == null) return;
        var window = new UpdateWindow(info, false);
        await window.ShowDialog(MainWindow);
        if (window.Installed || info.Mandatory) desktop.Shutdown();
    }

    public static Window? ActiveWindow =>
        (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows.FirstOrDefault(w => w.IsActive && w is not DesktopNotifications)
        ?? (MainWindow is { IsVisible: true } ? MainWindow : null);
}
