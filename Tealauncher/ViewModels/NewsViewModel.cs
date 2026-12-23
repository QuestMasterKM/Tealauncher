using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Social;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class NewsItemViewModel : ObservableObject
{
    public NewsItemViewModel(JsonObject data)
    {
        Data = data;
        _ = LoadImageAsync();
    }

    public JsonObject Data { get; }
    public long Id => Data.Long("id");
    public string Title => Data.Str("title") ?? "";
    public string Text => Data.Str("text") ?? "";
    public string? Link => Data.Str("link");
    public bool HasLink => !string.IsNullOrEmpty(Link);
    public bool HasText => Text.Length > 0;
    public bool Important => Data.Bool("important") == true;
    public string ImageName => Data.Str("image") ?? "";
    public string Date => DateTimeOffset.FromUnixTimeSeconds(Data.Long("created")).ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    [ObservableProperty] private Bitmap? _image;

    public bool HasImage => Image != null;

    partial void OnImageChanged(Bitmap? value) => OnPropertyChanged(nameof(HasImage));

    async Task LoadImageAsync()
    {
        if (ImageName.Length == 0) return;
        var bytes = await SocialApi.FileAsync("/api/news/image/" + ImageName, null);
        if (bytes == null) return;
        try
        {
            using var ms = new MemoryStream(bytes);
            Image = BitmapLoader.Limited(ms, 960);
        }
        catch (Exception)
        {
        }
    }

    [RelayCommand]
    private void OpenLink()
    {
        if (HasLink) Dialogs.OpenUrl(Link!);
    }
}

public partial class NewsListViewModel : ObservableObject
{
    readonly string? _token;

    public NewsListViewModel(string? token, bool admin)
    {
        _token = token;
        IsAdmin = admin;
    }

    public bool IsAdmin { get; }
    public ObservableCollection<NewsItemViewModel> Items { get; } = [];

    [ObservableProperty] private string _status = Loc.T("help_loading");
    [ObservableProperty] private bool _editing;
    [ObservableProperty] private long _editId;
    [ObservableProperty] private string _editTitle = "";
    [ObservableProperty] private string _editText = "";
    [ObservableProperty] private string _editLink = "";
    [ObservableProperty] private bool _editImportant;
    [ObservableProperty] private Bitmap? _editImage;
    [ObservableProperty] private string? _editImagePath;
    [ObservableProperty] private bool _removeImage;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _busy;

    public bool HasStatus => Status.Length > 0;
    public bool HasEditImage => EditImage != null;
    public string EditHeader => EditId == 0 ? Loc.T("news_new") : Loc.T("news_edit");

    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasStatus));
    partial void OnEditImageChanged(Bitmap? value) => OnPropertyChanged(nameof(HasEditImage));
    partial void OnEditIdChanged(long value) => OnPropertyChanged(nameof(EditHeader));

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var list = await SocialApi.NewsAsync();
            Items.Clear();
            foreach (var n in list.OfType<JsonObject>()) Items.Add(new NewsItemViewModel(n));
            Status = Items.Count == 0 ? Loc.T("news_empty") : "";
        }
        catch (SocialException)
        {
            Status = Loc.T("news_offline");
        }
    }

    [RelayCommand]
    private void New()
    {
        EditId = 0;
        EditTitle = "";
        EditText = "";
        EditLink = "";
        EditImportant = false;
        EditImage = null;
        EditImagePath = null;
        RemoveImage = false;
        Error = "";
        Editing = true;
    }

    [RelayCommand]
    private void Edit(NewsItemViewModel item)
    {
        EditId = item.Id;
        EditTitle = item.Title;
        EditText = item.Text;
        EditLink = item.Link ?? "";
        EditImportant = item.Important;
        EditImage = item.Image;
        EditImagePath = null;
        RemoveImage = false;
        Error = "";
        Editing = true;
    }

    [RelayCommand]
    private void CancelEdit() => Editing = false;

    [RelayCommand]
    private async Task PickImage()
    {
        var storage = (App.ActiveWindow ?? App.MainWindow)?.StorageProvider;
        if (storage == null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            FileTypeFilter = [new FilePickerFileType(Loc.T("ticket_images")) { Patterns = ["*.png", "*.jpg", "*.jpeg"] }]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        var info = new FileInfo(path);
        if (info.Length > 2 * 1024 * 1024)
        {
            Error = Loc.T("ticket_imageTooBig", info.Name);
            return;
        }
        try
        {
            await using var stream = File.OpenRead(path);
            EditImage = Bitmap.DecodeToWidth(stream, 480);
            EditImagePath = path;
            RemoveImage = false;
            Error = "";
        }
        catch (Exception)
        {
            Error = Loc.T("ticket_badImage", info.Name);
        }
    }

    [RelayCommand]
    private void ClearImage()
    {
        EditImage = null;
        EditImagePath = null;
        RemoveImage = true;
    }

    [RelayCommand]
    private async Task Save()
    {
        if (_token == null || Busy) return;
        if (EditTitle.Trim().Length == 0)
        {
            Error = Loc.T("news_needTitle");
            return;
        }
        Busy = true;
        Error = "";
        try
        {
            var body = new JsonObject
            {
                ["title"] = EditTitle.Trim(),
                ["text"] = EditText.Trim(),
                ["link"] = EditLink.Trim(),
                ["important"] = EditImportant,
                ["removeImage"] = RemoveImage
            };
            if (EditImagePath != null) body["image"] = Convert.ToBase64String(await File.ReadAllBytesAsync(EditImagePath));
            await SocialApi.SaveNewsAsync(_token, EditId == 0 ? null : EditId, body);
            Editing = false;
            await RefreshAsync();
        }
        catch (SocialException e)
        {
            Error = e.Code == "bad_request" ? Loc.T("news_badRequest") : e.Message;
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
    private async Task Delete(NewsItemViewModel item)
    {
        if (_token == null) return;
        if (!await Dialogs.Confirm(Loc.T("news_deleteTitle"), Loc.T("news_deleteText", item.Title))) return;
        try
        {
            await SocialApi.DeleteNewsAsync(_token, item.Id);
            await RefreshAsync();
        }
        catch (SocialException e)
        {
            Error = e.Message;
        }
    }
}
