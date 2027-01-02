using System.Text.Json.Nodes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Social;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class CommunityViewModel : ViewModelBase
{
    public const string Feed = "feed";
    public const string Page = "page";
    public const string Messages = "messages";
    public const string Friends = "friends";
    public const string Requests = "requests";
    public const string Settings = "settings";

    const long MaxCoverFile = 20 * 1024 * 1024;
    const int TopPacks = 4;

    readonly MainWindowViewModel _main;
    readonly DispatcherTimer _statsTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    string? _sentStats;
    string? _wanted;

    public CommunityViewModel(MainWindowViewModel main, SocialViewModel social)
    {
        _main = main;
        Social = social;
        Posts = new FeedViewModel(main, this);
        _statsTimer.Tick += (_, _) => _ = Social.ReloadStatsAsync();
    }

    public MainWindowViewModel Main => _main;
    public SocialViewModel Social { get; }
    public FeedViewModel Posts { get; }

    [ObservableProperty] private string _section = Feed;
    [ObservableProperty] private ProfileViewModel? _profile;
    [ObservableProperty] private string _profileError = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _editAbout = "";
    [ObservableProperty] private bool _hideTime;
    [ObservableProperty] private bool _hidePacks;
    [ObservableProperty] private bool _saving;
    [ObservableProperty] private string _settingsMessage = "";
    [ObservableProperty] private bool _isActive;

    public bool IsFeed => Section == Feed;
    public bool IsPage => Section == Page;
    public bool IsMessages => Section == Messages;
    public bool IsFriends => Section == Friends;
    public bool IsRequests => Section == Requests;
    public bool IsSettings => Section == Settings;
    public bool IsMyPage => IsPage && (_wanted == null || _wanted.Equals(Social.MyName, StringComparison.OrdinalIgnoreCase));
    public bool ShowSide => !IsMessages;
    public bool HasProfile => Profile != null;
    public bool HasError => ProfileError.Length > 0;
    public bool CanClear => Social.IsAdmin && Profile is { IsSelf: false } p && (p.HasAbout || p.HasCover);
    public bool ChatVisible => IsActive && IsMessages;

    partial void OnSectionChanged(string value)
    {
        RaiseSection();
        if (ChatVisible) Social.MarkSelectedRead();
    }

    partial void OnIsActiveChanged(bool value)
    {
        if (ChatVisible) Social.MarkSelectedRead();
        _statsTimer.IsEnabled = value;
        if (value) _ = Social.ReloadStatsAsync();
    }

    partial void OnProfileChanged(ProfileViewModel? value)
    {
        OnPropertyChanged(nameof(HasProfile));
        OnPropertyChanged(nameof(CanClear));
    }

    partial void OnProfileErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    void RaiseSection()
    {
        OnPropertyChanged(nameof(IsFeed));
        OnPropertyChanged(nameof(IsPage));
        OnPropertyChanged(nameof(IsMyPage));
        OnPropertyChanged(nameof(IsMessages));
        OnPropertyChanged(nameof(IsFriends));
        OnPropertyChanged(nameof(IsRequests));
        OnPropertyChanged(nameof(IsSettings));
        OnPropertyChanged(nameof(ShowSide));
    }

    public void AccountChanged()
    {
        _sentStats = null;
        _wanted = null;
        Profile = null;
        ProfileError = "";
        SettingsMessage = "";
        Posts.Reset();
        RaiseSection();
        if (!IsActive || !Social.IsLoggedIn) return;
        if (IsFeed) _ = Posts.Refresh();
        else _ = LoadAsync(Social.MyName);
    }

    [RelayCommand]
    public void Open(string? section)
    {
        SettingsMessage = "";
        Section = section ?? Feed;
        if (Section == Page)
        {
            _wanted = null;
            RaiseSection();
        }
        if (!Social.IsLoggedIn) return;
        if (Section == Feed) _ = Posts.Refresh();
        else if (Section is Page or Settings) _ = LoadAsync(Social.MyName);
        else _ = Social.ReloadFriendsAsync();
    }

    [RelayCommand]
    public void OpenPlayer(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        _wanted = name.Trim();
        Section = Page;
        RaiseSection();
        _ = LoadAsync(_wanted);
    }

    [RelayCommand]
    private void LogIn() => _main.OpenAccountsCommand.Execute(null);

    [RelayCommand]
    private Task ChangeSkin() => _main.OpenSkins();

    [RelayCommand]
    private void Write(string? name)
    {
        if (Social.Friends.FirstOrDefault(f => f.Username.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } friend) return;
        Social.SelectedFriend = friend;
        Section = Messages;
    }

    [RelayCommand]
    private async Task Add(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        Social.Message = await Social.RequestFriendAsync(name);
        await LoadAsync(name);
    }

    [RelayCommand]
    private async Task Accept(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        await Social.AcceptAsync(name);
        await LoadAsync(name);
    }

    int _loadId;

    async Task LoadAsync(string name)
    {
        if (Social.Token is not { } token) return;
        var id = ++_loadId;
        ProfileError = "";
        if (Profile?.Username.Equals(name, StringComparison.OrdinalIgnoreCase) != true) Profile = null;
        IsLoading = true;
        try
        {
            var data = await SocialApi.ProfileAsync(token, name);
            if (id != _loadId) return;
            Show(data, token);
            if (Profile is { IsSelf: true } own)
            {
                EditAbout = own.About;
                HideTime = own.HideTime;
                HidePacks = own.HidePacks;
            }
        }
        catch (SocialException e)
        {
            if (id != _loadId) return;
            Profile = null;
            ProfileError = e.Code == "server" ? Loc.T("profile_unavailable") : e.Message;
        }
        finally
        {
            if (id == _loadId) IsLoading = false;
        }
    }

    void Show(JsonObject data, string token)
    {
        var profile = new ProfileViewModel(data);
        Profile = profile;
        _ = profile.LoadPicturesAsync(token);
    }

    async Task SaveAsync(JsonObject changes)
    {
        if (Social.Token is not { } token || Saving) return;
        Saving = true;
        SettingsMessage = "";
        try
        {
            Show(await SocialApi.SaveProfileAsync(token, changes), token);
            SettingsMessage = Loc.T("profile_saved");
        }
        catch (SocialException e)
        {
            SettingsMessage = e.Code == "server" ? Loc.T("profile_unavailable") : e.Message;
        }
        finally
        {
            Saving = false;
        }
    }

    [RelayCommand]
    private Task Save() => SaveAsync(new JsonObject { ["about"] = EditAbout.Trim(), ["hideTime"] = HideTime, ["hidePacks"] = HidePacks });

    [RelayCommand]
    private Task RemoveCover() => SaveAsync(new JsonObject { ["cover"] = null });

    [RelayCommand]
    private async Task PickCover()
    {
        var storage = (App.ActiveWindow ?? App.MainWindow)?.StorageProvider;
        if (storage == null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Loc.T("ticket_images")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }]
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await SetCoverAsync(path);
    }

    public async Task SetCoverAsync(string path)
    {
        byte[]? cover = null;
        try
        {
            if (new FileInfo(path).Length <= MaxCoverFile) cover = await Task.Run(() => ProfileImages.Cover(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        if (cover == null)
        {
            SettingsMessage = Loc.T("profile_badCover");
            return;
        }
        await SaveAsync(new JsonObject { ["cover"] = Convert.ToBase64String(cover) });
    }

    [RelayCommand]
    private async Task Clear()
    {
        if (Social.Token is not { } token || Profile is not { } profile) return;
        if (!await Dialogs.Confirm(Loc.T("profile_clear"), Loc.T("profile_clearText", profile.Username))) return;
        try
        {
            Show(await SocialApi.ClearProfileAsync(token, profile.Username), token);
        }
        catch (SocialException e)
        {
            ProfileError = e.Message;
        }
    }

    public async Task SendStatsAsync()
    {
        if (Social.Token is not { } token) return;
        var packs = _main.Instances.ToList();
        var top = packs.Where(i => i.Config.TotalPlaySeconds > 0).OrderByDescending(i => i.Config.TotalPlaySeconds).Take(TopPacks)
            .Select(i => (i.Name, i.ShortVersion, Kind: i.IconKind, Seconds: i.Config.TotalPlaySeconds, Path: i.IconImagePath)).ToList();
        var total = packs.Sum(i => i.Config.TotalPlaySeconds);
        var configs = packs.Select(i => i.Config).ToList();
        var stats = await Task.Run(() => new JsonObject
        {
            ["total"] = total,
            ["week"] = PlayLog.WeekSeconds(configs),
            ["packs"] = packs.Count,
            ["top"] = new JsonArray(top.Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name,
                ["version"] = p.ShortVersion,
                ["kind"] = p.Kind,
                ["seconds"] = p.Seconds,
                ["image"] = p.Kind == "custom" && p.Path != null && ProfileImages.Pack(p.Path) is { } png ? Convert.ToBase64String(png) : null
            }).ToArray())
        });
        var text = stats.ToJsonString();
        if (text == _sentStats) return;
        try
        {
            await SocialApi.SendStatsAsync(token, stats);
            if (Social.Token == token) _sentStats = text;
        }
        catch (SocialException)
        {
        }
    }
}
