using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Content;
using Tealauncher.Core.Social;
using Tealauncher.ViewModels;

namespace Tealauncher.Services;

public sealed record NotificationButton(string Label, string Action);

public sealed class NotificationData
{
    public string Key { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string? Action { get; set; }
    public long Time { get; set; }
    public bool Unread { get; set; }
    public List<NotificationButton>? Buttons { get; set; }
}

public partial class NotificationItem(NotificationData data) : ObservableObject
{
    public NotificationData Data { get; } = data;
    public string Kind => Data.Kind;
    public string Title => Data.Title;
    public string Text => Data.Text;
    public bool HasText => Data.Text.Length > 0;
    public DateTimeOffset LocalTime => DateTimeOffset.FromUnixTimeSeconds(Data.Time).ToLocalTime();
    public bool IsToday => LocalTime.Date == DateTimeOffset.Now.Date;
    public IReadOnlyList<NotificationButton> Buttons => Data.Buttons ?? [];
    public bool HasButtons => Buttons.Count > 0;

    public string Group => Data.Kind switch
    {
        "ticket" => "ticket",
        "friends" => "friends",
        "crash" or "modpack" or "mods" => "game",
        _ => "news"
    };

    public string Icon => Data.Kind switch
    {
        "news" => "Note",
        "ticket" => "Help",
        "friends" => "Friends",
        "update" => "Download",
        "crash" => "Stop",
        "modpack" => "Download",
        "mods" => "Puzzle",
        _ => "Bell"
    };

    public Avalonia.Media.Geometry? IconData =>
        Avalonia.Application.Current is { } app && app.TryGetResource("Icon" + Icon, null, out var g) ? g as Avalonia.Media.Geometry : null;

    public Avalonia.Media.IBrush Color => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(Data.Kind switch
    {
        "ticket" => "#3B82F6",
        "news" => "#F59E0B",
        "friends" => "#22C55E",
        "update" => "#14B8A6",
        "crash" => "#EF4444",
        "modpack" => "#14B8A6",
        "mods" => "#8B5CF6",
        _ => "#64748B"
    }));

    public string TypeText => Loc.T("notif_type_" + Data.Kind).ToUpperInvariant();

    public string TimeText
    {
        get
        {
            var t = LocalTime;
            var ago = DateTimeOffset.Now - t;
            if (ago.TotalMinutes < 1) return Loc.T("notif_justNow");
            if (ago.TotalMinutes < 60) return Loc.T("notif_minAgo", (int)ago.TotalMinutes);
            if (IsToday) return Loc.T("notif_hoursAgo", (int)ago.TotalHours);
            if (t.Date == DateTimeOffset.Now.Date.AddDays(-1)) return Loc.T("notif_yesterday", t.ToString("HH:mm"));
            return t.ToString("dd.MM HH:mm");
        }
    }

    public string Header => TypeText + " · " + TimeText;

    public void RefreshTime()
    {
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(Header));
    }

    public bool Unread
    {
        get => Data.Unread;
        set
        {
            if (Data.Unread == value) return;
            Data.Unread = value;
            OnPropertyChanged();
        }
    }

    [RelayCommand] private void Open() => NotificationCenter.Instance.Execute(this, Data.Action);
    [RelayCommand] private void Run(string action) => NotificationCenter.Instance.Execute(this, action);
    [RelayCommand] private void Remove() => NotificationCenter.Instance.Remove(this);
}

public partial class NotificationCenter : ObservableObject
{
    public static NotificationCenter Instance { get; } = new();

    const int MaxItems = 100;
    static string FilePath => Path.Combine(AppPaths.Root, "notifications.json");

    MainWindowViewModel? _main;
    DispatcherTimer? _newsTimer;
    bool _started;

    public ObservableCollection<NotificationItem> Items { get; } = [];

    [ObservableProperty] private int _unreadCount;

    public bool HasUnread => UnreadCount > 0;
    public bool IsEmpty => Visible.Count == 0;

    [ObservableProperty] private string _filter = "all";

    public IReadOnlyList<NotificationItem> Visible => Items.Where(i => Filter == "all" || i.Group == Filter).ToList();
    public IReadOnlyList<NotificationItem> Today => Visible.Where(i => i.IsToday).ToList();
    public IReadOnlyList<NotificationItem> Earlier => Visible.Where(i => !i.IsToday).ToList();
    public bool HasToday => Today.Count > 0;
    public bool HasEarlier => Earlier.Count > 0;

    partial void OnFilterChanged(string value) => RaiseLists();

    [RelayCommand]
    private void SetFilter(string filter) => Filter = filter;

    void RaiseLists()
    {
        OnPropertyChanged(nameof(Visible));
        OnPropertyChanged(nameof(Today));
        OnPropertyChanged(nameof(Earlier));
        OnPropertyChanged(nameof(HasToday));
        OnPropertyChanged(nameof(HasEarlier));
        OnPropertyChanged(nameof(IsEmpty));
    }

    public void RefreshTimes()
    {
        foreach (var i in Items) i.RefreshTime();
        RaiseLists();
    }

    public void Remove(NotificationItem item)
    {
        Items.Remove(item);
        Recount();
        Save();
    }
    public string BadgeText => UnreadCount > 9 ? "9+" : UnreadCount.ToString();

    public event Action<long>? TicketChanged;
    public event Action? NewsChanged;

    partial void OnUnreadCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(BadgeText));
    }

    NotificationCenter()
    {
        var saved = JsonUtil.Load<List<NotificationData>>(FilePath) ?? [];
        foreach (var d in saved.Take(MaxItems)) Items.Add(new NotificationItem(d));
        Items.CollectionChanged += (_, _) => RaiseLists();
        Recount();
    }

    void Recount() => UnreadCount = Items.Count(i => i.Unread);

    void Save()
    {
        try
        {
            JsonUtil.Save(FilePath, Items.Select(i => i.Data).ToList());
        }
        catch (Exception)
        {
        }
    }

    public bool Contains(string key) => Items.Any(i => i.Data.Key == key);

    public void Push(string kind, string key, string title, string text, string? action, Action? onClick = null, IReadOnlyList<NotificationButton>? buttons = null, bool popup = true, bool important = false, string? sound = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Push(kind, key, title, text, action, onClick, buttons, popup, important, sound));
            return;
        }
        var existing = Items.FirstOrDefault(i => i.Data.Key == key);
        if (existing != null) Items.Remove(existing);
        var item = new NotificationItem(new NotificationData
        {
            Key = key,
            Kind = kind,
            Title = title,
            Text = text,
            Action = action,
            Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Unread = true,
            Buttons = buttons?.ToList()
        });
        Items.Insert(0, item);
        while (Items.Count > MaxItems) Items.RemoveAt(Items.Count - 1);
        Recount();
        Save();
        var settings = LauncherSettings.Current;
        if (settings.NotificationSound && settings.SoundEvents.Contains(sound ?? SoundEvent(kind))) Sounds.Play(important, settings.SoundVolume, Sounds.Custom);
        if (!popup) return;
        Popup(item, () =>
        {
            item.Unread = false;
            Recount();
            Save();
            if (onClick == null) Run(action);
            else
            {
                App.Reveal();
                onClick();
            }
        });
    }

    static string SoundEvent(string kind) => kind switch
    {
        "ticket" or "friends" or "news" => kind,
        _ => "game"
    };

    static void Popup(NotificationItem item, Action onClick)
    {
        if (App.OnScreen is { } main) main.ShowNotification(item, onClick);
        else if (App.MainWindow is Views.MainWindow) Views.DesktopNotifications.Show(item, onClick);
    }

    public static void Hint(string title, string text) => Popup(new NotificationItem(new NotificationData
    {
        Kind = "launcher",
        Title = title,
        Text = text,
        Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
    }), () => App.Reveal());

    public void Execute(NotificationItem item, string? action)
    {
        item.Unread = false;
        Recount();
        Save();
        Run(action);
    }

    [RelayCommand]
    public void MarkAllRead()
    {
        foreach (var i in Items) i.Unread = false;
        Recount();
        Save();
    }

    [RelayCommand]
    public void Clear()
    {
        Items.Clear();
        Recount();
        Save();
    }

    void Run(string? action)
    {
        if (string.IsNullOrEmpty(action) || _main is not { } main) return;
        App.Reveal();
        var parts = action.Split(':', 2);
        var arg = parts.Length > 1 ? parts[1] : "";
        InstanceViewModel? Inst() => main.Instances.FirstOrDefault(i => i.Instance.FolderName == arg);
        switch (parts[0])
        {
            case "friends":
                if (arg.Length > 0 && main.Social.Friends.FirstOrDefault(f => f.Username.Equals(arg, StringComparison.OrdinalIgnoreCase)) is { } friend)
                {
                    main.Social.SelectedFriend = friend;
                    main.OpenCommunity(CommunityViewModel.Messages);
                }
                else main.OpenCommunity(main.Social.IncomingRequests > 0 ? CommunityViewModel.Requests : CommunityViewModel.Friends);
                break;
            case "feed":
                main.OpenCommunity(CommunityViewModel.Feed);
                break;
            case "reports":
                _ = main.OpenAdminAsync(reports: true);
                break;
            case "news":
                _ = OpenNewsAsync(long.TryParse(arg, out var newsId) ? newsId : 0);
                break;
            case "ticket":
                _ = main.OpenHelpAsync(HelpTab.Tickets, t => t.SelectById(long.TryParse(arg, out var id) ? id : 0));
                break;
            case "adminticket":
                _ = main.OpenAdminAsync(long.TryParse(arg, out var adminId) ? adminId : 0);
                break;
            case "update":
                _ = App.ShowUpdateAsync();
                break;
            case "console":
                if (Inst() is { } c) main.OpenInstanceWindow(c, InstancePage.Log);
                break;
            case "mods":
                if (Inst() is { } m) main.OpenInstanceWindow(m, InstancePage.Mods);
                break;
            case "instance":
                if (Inst() is { } s) main.Select(s);
                break;
            case "crashticket":
                if (Inst() is { } t) _ = main.OpenHelpAsync(HelpTab.Tickets, v => v.StartCrashReport(t));
                break;
        }
    }

    public void Start(MainWindowViewModel main)
    {
        _main = main;
        if (_started) return;
        _started = true;
        _ = CheckNewsAsync(true);
        _newsTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        _newsTimer.Tick += (_, _) => _ = CheckNewsAsync(false);
        _newsTimer.Start();
        _ = CheckModUpdatesLaterAsync();
    }

    public void OnLoggedIn() => _ = CheckTicketsAsync();

    public void HandleServer(JsonObject m)
    {
        var kind = m.Str("kind");
        var ticket = m.Long("ticket");
        var subject = m.Str("subject") ?? "";
        var from = m.Str("from") ?? "";
        switch (kind)
        {
            case "news":
                _ = CheckNewsAsync(false);
                break;
            case "ticket_reply":
                Push("ticket", $"ticket:{ticket}:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", Loc.T("notif_ticketReply"), subject, "ticket:" + ticket, important: true);
                TicketChanged?.Invoke(ticket);
                break;
            case "ticket_closed":
                Push("ticket", $"ticket:{ticket}:closed", Loc.T("notif_ticketClosed"), subject, "ticket:" + ticket, important: true);
                TicketChanged?.Invoke(ticket);
                break;
            case "ticket_new":
                Push("ticket", $"adminticket:{ticket}", Loc.T("notif_ticketNew", from), subject, "adminticket:" + ticket, important: true);
                TicketChanged?.Invoke(ticket);
                break;
            case "post_comment":
                Push("friends", "comment:" + m.Str("target"), Loc.T("notif_comment", from), subject, "feed", sound: "comment");
                break;
            case "report_new":
                Push("ticket", $"report:{m.Str("target")}:{from}", Loc.T("notif_report", from), subject, "reports");
                break;
            case "ticket_message":
                Push("ticket", $"adminticket:{ticket}:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", Loc.T("notif_ticketMessage", from), subject, "adminticket:" + ticket, important: true);
                TicketChanged?.Invoke(ticket);
                break;
        }
    }

    async Task CheckTicketsAsync()
    {
        if (_main?.Social.Token is not { } token) return;
        try
        {
            var list = await SocialApi.TicketsAsync(token, false);
            foreach (var t in list.OfType<JsonObject>().Where(t => t.Bool("unread") == true))
            {
                var key = $"ticket:{t.Long("id")}:{t.Long("updated")}";
                if (!Contains(key)) Push("ticket", key, t.Str("status") == "closed" ? Loc.T("notif_ticketClosed") : Loc.T("notif_ticketReply"), t.Str("subject") ?? "", "ticket:" + t.Long("id"), important: true);
            }
        }
        catch (SocialException)
        {
        }
    }

    public List<JsonObject> News { get; private set; } = [];

    public async Task CheckNewsAsync(bool startup)
    {
        JsonArray list;
        try
        {
            list = await SocialApi.NewsAsync();
        }
        catch (SocialException)
        {
            return;
        }
        News = list.OfType<JsonObject>().ToList();
        NewsChanged?.Invoke();
        var settings = LauncherSettings.Current;
        var last = settings.LastNewsId;
        var fresh = News.Where(n => n.Long("id") > last).OrderBy(n => n.Long("id")).ToList();
        if (fresh.Count == 0) return;
        var hidden = App.OnScreen == null;
        foreach (var n in fresh.TakeLast(3))
            Push("news", "news:" + n.Long("id"), n.Str("title") ?? "", Loc.T("notif_newsText"), "news:" + n.Long("id"), popup: hidden || n.Bool("important") != true, important: n.Bool("important") == true);
        settings.LastNewsId = fresh.Max(n => n.Long("id"));
        try
        {
            LauncherSettings.Save();
        }
        catch (Exception)
        {
        }
        if (!hidden && fresh.LastOrDefault(n => n.Bool("important") == true) is { } important)
        {
            if (startup) await Task.Delay(1500);
            await OpenNewsAsync(important.Long("id"));
        }
    }

    async Task OpenNewsAsync(long id)
    {
        if (News.Count == 0 || News.All(n => n.Long("id") != id)) await CheckNewsAsync(false);
        var news = News.FirstOrDefault(n => n.Long("id") == id);
        if (news == null)
        {
            if (_main != null) await _main.OpenHelpAsync(HelpTab.News, null);
            return;
        }
        var key = "news:" + id;
        foreach (var i in Items.Where(i => i.Data.Key == key)) i.Unread = false;
        Recount();
        Save();
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner != null) await new Views.NewsWindow(new NewsItemViewModel(news)).ShowDialog(owner);
    }

    async Task CheckModUpdatesLaterAsync()
    {
        await Task.Delay(TimeSpan.FromMinutes(2));
        if (_main == null) return;
        foreach (var vm in _main.Instances.ToList())
        {
            var c = vm.Config;
            if (c.Loader == Core.Loaders.LoaderType.Vanilla) continue;
            var mods = Path.Combine(vm.Instance.GameDir, "mods");
            try
            {
                var count = await Task.Run(async () =>
                {
                    if (!Directory.Exists(mods)) return 0;
                    var files = Directory.GetFiles(mods, "*.jar");
                    if (files.Length == 0) return 0;
                    var hashes = files.Select(Net.Sha1Of).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var n = 0;
                    foreach (var chunk in hashes.Chunk(200))
                    {
                        var latest = await ModrinthSource.Instance.LatestBySha1Async(chunk, c.Loader.ToString().ToLowerInvariant(), c.MinecraftVersion, CancellationToken.None);
                        n += latest.Count(p => !string.Equals(p.Key, p.Value.Sha1, StringComparison.OrdinalIgnoreCase) && p.Value.IsDownloadable);
                    }
                    return n;
                });
                if (count == 0) continue;
                var key = $"mods:{vm.Instance.FolderName}:{count}";
                if (Items.Any(i => i.Data.Key == key)) continue;
                foreach (var old in Items.Where(i => i.Data.Key.StartsWith("mods:" + vm.Instance.FolderName + ":", StringComparison.Ordinal)).ToList()) Items.Remove(old);
                Push("mods", key, Loc.T("notif_modsTitle", vm.Name), Loc.T("notif_modsText", count), "mods:" + vm.Instance.FolderName, popup: false);
            }
            catch (Exception)
            {
            }
        }
    }
}

public static class Sounds
{
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern int mciSendString(string command, System.Text.StringBuilder? result, int length, IntPtr callback);

    static string? Extract(string name)
    {
        try
        {
            var dir = Path.Combine(AppPaths.Cache, "sounds");
            var path = Path.Combine(dir, name);
            using var stream = typeof(Sounds).Assembly.GetManifestResourceStream("Sounds/" + name);
            if (stream == null) return null;
            if (!File.Exists(path) || new FileInfo(path).Length != stream.Length)
            {
                Directory.CreateDirectory(dir);
                using var file = File.Create(path);
                stream.CopyTo(file);
            }
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static readonly string[] Extensions = [".mp3", ".wav"];

    const int MaxLength = 10000;

    static string Folder => Path.Combine(AppPaths.Root, "sounds");

    public static string? Custom =>
        LauncherSettings.Current.SoundFile is { Length: > 0 } name && Path.Combine(Folder, Path.GetFileName(name)) is var path && File.Exists(path) ? path : null;

    public static string? Import(string source)
    {
        try
        {
            var name = "custom" + Path.GetExtension(source).ToLowerInvariant();
            var target = Path.Combine(Folder, name);
            Directory.CreateDirectory(Folder);
            Stop();
            if (!string.Equals(Path.GetFullPath(source), target, StringComparison.OrdinalIgnoreCase)) File.Copy(source, target, true);
            return name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool CanPlay(string path)
    {
        if (!OperatingSystem.IsWindows() || !Extensions.Contains(Path.GetExtension(path).ToLowerInvariant())) return false;
        var opened = mciSendString($"open \"{path}\" type mpegvideo alias tl_check", null, 0, IntPtr.Zero) == 0;
        mciSendString("close tl_check", null, 0, IntPtr.Zero);
        return opened;
    }

    static void Stop()
    {
        foreach (var alias in new[] { "tl_important", "tl_message" }) mciSendString("close " + alias, null, 0, IntPtr.Zero);
    }

    public static void Play(bool important, int volume, string? custom = null)
    {
        if (!OperatingSystem.IsWindows() || volume <= 0) return;
        try
        {
            if ((custom ?? Extract(important ? "important.mp3" : "message.mp3")) is not { } path) return;
            var alias = important ? "tl_important" : "tl_message";
            mciSendString("close " + alias, null, 0, IntPtr.Zero);
            if (mciSendString($"open \"{path}\" type mpegvideo alias {alias}", null, 0, IntPtr.Zero) != 0) return;
            mciSendString($"setaudio {alias} volume to {Math.Clamp(volume, 0, 100) * 10}", null, 0, IntPtr.Zero);
            var length = new System.Text.StringBuilder(64);
            mciSendString($"status {alias} length", length, length.Capacity, IntPtr.Zero);
            var cut = long.TryParse(length.ToString(), out var ms) && ms > MaxLength ? $" to {MaxLength}" : "";
            mciSendString($"play {alias} from 0{cut}", null, 0, IntPtr.Zero);
        }
        catch (Exception)
        {
        }
    }
}
