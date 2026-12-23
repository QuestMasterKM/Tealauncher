using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Social;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public enum HelpTab
{
    Versions,
    News,
    Tickets
}

public partial class TicketItemViewModel(JsonObject data, bool admin) : ObservableObject
{
    public long Id { get; } = data.Long("id");
    public string Category { get; } = data.Str("category") ?? "question";
    public string Subject { get; } = data.Str("subject") ?? "";
    public string Status { get; } = data.Str("status") ?? "open";
    public long Updated { get; } = data.Long("updated");
    public string User { get; } = data.Str("user") ?? "";

    [ObservableProperty] private bool _unread = data.Bool("unread") == true;

    public bool IsClosed => Status == "closed";
    public string CategoryText => Loc.T("ticket_cat_" + Category);
    public string StatusText => Loc.T("ticket_status_" + Status);
    public IBrush StatusBrush => new SolidColorBrush(Color.Parse(Status switch { "open" => "#C9932E", "answered" => "#2E9E5B", _ => "#6B7280" }));
    public string InfoText => (admin ? User + " · " : "") + CategoryText + " · " + DateTimeOffset.FromUnixTimeSeconds(Updated).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
}

public partial class TicketMessageViewModel : ObservableObject
{
    public TicketMessageViewModel(JsonObject data, bool viewerIsAdmin)
    {
        From = data.Str("from") ?? "";
        IsAdmin = data.Bool("admin") == true;
        Text = data.Str("text") ?? "";
        Log = data.Str("log");
        Time = DateTimeOffset.FromUnixTimeSeconds(data.Long("created")).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
        IsMine = IsAdmin == viewerIsAdmin;
        Files = (data["files"] as JsonArray ?? []).Select(n => n?.GetValue<string>()).OfType<string>().ToList();
    }

    public string From { get; }
    public bool IsAdmin { get; }
    public bool IsMine { get; }
    public string Text { get; }
    public string? Log { get; }
    public string Time { get; }
    public List<string> Files { get; }
    public bool HasLog => !string.IsNullOrEmpty(Log);
    public string Header => (IsAdmin ? Loc.T("ticket_support") + " (" + From + ")" : From) + " · " + Time;
    public Avalonia.Layout.HorizontalAlignment Alignment => IsMine ? Avalonia.Layout.HorizontalAlignment.Right : Avalonia.Layout.HorizontalAlignment.Left;
    public ObservableCollection<Bitmap> Images { get; } = [];
    public bool HasImages => Files.Count > 0;
}

public sealed class AttachmentViewModel(string path, Bitmap preview)
{
    public string Path { get; } = path;
    public Bitmap Preview { get; } = preview;
}

public partial class TicketsViewModel : ObservableObject
{
    const int MaxImageBytes = 2 * 1024 * 1024;

    readonly MainWindowViewModel? _main;
    readonly bool _admin;
    readonly string? _token;
    long _pendingSelect;

    public TicketsViewModel(MainWindowViewModel? main, string? token, bool admin)
    {
        _main = main;
        _token = token;
        _admin = admin;
        Categories = ["bug", "question", "idea", "complaint"];
        _newCategory = "bug";
        Instances = main?.Instances.ToList() ?? [];
        _logInstance = main?.Selected ?? Instances.FirstOrDefault();
        NotificationCenter.Instance.TicketChanged += OnTicketChanged;
    }

    public void Detach() => NotificationCenter.Instance.TicketChanged -= OnTicketChanged;

    public bool IsAdmin => _admin;
    public bool IsUser => !_admin;
    public bool NeedLogin => _token == null;
    public bool HasToken => _token != null;
    public List<string> Categories { get; }
    public List<OptionItem> CategoryOptions => Categories.Select(c => new OptionItem(c, Loc.T("ticket_cat_" + c))).ToList();
    public List<InstanceViewModel> Instances { get; }
    public ObservableCollection<TicketItemViewModel> Tickets { get; } = [];
    public ObservableCollection<TicketMessageViewModel> Messages { get; } = [];
    public ObservableCollection<AttachmentViewModel> NewAttachments { get; } = [];
    public ObservableCollection<AttachmentViewModel> ReplyAttachments { get; } = [];

    [ObservableProperty] private TicketItemViewModel? _selectedTicket;
    [ObservableProperty] private bool _isNew;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string _newCategory;
    [ObservableProperty] private string _newSubject = "";
    [ObservableProperty] private string _newText = "";
    [ObservableProperty] private bool _attachLog = true;
    [ObservableProperty] private InstanceViewModel? _logInstance;
    [ObservableProperty] private string _replyText = "";
    [ObservableProperty] private bool _loaded;

    public OptionItem SelectedCategory
    {
        get => CategoryOptions.First(c => c.Id == NewCategory);
        set
        {
            if (value != null) NewCategory = value.Id;
        }
    }

    public bool ShowConversation => SelectedTicket != null && !IsNew;
    public bool ShowPlaceholder => SelectedTicket == null && !IsNew && HasToken;
    public bool IsEmpty => Loaded && Tickets.Count == 0;
    public bool CanReply => SelectedTicket != null;
    public bool CanClose => SelectedTicket is { IsClosed: false };
    public bool HasInstances => Instances.Count > 0;

    bool _quiet;

    partial void OnSelectedTicketChanged(TicketItemViewModel? value)
    {
        if (value != null) IsNew = false;
        RaiseView();
        if (_quiet) return;
        Messages.Clear();
        ReplyText = "";
        ReplyAttachments.Clear();
        if (value != null) _ = LoadTicketAsync(value.Id);
    }

    partial void OnIsNewChanged(bool value) => RaiseView();

    partial void OnLoadedChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

    void RaiseView()
    {
        OnPropertyChanged(nameof(ShowConversation));
        OnPropertyChanged(nameof(ShowPlaceholder));
        OnPropertyChanged(nameof(CanReply));
        OnPropertyChanged(nameof(CanClose));
    }

    void OnTicketChanged(long id) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        _ = RefreshAsync();
        if (SelectedTicket?.Id == id) _ = LoadTicketAsync(id);
    });

    public void SelectById(long id)
    {
        if (id <= 0) return;
        var found = Tickets.FirstOrDefault(t => t.Id == id);
        if (found != null) SelectedTicket = found;
        else _pendingSelect = id;
    }

    public void StartCrashReport(InstanceViewModel instance)
    {
        New();
        NewCategory = "bug";
        OnPropertyChanged(nameof(SelectedCategory));
        NewSubject = Loc.T("ticket_crashSubject", instance.Name);
        NewText = "";
        AttachLog = true;
        LogInstance = instance;
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (_token == null) return;
        try
        {
            var list = await SocialApi.TicketsAsync(_token, _admin);
            var selectedId = SelectedTicket?.Id ?? 0;
            var items = list.OfType<JsonObject>().Select(t => new TicketItemViewModel(t, _admin)).ToList();
            _quiet = true;
            Tickets.Clear();
            foreach (var t in items) Tickets.Add(t);
            var same = selectedId > 0 ? items.FirstOrDefault(t => t.Id == selectedId) : null;
            SelectedTicket = same;
            _quiet = false;
            if (same == null && selectedId > 0) Messages.Clear();
            Loaded = true;
            OnPropertyChanged(nameof(IsEmpty));
            if (_pendingSelect > 0 && items.FirstOrDefault(t => t.Id == _pendingSelect) is { } pending)
            {
                _pendingSelect = 0;
                SelectedTicket = pending;
            }
            Error = "";
        }
        catch (SocialException e)
        {
            Error = e.Message;
        }
    }

    async Task LoadTicketAsync(long id)
    {
        if (_token == null) return;
        try
        {
            var data = await SocialApi.TicketAsync(_token, id);
            if (SelectedTicket?.Id != id) return;
            Messages.Clear();
            foreach (var m in data.Arr("messages")?.OfType<JsonObject>() ?? [])
            {
                var vm = new TicketMessageViewModel(m, _admin);
                Messages.Add(vm);
                _ = LoadImagesAsync(id, vm);
            }
            if (SelectedTicket != null) SelectedTicket.Unread = false;
        }
        catch (SocialException e)
        {
            Error = e.Message;
        }
    }

    async Task LoadImagesAsync(long ticketId, TicketMessageViewModel message)
    {
        foreach (var name in message.Files)
        {
            var bytes = await SocialApi.FileAsync($"/api/tickets/{ticketId}/file/{name}", _token);
            if (bytes == null) continue;
            try
            {
                using var ms = new MemoryStream(bytes);
                message.Images.Add(BitmapLoader.Limited(ms, 1280));
            }
            catch (Exception)
            {
            }
        }
    }

    [RelayCommand]
    private void New()
    {
        SelectedTicket = null;
        IsNew = true;
        Error = "";
    }

    [RelayCommand]
    private void CancelNew()
    {
        IsNew = false;
        Error = "";
    }

    [RelayCommand]
    private Task AttachNew() => AttachAsync(NewAttachments);

    [RelayCommand]
    private Task AttachReply() => AttachAsync(ReplyAttachments);

    [RelayCommand]
    private void RemoveAttachment(AttachmentViewModel item)
    {
        NewAttachments.Remove(item);
        ReplyAttachments.Remove(item);
    }

    async Task AttachAsync(ObservableCollection<AttachmentViewModel> target)
    {
        if (target.Count >= 3)
        {
            Error = Loc.T("ticket_maxImages");
            return;
        }
        var storage = (App.ActiveWindow ?? App.MainWindow)?.StorageProvider;
        if (storage == null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(Loc.T("ticket_images")) { Patterns = ["*.png", "*.jpg", "*.jpeg"] }]
        });
        foreach (var file in files)
        {
            if (target.Count >= 3)
            {
                Error = Loc.T("ticket_maxImages");
                break;
            }
            if (file.TryGetLocalPath() is not { } path) continue;
            var info = new FileInfo(path);
            if (info.Length > MaxImageBytes)
            {
                Error = Loc.T("ticket_imageTooBig", info.Name);
                continue;
            }
            try
            {
                await using var stream = File.OpenRead(path);
                target.Add(new AttachmentViewModel(path, Bitmap.DecodeToWidth(stream, 160)));
                Error = "";
            }
            catch (Exception)
            {
                Error = Loc.T("ticket_badImage", info.Name);
            }
        }
    }

    static JsonArray ImagesJson(IEnumerable<AttachmentViewModel> items) =>
        new(items.Select(a => (JsonNode)JsonValue.Create(Convert.ToBase64String(File.ReadAllBytes(a.Path)))!).ToArray());

    [RelayCommand]
    private async Task Submit()
    {
        if (_token == null || Busy) return;
        if (NewSubject.Trim().Length == 0 || NewText.Trim().Length == 0)
        {
            Error = Loc.T("ticket_fillAll");
            return;
        }
        Busy = true;
        Error = "";
        try
        {
            var body = new JsonObject
            {
                ["category"] = NewCategory,
                ["subject"] = NewSubject.Trim(),
                ["text"] = NewText.Trim(),
                ["images"] = await Task.Run(() => ImagesJson(NewAttachments))
            };
            if (AttachLog) body["log"] = await Task.Run(() => BuildLog(LogInstance));
            var created = await SocialApi.CreateTicketAsync(_token, body);
            NewSubject = "";
            NewText = "";
            NewAttachments.Clear();
            IsNew = false;
            _pendingSelect = created.Long("id");
            await RefreshAsync();
        }
        catch (SocialException e)
        {
            Error = e.Code == "daily_limit" ? Loc.T("ticket_limit") : e.Message;
        }
        catch (IOException e)
        {
            Error = e.Message;
        }
        finally
        {
            Busy = false;
        }
    }

    [RelayCommand]
    private async Task Reply()
    {
        if (_token == null || SelectedTicket is not { } ticket || Busy) return;
        if (ReplyText.Trim().Length == 0) return;
        Busy = true;
        Error = "";
        try
        {
            var body = new JsonObject { ["text"] = ReplyText.Trim(), ["images"] = await Task.Run(() => ImagesJson(ReplyAttachments)) };
            await SocialApi.ReplyTicketAsync(_token, ticket.Id, body);
            ReplyText = "";
            ReplyAttachments.Clear();
            await RefreshAsync();
            await LoadTicketAsync(ticket.Id);
        }
        catch (SocialException e)
        {
            Error = e.Code == "daily_limit" ? Loc.T("ticket_limit") : e.Message;
        }
        catch (IOException e)
        {
            Error = e.Message;
        }
        finally
        {
            Busy = false;
        }
    }

    [RelayCommand]
    private async Task CloseTicket()
    {
        if (_token == null || SelectedTicket is not { } ticket) return;
        if (!await Dialogs.Confirm(Loc.T("ticket_closeTitle"), Loc.T("ticket_closeText", ticket.Subject))) return;
        try
        {
            await SocialApi.CloseTicketAsync(_token, ticket.Id);
            await RefreshAsync();
            await LoadTicketAsync(ticket.Id);
        }
        catch (SocialException e)
        {
            Error = e.Message;
        }
    }

    [RelayCommand]
    private async Task ShowLog(TicketMessageViewModel message)
    {
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner == null || message.Log == null) return;
        var box = new Avalonia.Controls.TextBox
        {
            Text = message.Log,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas,monospace"),
            FontSize = 12
        };
        await new Avalonia.Controls.Window
        {
            Title = Loc.T("ticket_log"),
            Width = 900,
            Height = 620,
            WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner,
            Content = box
        }.ShowDialog(owner);
    }

    [RelayCommand]
    private async Task OpenImage(Bitmap image)
    {
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner == null) return;
        await new Avalonia.Controls.Window
        {
            Title = Loc.T("ticket_image"),
            Width = Math.Min(1200, image.Size.Width + 40),
            Height = Math.Min(860, image.Size.Height + 60),
            WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner,
            Content = new Avalonia.Controls.Image { Source = image, Stretch = Stretch.Uniform, Margin = new Avalonia.Thickness(10) }
        }.ShowDialog(owner);
    }

    [RelayCommand]
    private void Login() => _main?.OpenAccountsCommand.Execute(null);

    static string Tail(string path, int maxChars)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - maxChars);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return (start > 0 ? "…\n" : "") + reader.ReadToEnd();
        }
        catch (Exception e)
        {
            return e.Message;
        }
    }

    static string BuildLog(InstanceViewModel? instance)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Tealauncher " + AppInfo.Version);
        sb.AppendLine("OS: " + RuntimeInformation.OSDescription + " " + RuntimeInformation.OSArchitecture);
        sb.AppendLine(".NET: " + RuntimeInformation.FrameworkDescription);
        sb.AppendLine("RAM: " + (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024) + " MB");
        if (instance == null) return sb.ToString();
        var c = instance.Config;
        sb.AppendLine();
        sb.AppendLine($"Instance: {c.Name} | {c.MinecraftVersion} | {c.Loader} {c.LoaderVersion} | Java: {c.JavaPath ?? "auto"} | RAM: {c.MinMemory?.ToString() ?? "-"}-{c.MaxMemory?.ToString() ?? "-"} MB");
        var mods = Path.Combine(instance.Instance.GameDir, "mods");
        if (Directory.Exists(mods))
        {
            var files = Directory.GetFiles(mods).Select(Path.GetFileName).OrderBy(f => f).ToList();
            sb.AppendLine($"Mods ({files.Count}): " + string.Join(", ", files));
        }
        var console = instance.LogLines.ToList().TakeLast(400).Select(l => l.Text).ToList();
        if (console.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("===== Console =====");
            foreach (var line in console) sb.AppendLine(line);
        }
        var latest = Path.Combine(instance.Instance.GameDir, "logs", "latest.log");
        if (File.Exists(latest))
        {
            sb.AppendLine();
            sb.AppendLine("===== latest.log =====");
            sb.AppendLine(Tail(latest, 120_000));
        }
        var crashes = Path.Combine(instance.Instance.GameDir, "crash-reports");
        if (Directory.Exists(crashes) && new DirectoryInfo(crashes).GetFiles("*.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() is { } crash
            && crash.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-1))
        {
            sb.AppendLine();
            sb.AppendLine("===== " + crash.Name + " =====");
            sb.AppendLine(Tail(crash.FullName, 60_000));
        }
        var text = sb.ToString();
        return text.Length > 290_000 ? text[^290_000..] : text;
    }
}
