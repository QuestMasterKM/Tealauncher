using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Tealauncher.Core;
using Tealauncher.Core.Bridge;
using Tealauncher.Core.Social;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class SocialViewModel
{
    readonly Dictionary<InstanceViewModel, GameBridge> _bridges = [];
    bool _pushScheduled;
    bool _bridgeHooks;

    void EnsureBridgeHooks()
    {
        if (_bridgeHooks) return;
        _bridgeHooks = true;
        Friends.CollectionChanged += OnFriendsChanged;
        Requests.CollectionChanged += (_, _) => SchedulePush();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(IsLoggedIn) or nameof(IsConnected) or nameof(MyName) or nameof(LanPort) or nameof(HostingInstance) or nameof(HostingServer) or nameof(JoinMode))
                SchedulePush();
        };
        foreach (var f in Friends) f.PropertyChanged += OnFriendChanged;
    }

    void OnFriendsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var f in e.NewItems?.OfType<FriendViewModel>() ?? []) f.PropertyChanged += OnFriendChanged;
        foreach (var f in e.OldItems?.OfType<FriendViewModel>() ?? []) f.PropertyChanged -= OnFriendChanged;
        SchedulePush();
    }

    void OnFriendChanged(object? sender, PropertyChangedEventArgs e) => SchedulePush();

    public void AttachBridge(InstanceViewModel instance, GameBridge bridge)
    {
        EnsureBridgeHooks();
        _bridges[instance] = bridge;
        bridge.Hello += () => Dispatcher.UIThread.Post(() =>
        {
            instance.AppendLauncherLine(Loc.T("teal_connected", bridge.ModVersion ?? "?"));
            _ = bridge.SendAsync(StateJson(instance));
        });
        bridge.Message += m => Dispatcher.UIThread.Post(() => _ = HandleBridgeAsync(instance, bridge, m));
    }

    public void DetachBridge(InstanceViewModel instance)
    {
        if (_bridges.Remove(instance, out var bridge)) bridge.Dispose();
    }

    void SchedulePush()
    {
        if (_pushScheduled || _bridges.Count == 0) return;
        _pushScheduled = true;
        DispatcherTimer.RunOnce(() =>
        {
            _pushScheduled = false;
            foreach (var (instance, bridge) in _bridges.ToList()) _ = bridge.SendAsync(StateJson(instance));
        }, TimeSpan.FromMilliseconds(250));
    }

    JsonObject StateJson(InstanceViewModel instance)
    {
        var friends = new JsonArray();
        foreach (var f in Friends)
        {
            friends.Add(new JsonObject
            {
                ["name"] = f.Username,
                ["online"] = f.Online,
                ["state"] = f.State,
                ["status"] = f.StatusText,
                ["canJoin"] = f.CanJoin,
                ["worldOpen"] = f.WorldOpen,
                ["isServer"] = f.IsServer,
                ["version"] = f.VersionText,
                ["sameVersion"] = f.Mc == instance.Config.MinecraftVersion && string.Equals(f.Loader ?? "vanilla", instance.Config.Loader.ToString(), StringComparison.OrdinalIgnoreCase),
                ["unread"] = f.Unread
            });
        }
        var requests = new JsonArray();
        foreach (var r in Requests) requests.Add(new JsonObject { ["name"] = r.Username, ["incoming"] = r.Incoming });
        return new JsonObject
        {
            ["type"] = "state",
            ["loggedIn"] = IsLoggedIn,
            ["connected"] = IsConnected,
            ["me"] = MyName,
            ["hosting"] = IsHosting && HostingInstance == instance,
            ["joinMode"] = JoinMode,
            ["friends"] = friends,
            ["requests"] = requests
        };
    }

    void BroadcastToast(string kind, string? from, string title, string text)
    {
        foreach (var bridge in _bridges.Values)
            _ = bridge.SendAsync(new JsonObject { ["type"] = "toast", ["kind"] = kind, ["from"] = from, ["title"] = title, ["text"] = text });
    }

    void Notify(string kind, string? from, string title, string text, Action? onClick)
    {
        var action = kind == "chat" && from != null ? "friends:" + from : "friends";
        var key = $"friends:{kind}:{from}:{(kind == "chat" ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60)}";
        NotificationCenter.Instance.Push("friends", key, title, text, action, onClick, sound: kind is "chat" or "invite" ? kind : "friends");
        BroadcastToast(kind, from, title, text);
    }

    void BroadcastChat(string with, ChatLineViewModel line)
    {
        foreach (var bridge in _bridges.Values)
            _ = bridge.SendAsync(new JsonObject
            {
                ["type"] = "chatMessage",
                ["with"] = with,
                ["from"] = line.From,
                ["text"] = line.Preview,
                ["time"] = line.Time.ToUnixTimeSeconds(),
                ["mine"] = line.IsMine
            });
    }

    async Task HandleBridgeAsync(InstanceViewModel instance, GameBridge bridge, JsonObject m)
    {
        var name = m.Str("name") ?? m.Str("to") ?? m.Str("with") ?? m.Str("friend");
        var friend = name == null ? null : Friends.FirstOrDefault(f => f.Username.Equals(name, StringComparison.OrdinalIgnoreCase));
        switch (m.Str("type"))
        {
            case "refresh":
                await bridge.SendAsync(StateJson(instance));
                break;
            case "join":
                if (friend != null) await JoinFromGameAsync(instance, bridge, friend);
                break;
            case "invite":
                if (friend == null) break;
                if (!IsHosting || HostingInstance != instance)
                {
                    await bridge.SendAsync(InfoToast(Loc.T("teal_openFirst")));
                    break;
                }
                await InviteAsync(friend);
                await bridge.SendAsync(InfoToast(Loc.T("friends_invited", friend.Username)));
                break;
            case "chatOpen":
                if (name == null) break;
                await LoadHistoryAsync(name);
                if (friend != null)
                {
                    friend.Unread = 0;
                    UpdateUnread();
                }
                var messages = new JsonArray();
                foreach (var line in Chat(name).TakeLast(100))
                    messages.Add(new JsonObject { ["from"] = line.From, ["text"] = line.Preview, ["time"] = line.Time.ToUnixTimeSeconds(), ["mine"] = line.IsMine });
                await bridge.SendAsync(new JsonObject { ["type"] = "chatHistory", ["with"] = name, ["messages"] = messages });
                break;
            case "chatSend":
                var text = (m.Str("text") ?? "").Trim();
                if (friend == null || text.Length == 0 || _connection == null) break;
                await _connection.SendAsync(new JsonObject { ["type"] = "chat", ["to"] = friend.Username, ["text"] = text.Length > 2000 ? text[..2000] : text });
                break;
            case "accept":
                if (name != null) await AcceptAsync(name);
                break;
            case "decline":
                if (name != null) await DeclineAsync(name);
                break;
            case "addFriend":
                if (name == null) break;
                await bridge.SendAsync(InfoToast(await RequestFriendAsync(name)));
                break;
        }
    }

    static JsonObject InfoToast(string text) => new() { ["type"] = "toast", ["kind"] = "info", ["title"] = "Tealauncher", ["text"] = text };

    async Task JoinFromGameAsync(InstanceViewModel instance, GameBridge bridge, FriendViewModel friend)
    {
        if (Token is not { } token) return;
        if (!friend.CanJoin)
        {
            await bridge.SendAsync(InfoToast(Loc.T("friends_cannotJoin", friend.Username)));
            return;
        }
        if (!friend.HasShare && !friend.IsServer)
        {
            await bridge.SendAsync(InfoToast(Loc.T("friends_waiting")));
            await WaitForShareAsync(friend);
        }
        var sameBuild = friend.Mc == instance.Config.MinecraftVersion
            && string.Equals(friend.Loader ?? "vanilla", instance.Config.Loader.ToString(), StringComparison.OrdinalIgnoreCase)
            && (!friend.HasShare || IsFrom(instance, friend.Username, friend.Instance) || instance == HostingInstance);
        if (!sameBuild)
        {
            await bridge.SendAsync(InfoToast(Loc.T("teal_otherBuild", friend.VersionText)));
            await JoinAsync(friend);
            return;
        }
        if (_joinProxies.Remove(instance, out var old)) old.Dispose();
        var proxy = new RelayJoinProxy(token, friend.Username);
        proxy.Error += e => instance.AppendLauncherLine("relay: " + e, true);
        _joinProxies[instance] = proxy;
        instance.AppendLauncherLine(Loc.T("friends_joining", friend.Username, proxy.Port));
        await bridge.SendAsync(new JsonObject { ["type"] = "connect", ["host"] = "127.0.0.1", ["port"] = proxy.Port, ["name"] = friend.Username });
    }

    public async Task<string> RequestFriendAsync(string name)
    {
        if (Token is not { } token) return Loc.T("friends_needLogin");
        try
        {
            var r = await SocialApi.FriendActionAsync(token, "request", name);
            await ReloadFriendsAsync();
            return r.Str("status") == "friends" ? Loc.T("friends_nowFriends", name) : Loc.T("friends_requestSent", name);
        }
        catch (SocialException e)
        {
            return e.Message;
        }
    }
}
