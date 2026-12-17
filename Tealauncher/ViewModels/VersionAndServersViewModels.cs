using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Loaders;
using Tealauncher.Services;
using Tealauncher.Views;

namespace Tealauncher.ViewModels;

public sealed record ComponentRow(string Name, string Version);

public partial class VersionPageViewModel(MainWindowViewModel main, InstanceViewModel instance) : PageViewModel(InstancePage.Version, "page_version", "IconLayers")
{
    public ObservableCollection<ComponentRow> Components { get; } = [];

    [ObservableProperty] private string _message = "";

    public override void OnShown() => Rebuild();

    void Rebuild()
    {
        Components.Clear();
        var c = instance.Config;
        Components.Add(new ComponentRow("Minecraft", c.MinecraftVersion));
        if (c.Loader != LoaderType.Vanilla) Components.Add(new ComponentRow(LoaderNames.Display(c.Loader), c.LoaderVersion ?? "?"));
        Components.Add(new ComponentRow(Loc.T("version_profile"), c.ProfileId ?? Loc.T("version_notInstalled")));
    }

    [RelayCommand]
    private async Task ChangeVersion()
    {
        if (instance.IsBusy)
        {
            await Dialogs.Info(Loc.T("common_error"), Loc.T("error_instanceRunning"));
            return;
        }
        var owner = App.ActiveWindow;
        if (owner == null) return;
        var vm = new NewInstanceViewModel(main.GroupNames, instance.Config);
        var result = await new NewInstanceWindow { DataContext = vm }.ShowDialog<NewInstanceResult?>(owner);
        if (result == null) return;
        var c = instance.Config;
        c.MinecraftVersion = result.Config.MinecraftVersion;
        c.Loader = result.Config.Loader;
        c.LoaderVersion = result.Config.LoaderVersion;
        c.ProfileId = null;
        instance.Instance.Save();
        instance.Refresh();
        Rebuild();
        Message = Loc.T("version_changed");
    }

    [RelayCommand]
    private async Task Reinstall()
    {
        if (instance.IsBusy) return;
        if (!await Dialogs.Confirm(Loc.T("instance_reinstallTitle"), Loc.T("instance_reinstallText"))) return;
        var id = instance.Config.ProfileId;
        if (!string.IsNullOrEmpty(id) && id != instance.Config.MinecraftVersion)
        {
            try
            {
                var dir = Path.Combine(AppPaths.Versions, id);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
        instance.Config.ProfileId = null;
        instance.Instance.Save();
        Rebuild();
        Message = Loc.T("instance_reinstallDone");
    }
}

public sealed partial class ServerEntry : ViewModelBase
{
    public ServerEntry(NbtCompound tag)
    {
        Tag = tag;
        if (tag.GetString("icon") is { } icon)
        {
            try
            {
                using var ms = new MemoryStream(Convert.FromBase64String(icon));
                _icon = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(ms, 64, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
            }
            catch (Exception)
            {
            }
        }
    }

    public NbtCompound Tag { get; }
    public string Name => Tag.GetString("name") ?? "";
    public string Address => Tag.GetString("ip") ?? "";

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasIcon))] private Avalonia.Media.Imaging.Bitmap? _icon;
    [ObservableProperty] private string _motd = "";
    [ObservableProperty] private string _players = "";
    [ObservableProperty] private string _pingText = "";
    [ObservableProperty] private bool _online;
    [ObservableProperty] private bool _pinging;

    public bool HasIcon => Icon != null;

    public async Task PingAsync()
    {
        Pinging = true;
        PingText = "…";
        var result = await Core.Content.LocalContent.PingAsync(Address, CancellationToken.None);
        Pinging = false;
        Online = result != null;
        if (result == null)
        {
            Players = "";
            Motd = Loc.T("servers_offline");
            PingText = "";
            return;
        }
        Motd = result.Motd.Trim();
        Players = $"{result.Online}/{result.Max}";
        PingText = result.Ping >= 0 ? $"{result.Ping} ms" : "";
        if (result.Favicon is { } fav)
        {
            try
            {
                using var ms = new MemoryStream(fav);
                Icon = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(ms, 64, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
            }
            catch (Exception)
            {
            }
        }
    }
}

public partial class ServersPageViewModel(InstanceViewModel instance) : PageViewModel(InstancePage.Servers, "page_servers", "IconServer")
{
    NbtCompound? _root;

    public ObservableCollection<ServerEntry> Servers { get; } = [];
    public InstanceViewModel Instance => instance;
    string FilePath => Path.Combine(instance.Instance.GameDir, "servers.dat");

    [ObservableProperty] private ServerEntry? _selected;
    [ObservableProperty] private string _message = "";

    public override void OnShown()
    {
        Load();
        RefreshPing();
    }

    [RelayCommand]
    private void RefreshPing()
    {
        foreach (var s in Servers) _ = s.PingAsync();
    }

    [RelayCommand]
    private async Task Connect()
    {
        if (Selected is not { } s || instance.IsBusy) return;
        await instance.Main.LaunchAsync(instance, joinServer: s.Address);
    }

    void Load()
    {
        Servers.Clear();
        Message = "";
        _root = null;
        try
        {
            if (File.Exists(FilePath)) _root = Nbt.ReadFile(FilePath);
        }
        catch (Exception e)
        {
            Message = Loc.T("servers_readError", e.Message);
        }
        if (_root?["servers"] is NbtList list)
            foreach (var item in list.Items.OfType<NbtCompound>()) Servers.Add(new ServerEntry(item));
    }

    void Save()
    {
        _root ??= new NbtCompound();
        var list = new NbtList(10);
        list.Items.AddRange(Servers.Select(s => s.Tag));
        _root["servers"] = list;
        Directory.CreateDirectory(instance.Instance.GameDir);
        Nbt.WriteFile(FilePath, _root);
        Message = instance.IsRunning ? Loc.T("servers_runningWarning") : "";
    }

    [RelayCommand]
    private async Task Add()
    {
        var name = await Dialogs.Prompt(Loc.T("servers_addTitle"), Loc.T("servers_name"), Loc.T("servers_defaultName"));
        if (string.IsNullOrWhiteSpace(name)) return;
        var address = await Dialogs.Prompt(Loc.T("servers_addTitle"), Loc.T("servers_address"), "");
        if (string.IsNullOrWhiteSpace(address)) return;
        var tag = new NbtCompound();
        tag.SetString("name", name.Trim());
        tag.SetString("ip", address.Trim());
        tag.SetByte("hidden", 0);
        var entry = new ServerEntry(tag);
        Servers.Add(entry);
        Save();
        _ = entry.PingAsync();
    }

    [RelayCommand]
    private async Task Edit()
    {
        if (Selected is not { } s) return;
        var name = await Dialogs.Prompt(Loc.T("servers_editTitle"), Loc.T("servers_name"), s.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        var address = await Dialogs.Prompt(Loc.T("servers_editTitle"), Loc.T("servers_address"), s.Address);
        if (string.IsNullOrWhiteSpace(address)) return;
        s.Tag.SetString("name", name.Trim());
        s.Tag.SetString("ip", address.Trim());
        var index = Servers.IndexOf(s);
        var entry = new ServerEntry(s.Tag);
        Servers[index] = entry;
        Selected = entry;
        Save();
        _ = entry.PingAsync();
    }

    [RelayCommand]
    private async Task Remove()
    {
        if (Selected is not { } s) return;
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("servers_removeText", s.Name))) return;
        Servers.Remove(s);
        Save();
    }

    [RelayCommand]
    private void MoveUp()
    {
        if (Selected is not { } s) return;
        var i = Servers.IndexOf(s);
        if (i <= 0) return;
        Servers.Move(i, i - 1);
        Save();
    }

    [RelayCommand]
    private void MoveDown()
    {
        if (Selected is not { } s) return;
        var i = Servers.IndexOf(s);
        if (i < 0 || i >= Servers.Count - 1) return;
        Servers.Move(i, i + 1);
        Save();
    }
}
