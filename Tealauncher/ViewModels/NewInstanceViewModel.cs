using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Tealauncher.Core.Content;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;
using Tealauncher.Core.Minecraft;

namespace Tealauncher.ViewModels;

public sealed record NewInstanceResult(InstanceConfig Config, string? ModpackArchive = null, ContentProject? ModpackProject = null, ContentFile? ModpackFile = null);

public partial class NewInstanceViewModel : ViewModelBase
{
    readonly InstanceConfig? _editing;
    ModpackInfo? _importInfo;
    IReadOnlyList<McVersion> _allVersions = [];
    IReadOnlyList<LoaderVersion> _allLoaderVersions = [];
    CancellationTokenSource? _loaderCts;
    bool _nameEdited;
    bool _settingName;

    public NewInstanceViewModel(IReadOnlyList<string> groups, InstanceConfig? editing = null)
    {
        GroupSuggestions = groups;
        _editing = editing;
        if (editing != null)
        {
            _nameEdited = true;
            _name = editing.Name;
            _group = editing.Group;
            _showSnapshots = true;
            _showBetas = true;
            _showAlphas = true;
            _loader = editing.Loader;
        }
        _ = LoadVersionsAsync(false);
    }

    public bool IsEditMode => _editing != null;
    public bool ShowNav => !IsEditMode;
    public string WindowTitle => IsEditMode ? Loc.T("version_changeTitle") : Loc.T("new_title");
    public IReadOnlyList<string> PageTitles { get; } = [Loc.T("new_pageCustom"), Loc.T("new_pageImport"), "Modrinth", "CurseForge"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomPage), nameof(IsImportPage), nameof(IsModrinthPage), nameof(IsCurseForgePage), nameof(CanCreate))]
    private int _pageIndex;

    public bool IsCustomPage => PageIndex == 0;
    public bool IsImportPage => PageIndex == 1;
    public bool IsModrinthPage => PageIndex == 2;
    public bool IsCurseForgePage => PageIndex == 3;

    ContentBrowserViewModel? _modrinthPacks;
    ContentBrowserViewModel? _curseForgePacks;
    public ContentBrowserViewModel ModrinthPacks => _modrinthPacks ??= CreateBrowser(ContentSourceType.Modrinth);
    public ContentBrowserViewModel CurseForgePacks => _curseForgePacks ??= CreateBrowser(ContentSourceType.CurseForge);
    ContentBrowserViewModel? ActiveBrowser => IsModrinthPage ? _modrinthPacks : IsCurseForgePage ? _curseForgePacks : null;

    ContentBrowserViewModel CreateBrowser(ContentSourceType source)
    {
        var browser = new ContentBrowserViewModel(ContentKind.Modpack, null, source, true);
        browser.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ContentBrowserViewModel.SelectedProject) && browser.SelectedProject is { } p && !_nameEdited)
            {
                _settingName = true;
                Name = p.Title;
                _settingName = false;
            }
            if (e.PropertyName is nameof(ContentBrowserViewModel.SelectedFile) or nameof(ContentBrowserViewModel.SelectedProject))
                OnPropertyChanged(nameof(CanCreate));
        };
        return browser;
    }

    [ObservableProperty] private string _importPath = "";
    [ObservableProperty] private string _importInfoText = "";

    partial void OnImportPathChanged(string value)
    {
        _importInfo = null;
        ImportInfoText = "";
        if (string.IsNullOrWhiteSpace(value)) return;
        try
        {
            if (!File.Exists(value)) throw new FileNotFoundException(value);
            _importInfo = ModpackInstaller.ReadInfo(value);
            ImportInfoText = Loc.T("new_importInfo", _importInfo.Name, _importInfo.MinecraftVersion,
                _importInfo.Loader == LoaderType.Vanilla ? Loc.T("loader_none") : LoaderNames.Display(_importInfo.Loader) + " " + _importInfo.LoaderVersion);
            if (!_nameEdited)
            {
                _settingName = true;
                Name = _importInfo.Name;
                _settingName = false;
            }
        }
        catch (Exception e)
        {
            ImportInfoText = Loc.T("new_importError", e.Message);
        }
        OnPropertyChanged(nameof(CanCreate));
    }

    public IReadOnlyList<string> GroupSuggestions { get; }
    public ObservableCollection<McVersion> Versions { get; } = [];
    public ObservableCollection<LoaderVersion> LoaderVersions { get; } = [];

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _group = "";
    [ObservableProperty] private McVersion? _selectedVersion;
    [ObservableProperty] private bool _showReleases = true;
    [ObservableProperty] private bool _showSnapshots;
    [ObservableProperty] private bool _showBetas;
    [ObservableProperty] private bool _showAlphas;
    [ObservableProperty] private string _versionSearch = "";
    [ObservableProperty] private bool _isLoadingVersions;
    [ObservableProperty] private string _versionsError = "";
    [ObservableProperty] private LoaderType _loader = LoaderType.Vanilla;
    [ObservableProperty] private LoaderVersion? _selectedLoaderVersion;
    [ObservableProperty] private string _loaderSearch = "";
    [ObservableProperty] private string _loaderMessage = Loc.T("new_noLoader");
    [ObservableProperty] private bool _isLoadingLoaders;

    public bool IsVanilla { get => Loader == LoaderType.Vanilla; set { if (value) Loader = LoaderType.Vanilla; } }
    public bool IsNeoForge { get => Loader == LoaderType.NeoForge; set { if (value) Loader = LoaderType.NeoForge; } }
    public bool IsForge { get => Loader == LoaderType.Forge; set { if (value) Loader = LoaderType.Forge; } }
    public bool IsFabric { get => Loader == LoaderType.Fabric; set { if (value) Loader = LoaderType.Fabric; } }
    public bool IsQuilt { get => Loader == LoaderType.Quilt; set { if (value) Loader = LoaderType.Quilt; } }

    public bool HasLoaderMessage => !string.IsNullOrEmpty(LoaderMessage);

    public bool CanCreate => !string.IsNullOrWhiteSpace(Name) && PageIndex switch
    {
        0 => SelectedVersion != null && (Loader == LoaderType.Vanilla || SelectedLoaderVersion != null),
        1 => _importInfo != null,
        _ => ActiveBrowser?.SelectedFile is { IsDownloadable: true }
    };

    partial void OnNameChanged(string value)
    {
        if (!_settingName) _nameEdited = !string.IsNullOrWhiteSpace(value);
        OnPropertyChanged(nameof(CanCreate));
    }

    partial void OnSelectedVersionChanged(McVersion? value)
    {
        if (value != null && !_nameEdited)
        {
            _settingName = true;
            Name = value.Id;
            _settingName = false;
        }
        OnPropertyChanged(nameof(CanCreate));
        _ = LoadLoaderVersionsAsync();
    }

    partial void OnSelectedLoaderVersionChanged(LoaderVersion? value) => OnPropertyChanged(nameof(CanCreate));
    partial void OnLoaderMessageChanged(string value) => OnPropertyChanged(nameof(HasLoaderMessage));

    partial void OnLoaderChanged(LoaderType value)
    {
        OnPropertyChanged(nameof(IsVanilla));
        OnPropertyChanged(nameof(IsNeoForge));
        OnPropertyChanged(nameof(IsForge));
        OnPropertyChanged(nameof(IsFabric));
        OnPropertyChanged(nameof(IsQuilt));
        OnPropertyChanged(nameof(CanCreate));
        _ = LoadLoaderVersionsAsync();
    }

    partial void OnShowReleasesChanged(bool value) => FilterVersions();
    partial void OnShowSnapshotsChanged(bool value) => FilterVersions();
    partial void OnShowBetasChanged(bool value) => FilterVersions();
    partial void OnShowAlphasChanged(bool value) => FilterVersions();
    partial void OnVersionSearchChanged(string value) => FilterVersions();
    partial void OnLoaderSearchChanged(string value) => FilterLoaderVersions();

    public async Task LoadVersionsAsync(bool refresh)
    {
        IsLoadingVersions = true;
        VersionsError = "";
        try
        {
            _allVersions = await VersionManifest.GetAsync(refresh);
            FilterVersions();
            if (_editing != null && SelectedVersion == null)
                SelectedVersion = Versions.FirstOrDefault(v => v.Id == _editing.MinecraftVersion);
            SelectedVersion ??= Versions.FirstOrDefault();
        }
        catch (Exception e)
        {
            VersionsError = Loc.T("new_versionsError", e.Message);
        }
        finally
        {
            IsLoadingVersions = false;
        }
    }

    void FilterVersions()
    {
        var selected = SelectedVersion;
        var search = VersionSearch.Trim();
        Versions.Clear();
        foreach (var v in _allVersions)
        {
            var typeOk = (v.IsRelease && ShowReleases) || (v.IsSnapshot && ShowSnapshots) || (v.IsBeta && ShowBetas) || (v.IsAlpha && ShowAlphas);
            if (!typeOk) continue;
            if (search.Length > 0 && !v.Id.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            Versions.Add(v);
        }
        if (selected != null && Versions.Contains(selected)) SelectedVersion = selected;
    }

    async Task LoadLoaderVersionsAsync()
    {
        _loaderCts?.Cancel();
        LoaderVersions.Clear();
        _allLoaderVersions = [];
        SelectedLoaderVersion = null;
        if (Loader == LoaderType.Vanilla)
        {
            LoaderMessage = Loc.T("new_noLoader");
            return;
        }
        if (SelectedVersion == null)
        {
            LoaderMessage = Loc.T("new_selectVersionFirst");
            return;
        }

        var cts = new CancellationTokenSource();
        _loaderCts = cts;
        var loader = Loader;
        var mc = SelectedVersion.Id;
        IsLoadingLoaders = true;
        LoaderMessage = Loc.T("common_loading");
        try
        {
            var list = await Task.Run(() => LoaderCatalog.GetVersionsAsync(loader, mc, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            _allLoaderVersions = list;
            FilterLoaderVersions();
            LoaderMessage = list.Count == 0 ? Loc.T("new_loaderUnsupported", LoaderNames.Display(loader), mc) : "";
            SelectedLoaderVersion = (_editing != null && _editing.Loader == loader && _editing.MinecraftVersion == mc
                    ? LoaderVersions.FirstOrDefault(v => v.Id == _editing.LoaderVersion)
                    : null)
                ?? LoaderVersions.FirstOrDefault(v => v.Recommended) ?? LoaderVersions.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            if (!cts.IsCancellationRequested) LoaderMessage = Loc.T("new_loaderError", e.Message);
        }
        finally
        {
            if (_loaderCts == cts) IsLoadingLoaders = false;
        }
    }

    void FilterLoaderVersions()
    {
        var selected = SelectedLoaderVersion;
        var search = LoaderSearch.Trim();
        LoaderVersions.Clear();
        foreach (var v in _allLoaderVersions)
        {
            if (search.Length > 0 && !v.Display.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            LoaderVersions.Add(v);
        }
        if (selected != null && LoaderVersions.Contains(selected)) SelectedLoaderVersion = selected;
    }

    public NewInstanceResult BuildResult()
    {
        if (IsImportPage)
            return new NewInstanceResult(new InstanceConfig { Name = Name.Trim(), Group = Group.Trim() }, ImportPath);
        if (ActiveBrowser is { SelectedProject: { } project, SelectedFile: { } file })
            return new NewInstanceResult(new InstanceConfig { Name = Name.Trim(), Group = Group.Trim() }, null, project.Project, file);
        return new NewInstanceResult(BuildConfig());
    }

    public InstanceConfig BuildConfig() => new()
    {
        Name = Name.Trim(),
        Group = Group.Trim(),
        MinecraftVersion = SelectedVersion!.Id,
        Loader = Loader,
        LoaderVersion = Loader == LoaderType.Vanilla ? null : SelectedLoaderVersion?.Id
    };
}
