using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Social;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class CommentViewModel(PostViewModel post, JsonObject data) : ViewModelBase
{
    public long Id { get; } = data.Long("id");
    public string User { get; } = data.Str("user") ?? "";
    public string Text { get; } = data.Str("text") ?? "";
    public string When { get; } = TimeText.Moment(data.Long("created"));
    public bool CanDelete { get; } = data.Bool("canDelete") == true;

    [ObservableProperty] private bool _canReport = data.Bool("own") != true;

    [RelayCommand] private Task Delete() => post.DeleteCommentAsync(this);

    [RelayCommand]
    private async Task Report()
    {
        if (await post.Feed.ReportAsync(SocialApi.CommentPath(Id))) CanReport = false;
    }
}

public partial class PostViewModel : ViewModelBase
{
    const double PictureWidth = 760;
    const double PictureHeight = 460;

    public PostViewModel(FeedViewModel feed, JsonObject data)
    {
        Feed = feed;
        Id = data.Long("id");
        User = data.Str("user") ?? "";
        Text = data.Str("text") ?? "";
        When = TimeText.Moment(data.Long("created"));
        CanDelete = data.Bool("canDelete") == true;
        _relation = data.Str("relation") ?? "none";
        _canReport = _relation != "self";
        _likes = data.Long("likes");
        _liked = data.Bool("liked") == true;
        _commentCount = data.Long("comments");
        if (data["image"] is JsonObject image) Picture = new SharedPictureViewModel(feed.Social, image, PictureWidth, PictureHeight);
        if (data["pack"] is JsonObject pack) Pack = new SharedPackViewModel(feed.Social, pack, User);
    }

    public FeedViewModel Feed { get; }
    public long Id { get; }
    public string User { get; }
    public string Text { get; }
    public string When { get; }
    public bool CanDelete { get; }
    public SharedPictureViewModel? Picture { get; }
    public SharedPackViewModel? Pack { get; }
    public ObservableCollection<CommentViewModel> Comments { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAdd), nameof(IsFriend))] private string _relation;
    [ObservableProperty] private bool _canReport;
    [ObservableProperty] private long _likes;
    [ObservableProperty] private bool _liked;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CommentsText))] private long _commentCount;
    [ObservableProperty] private bool _showComments;
    [ObservableProperty] private string _newComment = "";
    [ObservableProperty] private string _note = "";

    public bool HasText => Text.Length > 0;
    public bool IsFriend => Relation == "friend";
    public bool CanAdd => Relation is "none" or "incoming";
    public string CommentsText => CommentCount > 0 ? Loc.T("feed_commentsCount", CommentCount) : Loc.T("feed_comments");

    async Task TryAsync(Func<string, Task> action)
    {
        if (Feed.Social.Token is not { } token) return;
        Note = "";
        try
        {
            await action(token);
        }
        catch (SocialException e)
        {
            Note = e.Message;
        }
    }

    [RelayCommand]
    private Task Like() => TryAsync(async token =>
    {
        var result = await SocialApi.LikeAsync(token, Id, !Liked);
        Likes = result.Long("likes");
        Liked = result.Bool("liked") == true;
    });

    [RelayCommand]
    private Task ToggleComments()
    {
        ShowComments = !ShowComments;
        return ShowComments ? LoadCommentsAsync() : Task.CompletedTask;
    }

    Task LoadCommentsAsync() => TryAsync(async token =>
    {
        var data = await SocialApi.CommentsAsync(token, Id);
        Comments.Clear();
        foreach (var comment in (data.Arr("comments") ?? []).OfType<JsonObject>()) Comments.Add(new CommentViewModel(this, comment));
        CommentCount = Math.Max(Comments.Count, CommentCount);
    });

    [RelayCommand]
    private Task Comment()
    {
        var text = NewComment.Trim();
        return text.Length == 0 ? Task.CompletedTask : TryAsync(async token =>
        {
            Comments.Add(new CommentViewModel(this, await SocialApi.CommentAsync(token, Id, text)));
            NewComment = "";
            CommentCount++;
        });
    }

    public Task DeleteCommentAsync(CommentViewModel comment) => TryAsync(async token =>
    {
        await SocialApi.DeleteAsync(token, SocialApi.CommentPath(comment.Id));
        if (Comments.Remove(comment)) CommentCount--;
    });

    [RelayCommand]
    private async Task Add() => Note = await Feed.AddFriendAsync(User);

    [RelayCommand]
    private void OpenAuthor() => Feed.OpenPlayer(User);

    [RelayCommand]
    private async Task Report()
    {
        if (await Feed.ReportAsync(SocialApi.PostPath(Id))) CanReport = false;
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (!await Dialogs.Confirm(Loc.T("feed_deleteTitle"), Loc.T("feed_deleteText"))) return;
        await TryAsync(async token =>
        {
            await SocialApi.DeleteAsync(token, SocialApi.PostPath(Id));
            Feed.Remove(this);
        });
    }
}

public partial class FeedViewModel : ViewModelBase
{
    static readonly string[] Reasons = ["feed_reasonSpam", "feed_reasonInsult", "feed_reasonPicture", "feed_reasonOther"];

    readonly CommunityViewModel _community;
    int _loadId;

    public FeedViewModel(MainWindowViewModel main, CommunityViewModel community)
    {
        _community = community;
        Attachments = new AttachmentsViewModel(main, false);
        Posts.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public SocialViewModel Social => _community.Social;
    public AttachmentsViewModel Attachments { get; }
    public ObservableCollection<PostViewModel> Posts { get; } = [];

    [ObservableProperty] private string _text = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty))] private bool _loading;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty))] private bool _failed;
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(EveryoneOnly), nameof(EmptyText))] private bool _friendsOnly;

    public bool EveryoneOnly => !FriendsOnly;
    public bool IsEmpty => !Loading && !Failed && Posts.Count == 0;
    public string EmptyText => Loc.T(FriendsOnly ? "feed_emptyFriends" : "feed_empty");

    public void Reset()
    {
        _loadId++;
        Posts.Clear();
        HasMore = false;
        Loading = false;
        Failed = false;
        Error = "";
        Text = "";
        Attachments.Clear();
    }

    public void OpenPlayer(string name) => _community.OpenPlayer(name);

    public void Remove(PostViewModel post) => Posts.Remove(post);

    [RelayCommand]
    public Task Refresh() => LoadAsync(false);

    [RelayCommand]
    private Task LoadMore() => LoadAsync(true);

    [RelayCommand]
    private Task Show(string filter)
    {
        FriendsOnly = filter == "friends";
        Posts.Clear();
        HasMore = false;
        return LoadAsync(false);
    }

    async Task LoadAsync(bool more)
    {
        if (Social.Token is not { } token || more && (Loading || Posts.Count == 0)) return;
        var id = ++_loadId;
        Loading = true;
        Failed = false;
        Error = "";
        try
        {
            var data = await SocialApi.FeedAsync(token, more ? Posts[^1].Id : null, FriendsOnly);
            if (id != _loadId) return;
            if (!more) Posts.Clear();
            foreach (var post in (data.Arr("posts") ?? []).OfType<JsonObject>()) Posts.Add(new PostViewModel(this, post));
            HasMore = data.Bool("more") == true;
        }
        catch (SocialException e)
        {
            if (id != _loadId) return;
            Failed = true;
            Error = e.Code == "server" ? Loc.T("feed_unavailable") : e.Message;
        }
        finally
        {
            if (id == _loadId) Loading = false;
        }
    }

    [RelayCommand]
    private async Task Publish()
    {
        var text = Text.Trim();
        if (Social.Token is not { } token || Attachments.Busy || text.Length == 0 && !Attachments.HasAny) return;
        Error = "";
        Attachments.Busy = true;
        try
        {
            var body = await Attachments.BuildAsync(false);
            body["text"] = text;
            var post = await SocialApi.PublishPostAsync(token, body);
            if (Social.Token != token) return;
            Posts.Insert(0, new PostViewModel(this, post));
            if (Text.Trim() == text) Text = "";
            Attachments.Clear();
        }
        catch (SocialException e)
        {
            Error = e.Code == "server" ? Loc.T("feed_unavailable") : e.Message;
        }
        finally
        {
            Attachments.Busy = false;
        }
    }

    public async Task<string> AddFriendAsync(string name)
    {
        var message = await Social.RequestFriendAsync(name);
        if (Social.Token is not { } token) return message;
        try
        {
            var relation = (await SocialApi.ProfileAsync(token, name)).Str("relation") ?? "none";
            foreach (var post in Posts.Where(p => p.User == name)) post.Relation = relation;
        }
        catch (SocialException)
        {
        }
        return message;
    }

    public async Task<bool> ReportAsync(string path)
    {
        if (Social.Token is not { } token) return false;
        var choice = await Dialogs.Choice(Loc.T("feed_report"), Loc.T("feed_reportText"), Reasons.Select(r => Loc.T(r)).ToArray());
        if (choice < 0 || choice >= Reasons.Length) return false;
        var reason = choice == Reasons.Length - 1 ? await Dialogs.Prompt(Loc.T("feed_report"), Loc.T("feed_reportReason")) : Loc.T(Reasons[choice]);
        if (string.IsNullOrWhiteSpace(reason)) return false;
        try
        {
            await SocialApi.ReportAsync(token, path, reason.Trim());
        }
        catch (SocialException e)
        {
            await Dialogs.Error(Loc.T("feed_report"), e.Message);
            return false;
        }
        await Dialogs.Info(Loc.T("feed_report"), Loc.T("feed_reported"));
        return true;
    }
}
