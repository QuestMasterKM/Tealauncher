using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Accounts;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;
using Tealauncher.Core.Social;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class FriendViewModel(SocialViewModel? social, string username) : ViewModelBase
{
    public string Username { get; } = username;

    [ObservableProperty] private bool _online;
    [ObservableProperty] private string _state = "offline";
    [ObservableProperty] private string? _instance;
    [ObservableProperty] private string? _mc;
    [ObservableProperty] private string? _loader;
    [ObservableProperty] private string? _loaderVersion;
    [ObservableProperty] private bool _worldOpen;
    [ObservableProperty] private bool _canJoin;
    [ObservableProperty] private int _unread;
    [ObservableProperty] private bool _isServer;
    [ObservableProperty] private bool _hasShare;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText))] private bool _isTyping;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText))] private bool _isWaiting;

    DispatcherTimer? _typingTimer;

    public bool HasUnread => Unread > 0;
    public bool CanInvite => Online && social is { IsHosting: true };
    public string VersionText => Mc == null ? "" : string.IsNullOrEmpty(Loader) || Loader == "vanilla" ? Mc : $"{Mc} {Loader} {LoaderVersion}";

    public string StatusText => IsWaiting ? Loc.T("friends_waiting")
        : IsTyping ? Loc.T("chat_typing")
        : !Online ? Loc.T("friends_offline")
        : WorldOpen && IsServer ? Loc.T("friends_serverOpen", Instance ?? "", VersionText)
        : WorldOpen ? Loc.T("friends_worldOpen", Instance ?? "", VersionText)
        : State == "playing" && string.IsNullOrEmpty(Instance) ? Loc.T("friends_playingHidden")
        : State == "playing" ? Loc.T("friends_playing", Instance ?? "", VersionText)
        : Loc.T("friends_online");

    public Avalonia.Media.IBrush StatusColor => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.Parse(
        !Online ? "#7A7D85" : WorldOpen ? "#4FD1C1" : State == "playing" ? "#5BD27A" : "#E3C26B"));

    partial void OnUnreadChanged(int value) => OnPropertyChanged(nameof(HasUnread));

    public void ShowTyping()
    {
        if (_typingTimer == null)
        {
            _typingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _typingTimer.Tick += (_, _) => StopTyping();
        }
        _typingTimer.Stop();
        _typingTimer.Start();
        IsTyping = true;
    }

    public void StopTyping()
    {
        _typingTimer?.Stop();
        IsTyping = false;
    }

    public void Apply(JsonObject p)
    {
        Online = p.Bool("online") == true;
        State = p.Str("state") ?? "offline";
        Instance = p.Str("instance");
        Mc = p.Str("mc");
        Loader = p.Str("loader");
        LoaderVersion = p.Str("loaderVersion");
        WorldOpen = p.Bool("worldOpen") == true;
        CanJoin = p.Bool("canJoin") == true;
        IsServer = p.Bool("isServer") == true;
        HasShare = p.Bool("hasShare") == true;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusColor));
        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(CanInvite));
    }

    public void RefreshInvite() => OnPropertyChanged(nameof(CanInvite));

    [RelayCommand] private Task Join() => social?.JoinAsync(this) ?? Task.CompletedTask;
    [RelayCommand] private Task Invite() => social?.InviteAsync(this) ?? Task.CompletedTask;
    [RelayCommand] private Task Remove() => social?.RemoveFriendAsync(this) ?? Task.CompletedTask;
}

public partial class RequestViewModel(SocialViewModel social, string username, bool incoming) : ViewModelBase
{
    public string Username { get; } = username;
    public bool Incoming { get; } = incoming;
    public bool Outgoing => !Incoming;
    public string Text => Incoming ? Loc.T("friends_requestIncoming", Username) : Loc.T("friends_requestOutgoing", Username);

    [RelayCommand] private Task Accept() => social.AcceptAsync(Username);
    [RelayCommand] private Task Decline() => social.DeclineAsync(Username);
}

public partial class SocialViewModel : ViewModelBase
{
    readonly MainWindowViewModel _main;
    readonly Dictionary<string, ObservableCollection<ChatLineViewModel>> _chats = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<InstanceViewModel, RelayJoinProxy> _joinProxies = [];
    SocialConnection? _connection;
    Account? _account;

    public SocialViewModel(MainWindowViewModel main)
    {
        _main = main;
        Attachments = new AttachmentsViewModel(main);
        _joinMode = LauncherSettings.Current.WorldJoinMode == "invite" ? "invite" : "friends";
        Friends.CollectionChanged += (_, _) => UpdateOnline();
    }

    public AttachmentsViewModel Attachments { get; }
    public ObservableCollection<FriendViewModel> Friends { get; } = [];
    public ObservableCollection<FriendViewModel> OnlineFriends { get; } = [];
    public ObservableCollection<RequestViewModel> Requests { get; } = [];
    public ObservableCollection<ChatLineViewModel> Messages { get; private set; } = [];
    public IReadOnlyList<OptionItem> JoinModes { get; } = [new("friends", Loc.T("friends_modeAll")), new("invite", Loc.T("friends_modeInvite"))];

    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isAdmin;
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private string _myName = "";
    [ObservableProperty] private FriendViewModel? _selectedFriend;
    [ObservableProperty] private string _chatText = "";
    [ObservableProperty] private string _chatError = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasReplyTo))] private ChatLineViewModel? _replyTo;
    [ObservableProperty] private string _addName = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _joinMode;
    [ObservableProperty] private InstanceViewModel? _hostingInstance;
    [ObservableProperty] private ServerViewModel? _hostingServer;
    bool _shareReady;
    [ObservableProperty] private int? _lanPort;
    [ObservableProperty] private int _totalUnread;
    [ObservableProperty] private int _unreadMessages;
    [ObservableProperty] private int _incomingRequests;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStats), nameof(StatsText))] private long _playersTotal;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatsText))] private long _playersOnline;

    public bool HasStats => PlayersTotal > 0;
    public string StatsText => Loc.T("community_playersShort", PlayersTotal, PlayersOnline);

    public bool IsJoinProxyActive(InstanceViewModel instance) => _joinProxies.ContainsKey(instance);

    public bool IsHosting => (HostingInstance != null || HostingServer != null) && LanPort != null;
    public bool HasReplyTo => ReplyTo != null;
    public bool HasSelectedFriend => SelectedFriend != null;
    public string HostingText => !IsHosting ? Loc.T("friends_notHosting")
        : HostingServer != null ? Loc.T("friends_hostingServer", HostingServer.Name) : Loc.T("friends_hosting", HostingInstance!.Name);
    public string ConnectionText => !IsLoggedIn ? Loc.T("friends_needLogin") : IsConnected ? Loc.T("friends_connected", MyName) : Loc.T("friends_connecting");
    public OptionItem SelectedJoinMode
    {
        get => JoinModes.First(m => m.Id == JoinMode);
        set => JoinMode = value.Id;
    }

    partial void OnIsLoggedInChanged(bool value) => OnPropertyChanged(nameof(ConnectionText));
    partial void OnIsConnectedChanged(bool value) => OnPropertyChanged(nameof(ConnectionText));
    partial void OnMyNameChanged(string value) => OnPropertyChanged(nameof(ConnectionText));

    partial void OnJoinModeChanged(string value)
    {
        LauncherSettings.Current.WorldJoinMode = value;
        LauncherSettings.Save();
        OnPropertyChanged(nameof(SelectedJoinMode));
        _ = PublishPresenceAsync();
    }

    partial void OnHostingInstanceChanged(InstanceViewModel? value) => HostingChanged();
    partial void OnHostingServerChanged(ServerViewModel? value) => HostingChanged();
    partial void OnLanPortChanged(int? value) => HostingChanged();

    void HostingChanged()
    {
        OnPropertyChanged(nameof(IsHosting));
        OnPropertyChanged(nameof(HostingText));
        foreach (var f in Friends) f.RefreshInvite();
    }

    partial void OnSelectedFriendChanged(FriendViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedFriend));
        ReplyTo = null;
        ChatError = "";
        Attachments.Clear();
        if (value == null)
        {
            Messages = [];
            OnPropertyChanged(nameof(Messages));
            return;
        }
        Messages = Chat(value.Username);
        OnPropertyChanged(nameof(Messages));
        value.Unread = 0;
        UpdateUnread();
        _ = LoadHistoryAsync(value.Username);
    }

    ObservableCollection<ChatLineViewModel> Chat(string user)
    {
        if (!_chats.TryGetValue(user, out var list)) _chats[user] = list = [];
        return list;
    }

    static void AddLine(ObservableCollection<ChatLineViewModel> chat, ChatLineViewModel line)
    {
        if (chat.Count == 0 || chat[^1].Time.ToLocalTime().Date != line.Time.ToLocalTime().Date)
        {
            foreach (var old in chat.Where(l => l.HasDay)) old.DayText = TimeText.Day(old.Time);
            line.DayText = TimeText.Day(line.Time);
        }
        chat.Add(line);
    }

    void UpdateUnread()
    {
        UnreadMessages = Friends.Sum(f => f.Unread);
        IncomingRequests = Requests.Count(r => r.Incoming);
        TotalUnread = UnreadMessages + IncomingRequests;
    }

    public void MarkSelectedRead()
    {
        if (SelectedFriend is not { Unread: > 0 } friend) return;
        friend.Unread = 0;
        UpdateUnread();
        _ = LoadHistoryAsync(friend.Username);
    }

    void UpdateOnline()
    {
        var online = Friends.Where(f => f.Online).ToList();
        if (OnlineFriends.SequenceEqual(online)) return;
        OnlineFriends.Clear();
        foreach (var friend in online) OnlineFriends.Add(friend);
    }

    public Account? SocialAccount =>
        _main.SelectedAccount is { Type: AccountType.Tealauncher } selected ? selected : _main.Accounts.FirstOrDefault(a => a.Type == AccountType.Tealauncher);

    async Task RefreshAdminAsync(string? token)
    {
        IsAdmin = false;
        if (token == null) return;
        try
        {
            IsAdmin = await SocialApi.IsAdminAsync(token);
        }
        catch (SocialException e) when (e.Code == "unauthorized" && token == Token)
        {
            await HandleUnauthorizedAsync();
        }
        catch (Exception)
        {
        }
    }

    public void Refresh()
    {
        var account = SocialAccount;
        if (account?.Id == _account?.Id && account?.SocialToken == _account?.SocialToken && _connection != null) return;
        _ = SwitchAsync(account);
    }

    async Task SwitchAsync(Account? account)
    {
        var old = _connection;
        _connection = null;
        _account = account;
        if (old != null) await old.DisposeAsync();
        Friends.Clear();
        Requests.Clear();
        _chats.Clear();
        SelectedFriend = null;
        IsConnected = false;
        IsLoggedIn = account?.SocialToken != null;
        MyName = account?.Name ?? "";
        UpdateUnread();
        _main.Community.AccountChanged();
        if (account?.SocialToken is not { } token) return;
        var connection = new SocialConnection(token);
        connection.MessageReceived += m => Dispatcher.UIThread.Post(() => Handle(m));
        connection.ConnectionChanged += c => Dispatcher.UIThread.Post(() =>
        {
            IsConnected = c;
            if (c)
            {
                _ = ReloadFriendsAsync();
                _ = ReloadStatsAsync();
                if (SelectedFriend is { } open && _main.Community.ChatVisible) _ = LoadHistoryAsync(open.Username);
                _ = _main.Community.SendStatsAsync();
                NotificationCenter.Instance.OnLoggedIn();
            }
        });
        _connection = connection;
        _ = RefreshAdminAsync(account?.SocialToken);
        await PublishPresenceAsync();
        connection.Start();
    }

    public string? Token => _account?.SocialToken;

    public async Task ReloadFriendsAsync()
    {
        if (Token is not { } token) return;
        try
        {
            var data = await SocialApi.FriendsAsync(token);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in data.Arr("friends") ?? [])
            {
                if (node is not JsonObject p || p.Str("username") is not { } name) continue;
                names.Add(name);
                var friend = Friend(name);
                friend.Apply(p);
                if (p["unread"] != null && (friend != SelectedFriend || !_main.Community.ChatVisible))
                {
                    var unread = (int)p.Long("unread");
                    if (unread > friend.Unread && App.OnScreen == null)
                        Notify("chat", name, Loc.T("notify_chatTitle", name), Loc.T("notify_unreadText", unread), null);
                    friend.Unread = unread;
                }
            }
            foreach (var stale in Friends.Where(f => !names.Contains(f.Username)).ToList()) Friends.Remove(stale);
            Requests.Clear();
            foreach (var n in data.Arr("incoming") ?? []) if (n?.GetValue<string>() is { } s) Requests.Add(new RequestViewModel(this, s, true));
            foreach (var n in data.Arr("outgoing") ?? []) if (n?.GetValue<string>() is { } s) Requests.Add(new RequestViewModel(this, s, false));
            SortFriends();
            UpdateUnread();
        }
        catch (SocialException e)
        {
            if (e.Code == "unauthorized") await HandleUnauthorizedAsync();
            else Message = e.Message;
        }
    }

    async Task HandleUnauthorizedAsync()
    {
        if (_account == null) return;
        _account.SocialToken = null;
        _main.SaveAccounts();
        await SwitchAsync(_account);
        Message = Loc.T("social_err_unauthorized");
    }

    async Task HandleBanAsync(JsonObject ban)
    {
        await HandleUnauthorizedAsync();
        await Dialogs.Error(Loc.T("penalty_bannedTitle"), new SocialException("banned", ban).Message);
    }

    public async Task ReloadStatsAsync()
    {
        if (Token is not { } token) return;
        try
        {
            var stats = await SocialApi.StatsAsync(token);
            if (token != Token) return;
            PlayersTotal = stats.Long("players");
            PlayersOnline = stats.Long("online");
        }
        catch (SocialException)
        {
        }
    }

    public void ShowPlayer(string username)
    {
        _main.OpenCommunity(CommunityViewModel.Page);
        _main.Community.OpenPlayer(username);
    }

    FriendViewModel Friend(string name)
    {
        var f = Friends.FirstOrDefault(x => string.Equals(x.Username, name, StringComparison.OrdinalIgnoreCase));
        if (f != null) return f;
        f = new FriendViewModel(this, name);
        Friends.Add(f);
        return f;
    }

    void SortFriends()
    {
        var sorted = Friends.OrderByDescending(f => f.WorldOpen).ThenByDescending(f => f.Online).ThenBy(f => f.Username, StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            var current = Friends.IndexOf(sorted[i]);
            if (current != i) Friends.Move(current, i);
        }
        UpdateOnline();
    }

    void Handle(JsonObject m)
    {
        switch (m.Str("type"))
        {
            case "hello":
                foreach (var node in m.Arr("friends") ?? [])
                    if (node is JsonObject p && p.Str("username") is { } n) Friend(n).Apply(p);
                SortFriends();
                break;
            case "presence":
                if (m.Str("username") is { } who)
                {
                    var f = Friend(who);
                    var wasOpen = f.WorldOpen;
                    f.Apply(m);
                    SortFriends();
                    if (!wasOpen && f.WorldOpen && f.CanJoin)
                        Notify("worldOpen", who, Loc.T("notify_worldOpenTitle", who), Loc.T("notify_worldOpenText", f.Instance ?? "", f.VersionText), () => _ = JoinAsync(f));
                }
                break;
            case "friend_request":
                if (m.Str("from") is { } from)
                {
                    if (!Requests.Any(r => r.Incoming && r.Username.Equals(from, StringComparison.OrdinalIgnoreCase)))
                        Requests.Add(new RequestViewModel(this, from, true));
                    UpdateUnread();
                    Notify("request", from, Loc.T("notify_requestTitle"), Loc.T("notify_requestText", from), () => _main.OpenCommunity(CommunityViewModel.Requests));
                }
                break;
            case "friend_accepted":
                if (m.Str("username") is { } accepted)
                {
                    foreach (var r in Requests.Where(r => r.Username.Equals(accepted, StringComparison.OrdinalIgnoreCase)).ToList()) Requests.Remove(r);
                    Friend(accepted);
                    UpdateUnread();
                    Notify("accepted", accepted, Loc.T("notify_acceptedTitle"), Loc.T("notify_acceptedText", accepted), null);
                }
                break;
            case "friend_removed":
                if (m.Str("username") is { } removed)
                {
                    var f = Friends.FirstOrDefault(x => x.Username.Equals(removed, StringComparison.OrdinalIgnoreCase));
                    if (f != null) Friends.Remove(f);
                    if (SelectedFriend == f) SelectedFriend = null;
                }
                break;
            case "chat":
                ReceiveChat(m);
                break;
            case "typing":
                Friends.FirstOrDefault(f => f.Username.Equals(m.Str("from"), StringComparison.OrdinalIgnoreCase))?.ShowTyping();
                break;
            case "read":
                if (m.Str("from") is { } reader)
                    foreach (var line in Chat(reader).Where(l => l.IsMine && l.Id <= m.Long("id"))) line.Read = true;
                break;
            case "banned":
                _ = HandleBanAsync(m);
                break;
            case "notify":
                NotificationCenter.Instance.HandleServer(m);
                break;
            case "invite":
                if (m.Str("from") is { } host)
                {
                    var f = Friend(host);
                    f.Apply(m);
                    Notify("invite", host, Loc.T("notify_inviteTitle", host), Loc.T("notify_inviteText", f.Instance ?? "", f.VersionText), () => _ = JoinAsync(f));
                }
                break;
            case "relay_incoming":
                if (m.Str("connId") is { } connId && LanPort is { } port && Token is { } token)
                    _ = Task.Run(() => RelayTunnel.AcceptAsync(token, connId, port, line => HostingInstance?.AppendLauncherLine(line, true)));
                if (m.Str("from") is { } joiner) HostingInstance?.AppendLauncherLine(Loc.T("friends_joinerConnected", joiner));
                break;
        }
    }

    void ReceiveChat(JsonObject m)
    {
        var line = new ChatLineViewModel(this, m);
        var other = line.IsMine ? m.Str("to") ?? "" : line.From;
        AddLine(Chat(other), line);
        BroadcastChat(other, line);
        if (line.IsMine) return;
        var friend = Friend(other);
        friend.StopTyping();
        if (SelectedFriend == friend && _main.Community.ChatVisible)
        {
            _ = SendToFriendAsync("read", friend);
            return;
        }
        friend.Unread++;
        UpdateUnread();
        var text = line.Preview;
        Notify("chat", line.From, Loc.T("notify_chatTitle", line.From), text.Length > 120 ? text[..120] + "…" : text, () =>
        {
            SelectedFriend = friend;
            _main.OpenCommunity(CommunityViewModel.Messages);
        });
    }

    Task SendToFriendAsync(string type, FriendViewModel friend) =>
        _connection?.SendAsync(new JsonObject { ["type"] = type, ["to"] = friend.Username }) ?? Task.CompletedTask;

    async Task LoadHistoryAsync(string username)
    {
        if (Token is not { } token) return;
        try
        {
            var data = await SocialApi.ChatHistoryAsync(token, username);
            var lines = (data.Arr("messages") ?? []).OfType<JsonObject>().Select(m => new ChatLineViewModel(this, m)).ToList();
            var last = lines.Count > 0 ? lines[^1].Id : 0;
            var chat = Chat(username);
            lines.AddRange(chat.Where(l => l.Id > last).ToList());
            chat.Clear();
            foreach (var line in lines) AddLine(chat, line);
        }
        catch (SocialException e)
        {
            if (SelectedFriend is { } open && open.Username == username && Chat(username).Count == 0) ChatError = e.Message;
        }
    }

    static readonly TimeSpan TypingPause = TimeSpan.FromSeconds(3);
    DateTime _typingSent;

    partial void OnChatTextChanged(string value)
    {
        if (SelectedFriend is not { Online: true } friend || string.IsNullOrWhiteSpace(value) || DateTime.UtcNow - _typingSent < TypingPause) return;
        _typingSent = DateTime.UtcNow;
        _ = SendToFriendAsync("typing", friend);
    }

    [RelayCommand]
    private void Reply(ChatLineViewModel line) => ReplyTo = line;

    [RelayCommand]
    private void CancelReply() => ReplyTo = null;

    [RelayCommand]
    private async Task SendChat()
    {
        var text = ChatText.Trim();
        if (SelectedFriend is not { } friend || Token is not { } token || Attachments.Busy || text.Length == 0 && !Attachments.HasAny) return;
        ChatError = "";
        if (_connection is not { IsConnected: true } connection)
        {
            ChatError = Loc.T("social_err_offline");
            return;
        }
        var replyTo = ReplyTo;
        var reply = replyTo?.Id ?? 0;
        if (!Attachments.HasAny)
        {
            ChatText = "";
            ReplyTo = null;
            _typingSent = default;
            if (await connection.SendAsync(new JsonObject { ["type"] = "chat", ["to"] = friend.Username, ["text"] = text, ["reply"] = reply })) return;
            if (SelectedFriend != friend) return;
            if (ChatText.Length == 0)
            {
                ChatText = text;
                ReplyTo = replyTo;
            }
            ChatError = Loc.T("social_err_offline");
            return;
        }
        Attachments.Busy = true;
        try
        {
            var message = await Attachments.BuildAsync(true);
            message["text"] = text;
            message["reply"] = reply;
            await SocialApi.SendMessageAsync(token, friend.Username, message);
            if (ChatText.Trim() == text) ChatText = "";
            if (SelectedFriend != friend) return;
            Attachments.Clear();
            ReplyTo = null;
        }
        catch (SocialException e)
        {
            if (SelectedFriend == friend) ChatError = e.Message;
        }
        finally
        {
            Attachments.Busy = false;
        }
    }

    [RelayCommand]
    private async Task AddFriend()
    {
        var name = AddName.Trim();
        if (name.Length == 0 || Token is null) return;
        Message = await RequestFriendAsync(name);
        AddName = "";
    }

    public async Task AcceptAsync(string name)
    {
        if (Token is not { } token) return;
        try
        {
            await SocialApi.FriendActionAsync(token, "accept", name);
            await ReloadFriendsAsync();
        }
        catch (SocialException e)
        {
            Message = e.Message;
        }
    }

    public async Task DeclineAsync(string name)
    {
        if (Token is not { } token) return;
        try
        {
            await SocialApi.FriendActionAsync(token, "decline", name);
            await ReloadFriendsAsync();
        }
        catch (SocialException e)
        {
            Message = e.Message;
        }
    }

    public async Task RemoveFriendAsync(FriendViewModel friend)
    {
        if (Token is not { } token) return;
        if (!await Dialogs.Confirm(Loc.T("friends_removeTitle"), Loc.T("friends_removeText", friend.Username))) return;
        try
        {
            await SocialApi.FriendActionAsync(token, "remove", friend.Username);
            Friends.Remove(friend);
            if (SelectedFriend == friend) SelectedFriend = null;
        }
        catch (SocialException e)
        {
            Message = e.Message;
        }
    }

    public async Task InviteAsync(FriendViewModel friend)
    {
        if (_connection == null || !IsHosting) return;
        await _connection.SendAsync(new JsonObject { ["type"] = "invite", ["to"] = friend.Username });
        Message = Loc.T("friends_invited", friend.Username);
    }

    public async Task PublishPresenceAsync()
    {
        if (_connection == null) return;
        var playing = _main.Instances.FirstOrDefault(i => i.IsRunning);
        var server = IsHosting ? HostingServer : null;
        var shown = IsHosting && server == null ? HostingInstance : playing;
        var c = shown?.Config;
        await _connection.SendAsync(new JsonObject
        {
            ["type"] = "presence",
            ["state"] = playing != null || server != null ? "playing" : "online",
            ["instance"] = server?.Name ?? shown?.Name,
            ["mc"] = server?.Config.MinecraftVersion ?? c?.MinecraftVersion,
            ["loader"] = server != null ? server.Config.Loader.ToString().ToLowerInvariant() : c == null ? null : c.Loader.ToString().ToLowerInvariant(),
            ["loaderVersion"] = server?.Config.LoaderVersion ?? c?.LoaderVersion,
            ["worldOpen"] = IsHosting,
            ["joinMode"] = JoinMode,
            ["isServer"] = server != null,
            ["hasShare"] = IsHosting && _shareReady
        });
    }

    public void OnServerChanged(ServerViewModel server)
    {
        if (server.IsRunning && server.Config.ShareWithFriends)
        {
            HostingInstance = null;
            HostingServer = server;
            LanPort = server.Port;
            if (IsLoggedIn) server.AppendLog(Loc.T("friends_serverShared"), true);
            var source = _main.Instances.FirstOrDefault(i => string.Equals(i.Instance.Dir, server.Config.SourceInstance, StringComparison.OrdinalIgnoreCase));
            _ = PublishShareAsync(source?.Instance, line => server.AppendLog(line, true));
        }
        else if (HostingServer == server)
        {
            HostingServer = null;
            LanPort = null;
            _shareReady = false;
        }
        _ = PublishPresenceAsync();
    }

    async Task PublishShareAsync(Instance? source, Action<string> log)
    {
        _shareReady = false;
        if (source == null || Token is not { } token) return;
        try
        {
            var manifest = await PrepareShareAsync(source);
            var config = await Task.Run(() => Core.Sync.ShareSync.ZipConfig(source));
            await RetryAsync(() => Core.Sync.ShareSync.PublishAsync(token, manifest, config, CancellationToken.None));
            if (!IsHosting) return;
            _shareReady = true;
            log(Loc.T("sync_published", manifest.Files.Count, manifest.Unknown.Count));
            await PublishPresenceAsync();
        }
        catch (Exception e)
        {
            log(Loc.T("sync_publishFailed", e.Message));
        }
    }

    readonly Dictionary<string, Task<Core.Sync.ShareManifest>> _shares = [];

    Task<Core.Sync.ShareManifest> PrepareShareAsync(Instance source)
    {
        if (_shares.TryGetValue(source.Dir, out var ready) && !ready.IsFaulted && !ready.IsCanceled) return ready;
        return _shares[source.Dir] = Task.Run(() => RetryAsync(() => Core.Sync.ShareSync.BuildAsync(source, CancellationToken.None)));
    }

    static async Task RetryAsync(Func<Task> run) => await RetryAsync(async () =>
    {
        await run();
        return true;
    });

    static async Task<T> RetryAsync<T>(Func<Task<T>> run)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await run();
            }
            catch (HttpRequestException) when (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt));
            }
        }
    }

    static readonly TimeSpan ShareTimeout = TimeSpan.FromSeconds(20);

    static async Task WaitForShareAsync(FriendViewModel friend)
    {
        if (friend.HasShare || friend.IsServer) return;
        friend.IsWaiting = true;
        try
        {
            var until = DateTime.UtcNow + ShareTimeout;
            while (!friend.HasShare && friend.CanJoin && DateTime.UtcNow < until) await Task.Delay(250);
        }
        finally
        {
            friend.IsWaiting = false;
        }
    }

    public void OnLanChanged(InstanceViewModel instance, int? port)
    {
        if (port != null)
        {
            HostingServer = null;
            HostingInstance = instance;
            LanPort = port;
            if (IsLoggedIn) instance.AppendLauncherLine(Loc.T("friends_lanShared", port));
            _ = PublishShareAsync(instance.Instance, line => instance.AppendLauncherLine(line));
        }
        else if (HostingInstance == instance)
        {
            LanPort = null;
            HostingInstance = null;
        }
        _ = PublishPresenceAsync();
    }

    public void OnGameStateChanged(InstanceViewModel instance)
    {
        if (!instance.IsRunning)
        {
            if (HostingInstance == instance)
            {
                LanPort = null;
                HostingInstance = null;
            }
            if (_joinProxies.Remove(instance, out var proxy)) proxy.Dispose();
            DetachBridge(instance);
            _shares.Remove(instance.Instance.Dir);
        }
        else if (IsLoggedIn)
        {
            _ = PrepareShareAsync(instance.Instance);
        }
        _ = PublishPresenceAsync();
    }

    bool _joining;

    public async Task JoinAsync(FriendViewModel friend)
    {
        if (_joining) return;
        _joining = true;
        try
        {
            await JoinFriendAsync(friend);
        }
        finally
        {
            _joining = false;
        }
    }

    async Task JoinFriendAsync(FriendViewModel friend)
    {
        if (Token is not { } token) return;
        if (!friend.CanJoin)
        {
            await Dialogs.Info(Loc.T("friends_joinTitle"), Loc.T("friends_cannotJoin", friend.Username));
            return;
        }
        await WaitForShareAsync(friend);
        if (!friend.CanJoin)
        {
            await Dialogs.Info(Loc.T("friends_joinTitle"), Loc.T("friends_cannotJoin", friend.Username));
            return;
        }
        var instance = friend.HasShare ? await SyncInstanceAsync(friend, token) : await PickInstanceAsync(friend);
        if (instance == null) return;
        if (instance.IsBusy)
        {
            await Dialogs.Info(Loc.T("friends_joinTitle"), Loc.T("error_instanceRunning"));
            return;
        }
        var proxy = new RelayJoinProxy(token, friend.Username);
        proxy.Error += e => instance.AppendLauncherLine("relay: " + e, true);
        _joinProxies[instance] = proxy;
        instance.AppendLauncherLine(Loc.T("friends_joining", friend.Username, proxy.Port));
        _main.Select(instance);
        Core.Launch.GameOptions.Prepare(instance.Instance, _main.Instances.Select(i => i.Instance), LauncherSettings.Current.Language);
        await _main.LaunchAsync(instance, "127.0.0.1:" + proxy.Port);
        if (!instance.IsBusy && _joinProxies.Remove(instance, out var p)) p.Dispose();
    }

    async Task<InstanceViewModel?> SyncInstanceAsync(FriendViewModel friend, string token)
    {
        (Core.Sync.ShareManifest Manifest, bool HasConfig)? fetched;
        try
        {
            fetched = await Core.Sync.ShareSync.FetchAsync(token, Core.Sync.ShareSync.HostPath(friend.Username), CancellationToken.None);
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("sync_failedTitle"), e.Message);
            return null;
        }
        if (fetched is not { } share) return await PickInstanceAsync(friend);
        var manifest = share.Manifest;
        if (manifest.Unknown.Count > 0)
        {
            var list = string.Join("\n", manifest.Unknown.Take(30).Select(u => "• " + u));
            if (manifest.Unknown.Count > 30) list += "\n…";
            if (!await Dialogs.Confirm(Loc.T("sync_unknownTitle"), Loc.T("sync_unknownText", friend.Username, list))) return null;
        }
        await _packLock.WaitAsync();
        try
        {
            return await ApplyShareAsync(friend, token, manifest, share.HasConfig);
        }
        finally
        {
            _packLock.Release();
        }
    }

    async Task<InstanceViewModel?> ApplyShareAsync(FriendViewModel friend, string token, Core.Sync.ShareManifest manifest, bool hasConfig)
    {
        var instance = FindShared(friend.Username, manifest);
        if (instance == null)
        {
            var config = new InstanceConfig
            {
                Name = $"{manifest.Name} ({friend.Username})",
                Group = MainWindowViewModel.FriendsFolder,
                MinecraftVersion = manifest.Mc,
                Loader = manifest.Loader,
                LoaderVersion = manifest.LoaderVersion,
                SyncedFrom = friend.Username,
                SharedBy = friend.Username,
                SharedName = manifest.Name
            };
            instance = _main.AddInstance(InstanceStore.Create(config));
        }
        if (instance.IsBusy) return instance;
        Adopt(instance.Instance, friend.Username, manifest);
        instance.AppendLauncherLine(Loc.T("sync_start", friend.Username));
        var sink = _main.CreateSink(instance);
        instance.IsPreparing = true;
        _main.IsBusy = true;
        try
        {
            await Task.Run(() => Core.Sync.ShareSync.ApplyAsync(token, Core.Sync.ShareSync.HostPath(friend.Username), manifest, hasConfig, instance.Instance, sink, CancellationToken.None,
                scripts => ConfirmScripts(friend.Username, scripts)));
            instance.AppendLauncherLine(Loc.T("sync_done", manifest.Files.Count));
        }
        catch (Exception e)
        {
            instance.AppendLauncherLine(e.Message, true);
            await Dialogs.Error(Loc.T("sync_failedTitle"), e.Message);
            return null;
        }
        finally
        {
            instance.IsPreparing = false;
            _main.IsBusy = false;
            if (sink is MainWindowViewModel.UiProgressSink ui) ui.Done();
        }
        return instance;
    }

    async Task<InstanceViewModel?> PickInstanceAsync(FriendViewModel friend)
    {
        var loader = Enum.TryParse<LoaderType>(friend.Loader, true, out var l) ? l : LoaderType.Vanilla;
        var candidates = _main.Instances.Where(i => i.Config.MinecraftVersion == friend.Mc && i.Config.Loader == loader).ToList();
        var exact = candidates.Where(i => loader == LoaderType.Vanilla || i.Config.LoaderVersion == friend.LoaderVersion).ToList();
        var pick = exact.FirstOrDefault(i => i.Name.Equals(friend.Instance, StringComparison.OrdinalIgnoreCase))
                   ?? exact.FirstOrDefault()
                   ?? candidates.FirstOrDefault(i => i.Name.Equals(friend.Instance, StringComparison.OrdinalIgnoreCase))
                   ?? candidates.FirstOrDefault();
        if (pick != null)
        {
            if (loader != LoaderType.Vanilla && pick.Config.LoaderVersion != friend.LoaderVersion)
                pick.AppendLauncherLine(Loc.T("friends_loaderMismatch", friend.LoaderVersion, pick.Config.LoaderVersion), true);
            return pick;
        }
        if (!Core.SafePaths.IsVersion(friend.Mc) || loader != LoaderType.Vanilla && !Core.SafePaths.IsVersion(friend.LoaderVersion)) return null;
        if (!await Dialogs.Confirm(Loc.T("friends_joinTitle"), Loc.T("friends_createInstance", friend.Username, friend.VersionText))) return null;
        var config = new InstanceConfig
        {
            Name = $"{friend.Instance ?? friend.Mc} ({friend.Username})",
            Group = MainWindowViewModel.FriendsFolder,
            MinecraftVersion = friend.Mc!,
            Loader = loader,
            LoaderVersion = loader == LoaderType.Vanilla ? null : friend.LoaderVersion
        };
        return _main.AddInstance(InstanceStore.Create(config));
    }
}
