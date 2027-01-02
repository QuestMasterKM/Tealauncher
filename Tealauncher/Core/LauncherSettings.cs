namespace Tealauncher.Core;

public sealed class LauncherSettings
{
    public string Language { get; set; } = "ru";
    public int MinMemory { get; set; } = 512;
    public int MaxMemory { get; set; } = 4096;
    public string JvmArgs { get; set; } = "";
    public bool ShowConsoleOnLaunch { get; set; } = true;
    public bool CloseConsoleOnExit { get; set; }
    public List<string> CollapsedGroups { get; set; } = [];
    public string? CurseForgeApiKey { get; set; }
    public int AcceptedTermsVersion { get; set; }
    public string ThemeId { get; set; } = "main";
    public string LayoutId { get; set; } = "main";
    public string IconStyle { get; set; } = "color";
    public bool FirstRunDone { get; set; }
    public string WorldJoinMode { get; set; } = "friends";
    public bool SkinsEnabled { get; set; } = true;
    public bool DiscordPresence { get; set; } = true;
    public string? Proxy { get; set; }
    public bool ProxyDownloads { get; set; } = true;
    public bool ProxySocial { get; set; }
    public bool ProxyGame { get; set; }
    public bool OverlayWindows { get; set; } = true;
    public bool NotificationSound { get; set; } = true;
    public int SoundVolume { get; set; } = 70;
    public string? SoundFile { get; set; }
    public List<string> SoundEvents { get; set; } = ["chat"];
    public bool BackupWorlds { get; set; }
    public string? FriendsFolder { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool TrayHintShown { get; set; }
    public long LastNewsId { get; set; }
    public WindowPlacement? MainWindowPlacement { get; set; }
    public List<string> Folders { get; set; } = [];

    public static LauncherSettings Current { get; private set; } = new();

    public static void Load()
    {
        FileGuard.Check(AppPaths.SettingsFile);
        Current = JsonUtil.Load<LauncherSettings>(AppPaths.SettingsFile) ?? new LauncherSettings();
        var plain = (!string.IsNullOrEmpty(Current.CurseForgeApiKey) && !Current.CurseForgeApiKey.StartsWith("dpapi:", StringComparison.Ordinal))
            || (!string.IsNullOrEmpty(Current.Proxy) && !Current.Proxy.StartsWith("dpapi:", StringComparison.Ordinal));
        Current.CurseForgeApiKey = Secrets.Unprotect(Current.CurseForgeApiKey);
        Current.Proxy = Secrets.Unprotect(Current.Proxy);
        if (plain) Save();
    }

    public static void Save()
    {
        var key = Current.CurseForgeApiKey;
        var proxy = Current.Proxy;
        try
        {
            Current.CurseForgeApiKey = Secrets.Protect(key);
            Current.Proxy = Secrets.Protect(proxy);
            JsonUtil.Save(AppPaths.SettingsFile, Current);
            FileGuard.Seal(AppPaths.SettingsFile);
        }
        finally
        {
            Current.CurseForgeApiKey = key;
            Current.Proxy = proxy;
        }
    }
}

public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}
