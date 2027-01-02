using System.Text.Json.Nodes;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Loaders;
using Tealauncher.Core.Social;
using Tealauncher.Core.Sync;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class SharedPictureViewModel : ViewModelBase
{
    const int DecodeWidth = 1000;

    readonly SocialViewModel _social;
    readonly string _path;

    public SharedPictureViewModel(SocialViewModel social, JsonObject data, double maxWidth, double maxHeight)
    {
        _social = social;
        _path = SocialApi.PicturePath(data.Str("id") ?? "");
        double width = Math.Max(1, data.Long("w")), height = Math.Max(1, data.Long("h"));
        var scale = Math.Min(1, Math.Min(maxWidth / width, maxHeight / height));
        Width = Math.Max(24, width * scale);
        Height = Math.Max(24, height * scale);
        _ = LoadAsync();
    }

    public double Width { get; }
    public double Height { get; }

    [ObservableProperty] private Bitmap? _picture;

    async Task LoadAsync()
    {
        if (_social.Token is { } token) Picture = await SocialPictures.LoadAsync(token, _path, DecodeWidth);
    }

    [RelayCommand]
    private async Task Open()
    {
        if (_social.Token is not { } token || await SocialApi.FileAsync(_path, token) is not { } bytes) return;
        Bitmap full;
        try
        {
            using var stream = new MemoryStream(bytes);
            full = new Bitmap(stream);
        }
        catch (Exception)
        {
            return;
        }
        using (full) await Dialogs.ShowImage(full);
    }
}

public partial class PackInstall : ViewModelBase
{
    readonly CancellationTokenSource _cts = new();
    readonly TaskCompletionSource _finished = new();

    public CancellationToken Token => _cts.Token;
    public Task Finished => _finished.Task;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _percentText = "";
    [ObservableProperty] private double _percent;
    [ObservableProperty] private bool _isIndeterminate = true;

    public void Show(string status, double fraction)
    {
        Status = Token.IsCancellationRequested ? Loc.T("share_cancelling") : status;
        IsIndeterminate = fraction < 0;
        Percent = Math.Clamp(fraction, 0, 1) * 100;
        PercentText = fraction < 0 ? "" : $"{Percent:0}%";
    }

    public void Finish() => _finished.TrySetResult();

    [RelayCommand]
    private void Cancel()
    {
        _cts.Cancel();
        Status = Loc.T("share_cancelling");
    }
}

public partial class SharedPackViewModel : ViewModelBase
{
    const int PictureWidth = 256;

    readonly SocialViewModel _social;

    public SharedPackViewModel(SocialViewModel social, JsonObject data, string author)
    {
        _social = social;
        Id = data.Str("id") ?? "";
        Author = author;
        Name = data.Str("name") ?? "";
        Kind = data.Str("kind") is { Length: > 0 } kind ? kind : "dirt";
        var mc = data.Str("mc") ?? "";
        var version = Enum.TryParse<LoaderType>(data.Str("loader"), true, out var loader) && loader != LoaderType.Vanilla ? $"{mc} {LoaderNames.Display(loader)}" : mc;
        InfoText = data.Long("mods") is > 0 and var mods ? Loc.T("packs_mods", version, mods) : version;
        if (data.Long("missing") is > 0 and var missing) InfoText += "\n" + Loc.T("share_notFound", missing);
        CanInstall = !author.Equals(social.MyName, StringComparison.OrdinalIgnoreCase);
        Installed = social.FindPack(Id) != null;
        if (social.InstallOf(Id) is { } running) _ = FollowAsync(running);
        if (data.Str("picture") is not { } picture) return;
        PicturePath = SocialApi.PicturePath(picture);
        _ = LoadAsync(PicturePath);
    }

    public string Id { get; }
    public string Author { get; }
    public string Name { get; }
    public string Kind { get; }
    public string? PicturePath { get; }
    public string InfoText { get; }
    public bool CanInstall { get; }
    public bool ShowButton => CanInstall && Install == null;
    public string ButtonText => Loc.T(Busy ? "share_installing" : Installed ? "share_open" : "share_install");

    [ObservableProperty] private Bitmap? _picture;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ButtonText))] private bool _installed;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ButtonText))] private bool _busy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowButton))] private PackInstall? _install;

    async Task FollowAsync(PackInstall running)
    {
        Install = running;
        await running.Finished;
        Installed = _social.FindPack(Id) != null;
        Install = null;
    }

    async Task LoadAsync(string path)
    {
        if (_social.Token is { } token) Picture = await SocialPictures.LoadAsync(token, path, PictureWidth);
    }

    [RelayCommand]
    private async Task Start()
    {
        Busy = true;
        try
        {
            await _social.InstallPackAsync(this);
        }
        finally
        {
            Installed = _social.FindPack(Id) != null;
            Install = null;
            Busy = false;
        }
    }
}

public partial class AttachmentsViewModel(MainWindowViewModel main, bool allowPacks = true) : ViewModelBase
{
    const long MaxFile = 20 * 1024 * 1024;

    byte[]? _image;

    public IReadOnlyList<InstanceViewModel> Packs => main.Instances.OrderByDescending(i => i.Config.LastPlayed).ToList();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPicture))] private Bitmap? _picture;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPack))] private InstanceViewModel? _pack;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _busy;

    public bool AllowPacks => allowPacks;
    public bool HasPicture => Picture != null;
    public bool HasPack => Pack != null;
    public bool HasAny => HasPicture || HasPack;

    public void RefreshPacks() => OnPropertyChanged(nameof(Packs));

    public void Clear()
    {
        _image = null;
        Picture = null;
        Pack = null;
        Error = "";
    }

    [RelayCommand]
    private async Task PickPicture()
    {
        var storage = (App.ActiveWindow ?? App.MainWindow)?.StorageProvider;
        if (storage == null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Loc.T("ticket_images")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }]
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await SetPictureAsync(path);
    }

    async Task SetPictureAsync(string path)
    {
        Error = "";
        try
        {
            var image = new FileInfo(path).Length <= MaxFile ? await Task.Run(() => ProfileImages.Shared(path)) : null;
            if (image != null)
            {
                using var stream = new MemoryStream(image);
                Picture = BitmapLoader.Limited(stream, 400);
                _image = image;
                return;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        Error = Loc.T("profile_badCover");
    }

    [RelayCommand]
    private void PickPack(InstanceViewModel pack)
    {
        Error = "";
        Pack = pack;
    }

    [RelayCommand]
    private void RemovePicture()
    {
        _image = null;
        Picture = null;
    }

    [RelayCommand]
    private void RemovePack() => Pack = null;

    public async Task<JsonObject> BuildAsync(bool withConfig)
    {
        var body = new JsonObject();
        if (_image != null) body["image"] = Convert.ToBase64String(_image);
        if (Pack is not { } pack) return body;
        var kind = pack.IconKind;
        var picture = pack.IconImagePath;
        try
        {
            body["pack"] = await Task.Run(async () =>
            {
                var manifest = await ShareSync.BuildAsync(pack.Instance, CancellationToken.None);
                var config = withConfig ? ShareSync.ZipConfig(pack.Instance) : null;
                return new JsonObject
                {
                    ["manifest"] = ShareSync.ToJson(manifest),
                    ["config"] = config == null ? null : Convert.ToBase64String(config),
                    ["kind"] = kind,
                    ["picture"] = kind == "custom" && ProfileImages.Pack(picture) is { } png ? Convert.ToBase64String(png) : null
                };
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            throw new SocialException("pack_unreadable");
        }
        return body;
    }
}
