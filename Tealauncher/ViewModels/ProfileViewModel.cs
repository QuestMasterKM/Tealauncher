using System.Text.Json.Nodes;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Tealauncher.Core;
using Tealauncher.Core.Social;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class ProfilePackViewModel(JsonObject data) : ViewModelBase
{
    public string Name { get; } = data.Str("name") ?? "";
    public string Kind { get; } = data.Str("kind") ?? "dirt";
    public string? PictureFile { get; } = data.Str("picture");
    public string Text { get; } = data["seconds"] == null ? data.Str("version") ?? "" : TimeText.Short(data.Long("seconds"));
    public string Version { get; } = data.Str("version") ?? "";

    [ObservableProperty] private Bitmap? _picture;
}

public sealed record AchievementViewModel(string Title, string DateText);

public partial class ProfileViewModel : ViewModelBase
{
    const int CoverWidth = 1200;
    const int PackWidth = 256;

    readonly string? _coverFile;

    public ProfileViewModel(JsonObject data)
    {
        Username = data.Str("username") ?? "";
        About = data.Str("about") ?? "";
        Relation = data.Str("relation") ?? "none";
        Online = data.Bool("online") == true;
        HideTime = data.Bool("hideTime") == true;
        HidePacks = data.Bool("hidePacks") == true;
        _coverFile = data.Str("cover");
        ShowTime = data["total"] != null;
        ShowPacks = data["packs"] != null;
        TotalText = TimeText.Short(data.Long("total"));
        WeekText = TimeText.Short(data.Long("week"));
        var packs = data.Long("packs");
        PacksText = packs.ToString();
        PacksLabel = TimeText.Plural("profile_packs", packs);
        var friends = data.Long("friends");
        FriendsText = friends.ToString();
        FriendsLabel = TimeText.Plural("profile_friends", friends);
        Since = Loc.T("profile_since", Date(data.Long("created")));
        Top = (data.Arr("top") ?? []).OfType<JsonObject>().Select(p => new ProfilePackViewModel(p)).ToList();
        Achievements = (data.Arr("achievements") ?? []).OfType<JsonObject>()
            .Select(a => new AchievementViewModel(Loc.T("achievement_" + a.Str("id")), Loc.T("profile_got", Date(a.Long("created"))))).ToList();
        AchievementsCount = Loc.T("profile_achievementsCount", Achievements.Count, data.Long("achievementsTotal"));
        if (data["presence"] is JsonObject presence)
        {
            var state = new FriendViewModel(null, Username);
            state.Apply(presence);
            StatusText = state.StatusText;
        }
        else StatusText = Loc.T(Online ? "friends_online" : "friends_offline");
    }

    public string Username { get; }
    public string About { get; }
    public string Relation { get; }
    public bool Online { get; }
    public bool HideTime { get; }
    public bool HidePacks { get; }
    public bool ShowTime { get; }
    public bool ShowPacks { get; }
    public string TotalText { get; }
    public string WeekText { get; }
    public string PacksText { get; }
    public string PacksLabel { get; }
    public string FriendsText { get; }
    public string FriendsLabel { get; }
    public string Since { get; }
    public string StatusText { get; }
    public string AchievementsCount { get; }
    public IReadOnlyList<ProfilePackViewModel> Top { get; }
    public IReadOnlyList<AchievementViewModel> Achievements { get; }

    public bool HasAbout => About.Length > 0;
    public bool HasTop => Top.Count > 0;
    public bool HasAchievements => Achievements.Count > 0;
    public bool HasCover => _coverFile != null;
    public bool IsSelf => Relation == "self";
    public bool IsFriend => Relation == "friend";
    public bool CanAdd => Relation == "none";
    public bool IsIncoming => Relation == "incoming";
    public bool IsOutgoing => Relation == "outgoing";

    [ObservableProperty] private Bitmap? _coverPicture;

    static string Date(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("dd.MM.yyyy");

    public async Task LoadPicturesAsync(string token)
    {
        if (_coverFile != null) CoverPicture = await PictureAsync(token, _coverFile, CoverWidth);
        foreach (var pack in Top)
            if (pack.PictureFile is { } file) pack.Picture = await PictureAsync(token, file, PackWidth);
    }

    static Task<Bitmap?> PictureAsync(string token, string file, int width) =>
        SocialPictures.LoadAsync(token, "/api/profile/picture/" + file, width);
}
