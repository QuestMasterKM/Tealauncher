using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Accounts;
using Tealauncher.Core.Social;

namespace Tealauncher.ViewModels;

public sealed partial class CapeOption(string id, Bitmap? preview) : ViewModelBase
{
    public string Id { get; } = id;
    public Bitmap? Preview { get; } = preview;
    public string Name => Loc.T("cape_" + Id);

    [ObservableProperty] private bool _isSelected;
}

public partial class SkinsViewModel : ViewModelBase
{
    readonly MainWindowViewModel _main;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public SkinsViewModel(MainWindowViewModel main)
    {
        _main = main;
        foreach (var id in new[] { "teal", "purple", "orange", "black" })
            Capes.Add(new CapeOption(id, LoadAsset($"avares://Tealauncher/Assets/capes/{id}.png")));
        Capes.Add(new CapeOption("none", null));
        Capes.Add(new CapeOption("custom", null));
        _importName = Account?.Name ?? "";
        _ = LoadAsync();
    }

    public ObservableCollection<CapeOption> Capes { get; } = [];
    public IReadOnlyList<OptionItem> Sources { get; } =
    [
        new("ely", "Ely.by"),
        new("tl", "TLauncher"),
        new("mojang", Loc.T("skins_sourceMojang"))
    ];

    Account? Account => _main.Social.SocialAccount;
    public bool HasAccount => Account?.SocialToken != null;

    [ObservableProperty] private Bitmap? _skin;
    [ObservableProperty] private Bitmap? _cape;
    [ObservableProperty] private bool _slim;
    [ObservableProperty] private string _sourceText = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _importName;
    [ObservableProperty] private OptionItem? _importSource;
    [ObservableProperty] private bool _skinsEnabled = LauncherSettings.Current.SkinsEnabled;

    partial void OnSkinsEnabledChanged(bool value)
    {
        LauncherSettings.Current.SkinsEnabled = value;
        LauncherSettings.Save();
    }

    static Bitmap? LoadAsset(string uri)
    {
        try
        {
            using var s = AssetLoader.Open(new Uri(uri));
            return new Bitmap(s);
        }
        catch (Exception)
        {
            return null;
        }
    }

    static Bitmap DefaultSkin() => LoadAsset("avares://Tealauncher/Assets/default_skin.png")!;

    async Task<Bitmap?> Download(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            using var ms = new MemoryStream(bytes);
            return new Bitmap(ms);
        }
        catch (Exception)
        {
            return null;
        }
    }

    async Task ApplyStateAsync(JsonObject state)
    {
        Slim = state.Str("model") == "slim";
        var cape = state.Str("cape") ?? "teal";
        foreach (var c in Capes) c.IsSelected = c.Id == cape;
        SourceText = state.Str("source") switch
        {
            "upload" => Loc.T("skins_fromUpload"),
            "ely" => Loc.T("skins_fromSource", "Ely.by"),
            "tl" => Loc.T("skins_fromSource", "TLauncher"),
            "mojang" => Loc.T("skins_fromSource", "Mojang"),
            _ => Loc.T("skins_fromAuto")
        };
        Skin = await Download(state.Str("skinUrl")) ?? await ResolveFallbackAsync() ?? DefaultSkin();
        Cape = await Download(state.Str("capeUrl"));
    }

    async Task<Bitmap?> ResolveFallbackAsync()
    {
        if (Account == null) return null;
        try
        {
            var info = JsonNode.Parse(await Http.GetStringAsync(SkinService.PlainUrl + "/api/skin/of/" + Uri.EscapeDataString(Account.Name)));
            if (info.Bool("tealauncher") != true && info.Str("model") == "slim") Slim = true;
            return await Download(info.Str("skinUrl"));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task LoadAsync()
    {
        if (Account?.SocialToken is not { } token)
        {
            Skin = DefaultSkin();
            Cape = null;
            return;
        }
        IsBusy = true;
        try
        {
            await ApplyStateAsync(await SkinApi.GetAsync(token));
        }
        catch (SocialException e)
        {
            Message = e.Message;
            Skin ??= DefaultSkin();
        }
        finally
        {
            IsBusy = false;
        }
    }

    async Task RunAsync(Func<string, Task<JsonObject>> action, string successKey)
    {
        if (Account?.SocialToken is not { } token) return;
        IsBusy = true;
        Message = "";
        try
        {
            await ApplyStateAsync(await action(token));
            Message = Loc.T(successKey);
        }
        catch (SocialException e)
        {
            Message = e.Message;
        }
        catch (Exception e)
        {
            Message = e.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task UploadSkinAsync(string path) => RunAsync(async token =>
    {
        var bytes = await File.ReadAllBytesAsync(path);
        return await SkinApi.UploadSkinAsync(token, bytes, Slim ? "slim" : "classic");
    }, "skins_saved");

    public Task UploadCapeAsync(string path) => RunAsync(async token =>
        await SkinApi.SetCapeAsync(token, "custom", await File.ReadAllBytesAsync(path)), "skins_capeSaved");

    [RelayCommand]
    private Task Import() => ImportSource == null || string.IsNullOrWhiteSpace(ImportName)
        ? Task.CompletedTask
        : RunAsync(token => SkinApi.ImportAsync(token, ImportSource.Id, ImportName.Trim()), "skins_imported");

    [RelayCommand]
    private Task Reset() => RunAsync(SkinApi.ResetAsync, "skins_reset");

    [RelayCommand]
    private Task SelectCape(CapeOption? option) => option == null || option.Id == "custom"
        ? Task.CompletedTask
        : RunAsync(token => SkinApi.SetCapeAsync(token, option.Id, null), "skins_capeSaved");

    [RelayCommand]
    private async Task ToggleModel()
    {
        Slim = !Slim;
        if (Account?.SocialToken is not { } token || Skin == null) return;
        try
        {
            var state = await SkinApi.GetAsync(token);
            if (state.Str("source") is "upload" or "ely" or "tl" or "mojang" && state.Str("skinUrl") is { } url)
            {
                var bytes = await Http.GetByteArrayAsync(url);
                await ApplyStateAsync(await SkinApi.UploadSkinAsync(token, bytes, Slim ? "slim" : "classic"));
                Message = Loc.T("skins_saved");
            }
        }
        catch (Exception e)
        {
            Message = e.Message;
        }
    }

    [RelayCommand] private void OpenAccounts() => _main.OpenAccountsCommand.Execute(null);
}
