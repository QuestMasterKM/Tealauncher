using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Loaders;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public enum InstancePage
{
    Log,
    Version,
    Mods,
    ResourcePacks,
    ShaderPacks,
    Worlds,
    Servers,
    Screenshots,
    Notes,
    Settings
}

public abstract class PageViewModel : ViewModelBase
{
    protected PageViewModel(InstancePage kind, string titleKey, string iconKey)
    {
        Kind = kind;
        TitleKey = titleKey;
        IconKind = iconKey.StartsWith("Icon") ? iconKey[4..] : iconKey;
    }

    public InstancePage Kind { get; }
    public string TitleKey { get; }
    public string Title => Loc.T(TitleKey);
    public string IconKind { get; }

    public virtual void OnShown()
    {
    }

    public virtual void OnClosed()
    {
    }
}

public partial class InstanceWindowViewModel : ViewModelBase
{
    public InstanceWindowViewModel(MainWindowViewModel main, InstanceViewModel instance, InstancePage page)
    {
        Main = main;
        Instance = instance;
        Pages =
        [
            new LogPageViewModel(instance),
            new VersionPageViewModel(main, instance),
            new FolderPageViewModel(instance, InstancePage.Mods, "page_mods", "IconPuzzle", "mods", FolderKind.Mods, Core.Content.ContentKind.Mod),
            new FolderPageViewModel(instance, InstancePage.ResourcePacks, "page_resourcepacks", "IconPalette", "resourcepacks", FolderKind.Packs, Core.Content.ContentKind.ResourcePack),
            new FolderPageViewModel(instance, InstancePage.ShaderPacks, "page_shaderpacks", "IconSun", "shaderpacks", FolderKind.Packs, Core.Content.ContentKind.ShaderPack),
            new FolderPageViewModel(instance, InstancePage.Worlds, "page_worlds", "IconGlobe", "saves", FolderKind.Worlds),
            new ServersPageViewModel(instance),
            new FolderPageViewModel(instance, InstancePage.Screenshots, "page_screenshots", "IconImage", "screenshots", FolderKind.Screenshots),
            new NotesPageViewModel(instance),
            new InstanceSettingsPageViewModel(instance)
        ];
        ShowPage(page);
    }

    public MainWindowViewModel Main { get; }
    public InstanceViewModel Instance { get; }
    public ObservableCollection<PageViewModel> Pages { get; }
    public string Title => Loc.T("instance_windowTitle", Instance.Name, AppInfo.Name);

    [ObservableProperty] private PageViewModel? _selectedPage;

    partial void OnSelectedPageChanged(PageViewModel? value) => value?.OnShown();

    public void Close()
    {
        foreach (var page in Pages) page.OnClosed();
    }

    public void ShowPage(InstancePage page) => SelectedPage = Pages.FirstOrDefault(p => p.Kind == page) ?? Pages[0];

    [RelayCommand] private Task Launch() => Main.LaunchAsync(Instance);
    [RelayCommand] private void Stop() => Main.Stop(Instance);
}

public partial class LogPageViewModel(InstanceViewModel instance) : PageViewModel(InstancePage.Log, "page_log", "IconLog")
{
    public InstanceViewModel Instance { get; } = instance;
    public ObservableCollection<LogLine> Lines => Instance.LogLines;

    [ObservableProperty] private bool _autoScroll = true;
    [ObservableProperty] private bool _wrapLines = true;
    [ObservableProperty] private string _search = "";

    [ObservableProperty] private string _note = Loc.T("console_hint");

    [RelayCommand] private void Clear() => Instance.ClearLog();

    public string AllText => string.Join(Environment.NewLine, Lines.Select(l => l.Text));
    public string ErrorText => string.Join(Environment.NewLine, Lines.Where(l => l.IsError).Select(l => l.Text));
}

public partial class NotesPageViewModel(InstanceViewModel instance) : PageViewModel(InstancePage.Notes, "page_notes", "IconNote")
{
    [ObservableProperty] private string _text = instance.Config.Notes;

    partial void OnTextChanged(string value)
    {
        instance.Config.Notes = value;
        instance.Instance.Save();
    }
}

public partial class InstanceSettingsPageViewModel : PageViewModel
{
    readonly InstanceViewModel _instance;

    public InstanceSettingsPageViewModel(InstanceViewModel instance) : base(InstancePage.Settings, "page_settings", "IconSettings")
    {
        _instance = instance;
        var c = instance.Config;
        _name = c.Name;
        _group = c.Group;
        _overrideMemory = c.MinMemory != null || c.MaxMemory != null;
        _minMemory = c.MinMemory ?? LauncherSettings.Current.MinMemory;
        _maxMemory = c.MaxMemory ?? LauncherSettings.Current.MaxMemory;
        _overrideJava = !string.IsNullOrEmpty(c.JavaPath);
        _javaPath = c.JavaPath ?? "";
        _jvmArgs = c.JvmArgs ?? "";
        _overrideResolution = c.WindowWidth != null && c.WindowHeight != null;
        _windowWidth = c.WindowWidth ?? 854;
        _windowHeight = c.WindowHeight ?? 480;
        _tealModEnabled = c.TealModEnabled;
    }

    public string VersionInfo => _instance.Config.Loader == LoaderType.Vanilla
        ? "Minecraft " + _instance.Config.MinecraftVersion
        : "Minecraft " + _instance.VersionText.Replace(" •", ",");

    public string FolderPath => _instance.Instance.Dir;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _group;
    [ObservableProperty] private bool _overrideMemory;
    [ObservableProperty] private decimal? _minMemory;
    [ObservableProperty] private decimal? _maxMemory;
    [ObservableProperty] private bool _overrideJava;
    [ObservableProperty] private string _javaPath;
    [ObservableProperty] private string _jvmArgs;
    [ObservableProperty] private bool _overrideResolution;
    [ObservableProperty] private decimal? _windowWidth;
    [ObservableProperty] private decimal? _windowHeight;
    [ObservableProperty] private string _savedText = "";
    [ObservableProperty] private bool _tealModEnabled;

    public string TealModHint => _instance.Config.Loader == LoaderType.Vanilla ? Loc.T("isettings_tealModVanilla")
        : Core.Bridge.TealMod.IsSupported(_instance.Config) ? Loc.T("isettings_tealModHint") : Loc.T("isettings_tealModUnsupported");

    [RelayCommand]
    private void Save()
    {
        var c = _instance.Config;
        if (!string.IsNullOrWhiteSpace(Name)) c.Name = Name.Trim();
        c.Group = Group.Trim();
        c.MinMemory = OverrideMemory ? (int?)(MinMemory ?? 512) : null;
        c.MaxMemory = OverrideMemory ? (int?)(MaxMemory ?? 4096) : null;
        c.JavaPath = OverrideJava && !string.IsNullOrWhiteSpace(JavaPath) ? JavaPath.Trim() : null;
        c.JvmArgs = string.IsNullOrWhiteSpace(JvmArgs) ? null : JvmArgs.Trim();
        c.WindowWidth = OverrideResolution ? (int?)(WindowWidth ?? 854) : null;
        c.WindowHeight = OverrideResolution ? (int?)(WindowHeight ?? 480) : null;
        c.TealModEnabled = TealModEnabled;
        _instance.Instance.Save();
        _instance.Refresh();
        SavedText = Loc.T("settings_saved");
    }

    [RelayCommand]
    private async Task Reinstall()
    {
        if (_instance.IsBusy) return;
        if (!await Dialogs.Confirm(Loc.T("instance_reinstallTitle"), Loc.T("instance_reinstallText"))) return;
        var id = _instance.Config.ProfileId;
        if (!string.IsNullOrEmpty(id) && id != _instance.Config.MinecraftVersion)
        {
            var dir = Path.Combine(AppPaths.Versions, id);
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
        _instance.Config.ProfileId = null;
        _instance.Instance.Save();
        SavedText = Loc.T("instance_reinstallDone");
    }

    [RelayCommand] private void OpenFolder() => Dialogs.OpenPath(_instance.Instance.Dir);
}
