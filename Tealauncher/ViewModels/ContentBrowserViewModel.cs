using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Content;
using Tealauncher.Core.Loaders;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class ProjectItemViewModel : ViewModelBase
{
    public ProjectItemViewModel(ContentProject project, bool installed)
    {
        Project = project;
        _isInstalled = installed;
        _ = LoadIconAsync();
    }

    public ContentProject Project { get; }
    public string Title => Project.Title;
    public string Description => Project.Description;
    public string Meta => string.IsNullOrEmpty(Project.Author)
        ? Loc.T("content_downloads", FormatCount(Project.Downloads))
        : Loc.T("content_byAuthor", Project.Author, FormatCount(Project.Downloads));

    [ObservableProperty] private Bitmap? _icon;
    [ObservableProperty] private bool _isInstalled;

    async Task LoadIconAsync() => Icon = await ImageCache.GetAsync(Project.IconUrl);

    static string FormatCount(long n) => n switch
    {
        >= 1_000_000 => $"{n / 1_000_000.0:0.#}M",
        >= 1_000 => $"{n / 1_000.0:0.#}K",
        _ => n.ToString()
    };
}

public partial class ContentBrowserViewModel : ViewModelBase
{
    readonly InstanceViewModel? _instance;
    CancellationTokenSource? _searchCts;
    CancellationTokenSource? _filesCts;
    HashSet<string> _installed = [];
    int _offset;

    public ContentBrowserViewModel(ContentKind kind, InstanceViewModel? instance, ContentSourceType source = ContentSourceType.Modrinth, bool fixedSource = false)
    {
        Kind = kind;
        _instance = instance;
        _source = source;
        FixedSource = fixedSource;
        _ = SearchAsync();
    }

    public ContentKind Kind { get; }
    public bool FixedSource { get; }
    public bool ShowSourceTabs => !FixedSource;
    public bool IsModpackMode => Kind == ContentKind.Modpack;
    public bool CanInstall => !IsModpackMode;
    public ObservableCollection<ProjectItemViewModel> Results { get; } = [];
    public ObservableCollection<ContentFile> Files { get; } = [];

    string? GameVersion => _instance != null && OnlyCompatible ? _instance.Config.MinecraftVersion : null;
    LoaderType Loader => _instance?.Config.Loader ?? LoaderType.Vanilla;
    IContentSource SourceImpl => Source == ContentSourceType.CurseForge ? CurseForgeSource.Instance : ModrinthSource.Instance;

    public string Title => Loc.T("content_title_" + Kind.ToString().ToLowerInvariant(), _instance?.Name ?? "");
    public string CompatibleText => _instance == null ? "" : Loc.T("content_onlyFor", _instance.VersionText);
    public bool ShowCompatibleToggle => _instance != null && Kind != ContentKind.Mod;
    public bool IsModrinth { get => Source == ContentSourceType.Modrinth; set { if (value) Source = ContentSourceType.Modrinth; } }
    public bool IsCurseForge { get => Source == ContentSourceType.CurseForge; set { if (value) Source = ContentSourceType.CurseForge; } }
    public bool SourceUnavailable => !SourceImpl.IsAvailable;
    public bool HasSelection => SelectedProject != null;

    [ObservableProperty] private ContentSourceType _source;
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _onlyCompatible = true;
    [ObservableProperty] private ProjectItemViewModel? _selectedProject;
    [ObservableProperty] private ContentFile? _selectedFile;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private bool _isLoadingFiles;
    [ObservableProperty] private bool _canLoadMore;
    [ObservableProperty] private bool _isInstalling;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _filesMessage = "";

    public bool SelectedFileBlocked => SelectedFile is { IsDownloadable: false };
    public string InstallButtonText => SelectedProject?.IsInstalled == true ? Loc.T("content_reinstall") : Loc.T("content_install");

    partial void OnSourceChanged(ContentSourceType value)
    {
        OnPropertyChanged(nameof(IsModrinth));
        OnPropertyChanged(nameof(IsCurseForge));
        OnPropertyChanged(nameof(SourceUnavailable));
        _ = SearchAsync();
    }

    partial void OnQueryChanged(string value) => _ = DebouncedSearchAsync();
    partial void OnOnlyCompatibleChanged(bool value) => _ = SearchAsync();

    partial void OnSelectedProjectChanged(ProjectItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(InstallButtonText));
        _ = LoadFilesAsync();
    }

    partial void OnSelectedFileChanged(ContentFile? value) => OnPropertyChanged(nameof(SelectedFileBlocked));

    async Task DebouncedSearchAsync()
    {
        var snapshot = Query;
        await Task.Delay(400);
        if (snapshot == Query) await SearchAsync();
    }

    [RelayCommand]
    private Task Search() => SearchAsync();

    async Task SearchAsync()
    {
        _searchCts?.Cancel();
        Results.Clear();
        SelectedProject = null;
        _offset = 0;
        CanLoadMore = false;
        if (SourceUnavailable)
        {
            Status = "";
            return;
        }
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        if (_instance != null)
        {
            try
            {
                _installed = await Task.Run(() => ContentInstaller.InstalledProjectIdsAsync(_instance.Instance, Source, Kind, cts.Token));
            }
            catch (Exception)
            {
                _installed = [];
            }
        }
        await LoadPageAsync(cts);
    }

    [RelayCommand]
    private async Task LoadMore()
    {
        if (_searchCts == null) return;
        await LoadPageAsync(_searchCts);
    }

    async Task LoadPageAsync(CancellationTokenSource cts)
    {
        IsSearching = true;
        Status = "";
        try
        {
            var query = new ContentQuery(Kind, Query.Trim(), Kind == ContentKind.Mod ? _instance?.Config.MinecraftVersion : GameVersion, Loader, _offset);
            var page = await Task.Run(() => SourceImpl.SearchAsync(query, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            foreach (var p in page) Results.Add(new ProjectItemViewModel(p, _installed.Contains(p.Id)));
            _offset += page.Count;
            CanLoadMore = page.Count >= query.Limit;
            if (Results.Count == 0) Status = Loc.T("content_nothingFound");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            if (!cts.IsCancellationRequested) Status = Loc.T("content_error", e.Message);
        }
        finally
        {
            if (_searchCts == cts) IsSearching = false;
        }
    }

    async Task LoadFilesAsync()
    {
        _filesCts?.Cancel();
        Files.Clear();
        SelectedFile = null;
        FilesMessage = "";
        var project = SelectedProject;
        if (project == null) return;
        var cts = new CancellationTokenSource();
        _filesCts = cts;
        IsLoadingFiles = true;
        try
        {
            var gameVersion = Kind == ContentKind.Mod ? _instance?.Config.MinecraftVersion : GameVersion;
            var files = await Task.Run(() => SourceImpl.GetFilesAsync(project.Project.Id, Kind, gameVersion, Loader, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            foreach (var f in files) Files.Add(f);
            SelectedFile = Files.FirstOrDefault(f => f.ReleaseType == "release" && f.IsDownloadable) ?? Files.FirstOrDefault();
            if (Files.Count == 0) FilesMessage = Loc.T("content_noFiles");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            if (!cts.IsCancellationRequested) FilesMessage = Loc.T("content_error", e.Message);
        }
        finally
        {
            if (_filesCts == cts) IsLoadingFiles = false;
        }
    }

    [RelayCommand] private void OpenPage() { if (SelectedProject != null) Dialogs.OpenUrl(SelectedProject.Project.PageUrl); }

    [RelayCommand]
    private async Task Install()
    {
        if (_instance == null || SelectedProject == null || SelectedFile == null || IsInstalling) return;
        var project = SelectedProject;
        var file = SelectedFile;
        if (!file.IsDownloadable)
        {
            await Dialogs.Info(Loc.T("content_blockedTitle"), Loc.T("content_blockedText", project.Title, project.Project.PageUrl));
            return;
        }
        IsInstalling = true;
        try
        {
            Status = Loc.T("content_checkingDeps");
            var plan = new List<PlannedInstall> { new(project.Project, file) };
            if (Kind == ContentKind.Mod)
            {
                var deps = await Task.Run(() => ContentInstaller.ResolveMissingDependenciesAsync(SourceImpl, _instance.Instance, Kind, file, CancellationToken.None));
                if (deps.Count > 0)
                {
                    var list = string.Join("\n", deps.Select(d => "• " + d.Project.Title + "  (" + d.File.DisplayName + ")"));
                    if (await Dialogs.Confirm(Loc.T("content_depsTitle"), Loc.T("content_depsText", project.Title, list)))
                        plan.AddRange(deps);
                }
            }

            var done = 0;
            var failed = new List<string>();
            foreach (var item in plan)
            {
                Status = Loc.T("content_installing", item.Project.Title, ++done, plan.Count);
                try
                {
                    await Task.Run(() => ContentInstaller.InstallAsync(_instance.Instance, Kind, item.Project, item.File, CancellationToken.None));
                    _installed.Add(item.Project.Id);
                    _instance.AppendLauncherLine(Loc.T("content_installedLog", item.Project.Title, item.File.FileName));
                }
                catch (Exception e)
                {
                    failed.Add(item.Project.Title + ": " + e.Message);
                }
            }
            foreach (var r in Results) r.IsInstalled = _installed.Contains(r.Project.Id);
            OnPropertyChanged(nameof(InstallButtonText));
            Status = failed.Count == 0 ? Loc.T("content_installedCount", plan.Count) : Loc.T("content_failedCount", failed.Count);
            if (failed.Count > 0) await Dialogs.Error(Loc.T("common_error"), string.Join("\n", failed));
        }
        catch (Exception e)
        {
            Status = Loc.T("content_error", e.Message);
        }
        finally
        {
            IsInstalling = false;
        }
    }
}
