using Avalonia.Threading;
using Tealauncher.Core;
using Tealauncher.Core.Discord;
using Tealauncher.Core.Launch;
using Tealauncher.Core.Loaders;

namespace Tealauncher.ViewModels;

public enum PlayMode
{
    Menu,
    Single,
    Friends,
    Server
}

public sealed class DiscordPresence
{
    readonly MainWindowViewModel _main;
    DiscordRpc? _rpc;
    InstanceViewModel? _playing;
    DateTimeOffset _started;
    PlayMode _mode;
    readonly DateTimeOffset _launcherStarted = DateTimeOffset.Now;

    public DiscordPresence(MainWindowViewModel main)
    {
        _main = main;
        Refresh();
    }

    static bool Enabled => LauncherSettings.Current.DiscordPresence && !string.IsNullOrWhiteSpace(AppInfo.DiscordAppId);

    public void Track(InstanceViewModel instance, GameSession session, bool joinedFriend, bool joinedServer)
    {
        _playing = instance;
        _started = session.Started;
        _mode = joinedFriend ? PlayMode.Friends : joinedServer ? PlayMode.Server : PlayMode.Menu;
        session.Output += (line, _) => OnLine(instance, line);
        session.Exited += _ => Dispatcher.UIThread.Post(() =>
        {
            if (_playing == instance) _playing = _main.Instances.FirstOrDefault(i => i.IsRunning && i != instance);
            _mode = PlayMode.Menu;
            Refresh();
        });
        Refresh();
    }

    void OnLine(InstanceViewModel instance, string line)
    {
        if (_playing != instance) return;
        PlayMode? next = null;
        if (line.Contains("Starting integrated minecraft server", StringComparison.Ordinal)) next = PlayMode.Single;
        else if (line.Contains("Connecting to ", StringComparison.Ordinal)) next = _main.Social.IsJoinProxyActive(instance) ? PlayMode.Friends : PlayMode.Server;
        else if (line.Contains("Stopping singleplayer server", StringComparison.Ordinal) || line.Contains("Stopping server", StringComparison.Ordinal)) next = PlayMode.Menu;
        if (next is { } mode && mode != _mode)
        {
            _mode = mode;
            Dispatcher.UIThread.Post(Refresh);
        }
    }

    public void OnLanChanged() => Dispatcher.UIThread.Post(Refresh);

    public void Refresh()
    {
        if (!Enabled)
        {
            _rpc?.Set(null);
            return;
        }
        _rpc ??= new DiscordRpc(AppInfo.DiscordAppId);
        var button = Loc.T("discord_button");
        if (_playing is not { IsRunning: true } p)
        {
            _rpc.Set(new DiscordActivity(Loc.T("discord_inLauncher"), Loc.T("discord_choosing"), _launcherStarted, $"{AppInfo.Name} {AppInfo.Version}", button, AppInfo.DiscordUrl));
            return;
        }
        var mode = _main.Social.HostingInstance == p && _main.Social.LanPort != null ? PlayMode.Friends : _mode;
        var loader = p.Config.Loader == LoaderType.Vanilla ? "" : " • " + LoaderNames.Display(p.Config.Loader);
        var state = $"Minecraft {p.Config.MinecraftVersion}{loader} • {Loc.T("discord_mode_" + mode.ToString().ToLowerInvariant())}";
        _rpc.Set(new DiscordActivity(p.Name, state, _started, $"{AppInfo.Name} {AppInfo.Version}", button, AppInfo.DiscordUrl));
    }

    public void Shutdown()
    {
        _rpc?.Set(null);
        Thread.Sleep(150);
        _rpc?.Dispose();
    }
}
