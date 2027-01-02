using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Content;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public enum FolderKind
{
    Mods,
    Packs,
    Worlds,
    Screenshots
}

public partial class FileEntryViewModel : ViewModelBase
{
    const string DisabledSuffix = ".disabled";
    readonly bool _canToggle;
    bool _initializing = true;

    public FileEntryViewModel(string path, bool isDirectory, bool canToggle, string fallbackIcon)
    {
        FullPath = path;
        IsDirectory = isDirectory;
        _canToggle = canToggle;
        FallbackIcon = fallbackIcon;
        _isEnabled = !path.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase);
        var info = isDirectory ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path);
        Modified = info.LastWriteTime;
        Size = isDirectory ? 0 : ((FileInfo)info).Length;
        _title = Name;
        _initializing = false;
    }

    public string FullPath { get; private set; }
    public bool IsDirectory { get; }
    public bool CanToggle => _canToggle;
    public DateTime Modified { get; }
    public long Size { get; set; }
    public string FallbackIcon { get; }
    public string? Sha1 { get; set; }

    public string Name
    {
        get
        {
            var name = Path.GetFileName(FullPath);
            return name.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase) ? name[..^DisabledSuffix.Length] : name;
        }
    }

    public string SizeText => IsDirectory && Size == 0 ? Loc.T("files_folder") : FileSize.Text(Size);

    public string ModifiedText => Modified.ToString("dd.MM.yyyy HH:mm");

    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasIcon))] private Bitmap? _icon;
    [ObservableProperty] private string _title;
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private string? _tip;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateText))] private ContentFile? _update;
    [ObservableProperty] private bool _updating;

    public bool HasIcon => Icon != null;
    public bool HasUpdate => Update != null;
    public string UpdateText => Update == null ? "" : Loc.T("mods_updateTo", Update.DisplayName);

    public void RefreshSize() => OnPropertyChanged(nameof(SizeText));

    partial void OnIsEnabledChanged(bool value)
    {
        if (_initializing || !_canToggle) return;
        var dir = Path.GetDirectoryName(FullPath)!;
        var target = Path.Combine(dir, value ? Name : Name + DisabledSuffix);
        try
        {
            if (IsDirectory) Directory.Move(FullPath, target);
            else File.Move(FullPath, target);
            FullPath = target;
        }
        catch (Exception e)
        {
            _ = Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        OnPropertyChanged(nameof(Name));
    }
}

public partial class FolderPageViewModel : PageViewModel
{
    static readonly ConcurrentDictionary<string, object> MetaCache = new();
    readonly InstanceViewModel _instance;
    readonly string _folder;
    FileSystemWatcher? _watcher;
    CancellationTokenSource? _metaCts;
    bool _updatesChecked;

    public FolderPageViewModel(InstanceViewModel instance, InstancePage kind, string titleKey, string iconKey, string folder, FolderKind folderKind, ContentKind? downloadKind = null)
        : base(kind, titleKey, iconKey)
    {
        _instance = instance;
        _folder = folder;
        FolderKind = folderKind;
        DownloadKind = downloadKind;
    }

    public InstanceViewModel Instance => _instance;
    public ContentKind? DownloadKind { get; }
    public bool CanDownload => DownloadKind != null && !(DownloadKind == ContentKind.Mod && _instance.Config.Loader == Core.Loaders.LoaderType.Vanilla);

    public FolderKind FolderKind { get; }
    public bool CanToggle => FolderKind is FolderKind.Mods or FolderKind.Packs;
    public bool IsMods => FolderKind == FolderKind.Mods;
    public bool IsWorlds => FolderKind == FolderKind.Worlds;
    public bool IsScreenshots => FolderKind == FolderKind.Screenshots;
    public bool IsList => !IsScreenshots;
    public string FolderPath => _instance.Instance.Subfolder(_folder);
    public ObservableCollection<FileEntryViewModel> Items { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanBackup))] private FileEntryViewModel? _selectedItem;
    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanUpdateAll))] private int _updateCount;
    [ObservableProperty] private bool _checkingUpdates;

    public bool HasSelection => SelectedItem != null;
    public bool CanUpdateAll => UpdateCount > 0;

    partial void OnFilterChanged(string value) => Refresh();

    public override void OnShown()
    {
        Refresh();
        EnsureWatcher();
        if (IsMods && !_updatesChecked && _instance.Config.Loader != Core.Loaders.LoaderType.Vanilla)
        {
            _updatesChecked = true;
            _ = CheckUpdates();
        }
    }

    public override void OnClosed()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    void EnsureWatcher()
    {
        if (_watcher != null) return;
        try
        {
            _watcher = new FileSystemWatcher(FolderPath) { IncludeSubdirectories = false, EnableRaisingEvents = true };
            FileSystemEventHandler handler = (_, _) => Dispatcher.UIThread.Post(Refresh);
            _watcher.Created += handler;
            _watcher.Deleted += handler;
            _watcher.Renamed += (_, _) => Dispatcher.UIThread.Post(Refresh);
        }
        catch (ArgumentException)
        {
        }
    }

    [RelayCommand]
    public void Refresh()
    {
        var dir = FolderPath;
        var selectedPath = SelectedItem?.FullPath;
        var updates = Items.Where(i => i.Update != null).ToDictionary(i => i.FullPath, i => i.Update);
        Items.Clear();
        var entries = new List<FileEntryViewModel>();
        var icon = IconKind;
        if (FolderKind is FolderKind.Worlds or FolderKind.Packs)
            entries.AddRange(Directory.GetDirectories(dir).Where(d => !Path.GetFileName(d).StartsWith(".restore-", StringComparison.Ordinal)).Select(d => new FileEntryViewModel(d, true, CanToggle && FolderKind != FolderKind.Worlds, icon)));
        if (FolderKind != FolderKind.Worlds)
            entries.AddRange(Directory.GetFiles(dir)
                .Where(f => !f.EndsWith(".part") && !f.EndsWith(".tmp") && (FolderKind != FolderKind.Screenshots || IsImage(f)) && !(FolderKind == FolderKind.Mods && Core.Bridge.TealMod.IsManaged(f)))
                .Select(f => new FileEntryViewModel(f, false, CanToggle, icon)));

        var filter = Filter.Trim();
        var sorted = FolderKind is FolderKind.Screenshots or FolderKind.Worlds
            ? entries.OrderByDescending(e => e.Modified)
            : entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);
        foreach (var e in sorted)
        {
            if (filter.Length > 0 && !e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (updates.TryGetValue(e.FullPath, out var u)) e.Update = u;
            Items.Add(e);
        }
        SelectedItem = Items.FirstOrDefault(i => i.FullPath == selectedPath);
        UpdateCount = Items.Count(i => i.HasUpdate);
        Summary = CanToggle
            ? Loc.T("files_summaryToggle", Items.Count, Items.Count(i => i.IsEnabled))
            : Loc.T("files_summary", Items.Count);
        LoadMeta(Items.ToList());
    }

    static bool IsImage(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);

    void LoadMeta(List<FileEntryViewModel> items)
    {
        _metaCts?.Cancel();
        var cts = _metaCts = new CancellationTokenSource();
        var kind = FolderKind;
        _ = Task.Run(() =>
        {
            foreach (var item in items)
            {
                if (cts.IsCancellationRequested) return;
                try
                {
                    ApplyMeta(item, kind);
                }
                catch (Exception)
                {
                }
            }
        });
    }

    static void ApplyMeta(FileEntryViewModel item, FolderKind kind)
    {
        var key = $"{kind}|{item.FullPath}|{item.Modified.Ticks}";
        switch (kind)
        {
            case FolderKind.Screenshots:
            {
                var bitmap = MetaCache.GetOrAdd(key, _ =>
                {
                    using var s = File.OpenRead(item.FullPath);
                    return Bitmap.DecodeToWidth(s, 320, BitmapInterpolationMode.MediumQuality);
                }) as Bitmap;
                Dispatcher.UIThread.Post(() =>
                {
                    item.Icon = bitmap;
                    item.Subtitle = item.ModifiedText;
                });
                break;
            }
            case FolderKind.Worlds:
            {
                var world = LocalContent.ReadWorld(item.FullPath);
                var iconPath = Path.Combine(item.FullPath, "icon.png");
                var bitmap = File.Exists(iconPath) ? Decode(File.ReadAllBytes(iconPath), 64) : null;
                Dispatcher.UIThread.Post(() =>
                {
                    item.Icon = bitmap;
                    if (world != null)
                    {
                        item.Title = world.Name;
                        var mode = world.Hardcore ? Loc.T("world_hardcore") : Loc.T("world_mode" + world.GameType);
                        item.Subtitle = string.Join("  •  ", new[] { item.Name, mode, world.Version }.Where(x => !string.IsNullOrEmpty(x)));
                        item.Detail = world.LastPlayed is { } lp ? Loc.T("world_lastPlayed", lp.ToString("dd.MM.yyyy HH:mm")) : "";
                    }
                    else item.Subtitle = Loc.T("world_noLevel");
                });
                var size = LocalContent.DirectorySize(item.FullPath);
                Dispatcher.UIThread.Post(() =>
                {
                    item.Size = size;
                    item.RefreshSize();
                });
                break;
            }
            case FolderKind.Mods:
            {
                if (item.IsDirectory) break;
                var meta = MetaCache.GetOrAdd(key, _ => LocalContent.ReadMod(item.FullPath)) as LocalMeta;
                var bitmap = meta?.Icon is { } bytes ? MetaCache.GetOrAdd(key + "|icon", _ => Decode(bytes, 64)!) as Bitmap : null;
                Dispatcher.UIThread.Post(() =>
                {
                    if (bitmap != null) item.Icon = bitmap;
                    if (!string.IsNullOrWhiteSpace(meta?.Name)) item.Title = meta.Name!;
                    item.Subtitle = string.Join("  •  ", new[] { meta?.Version, item.Name }.Where(x => !string.IsNullOrEmpty(x)));
                    item.Detail = meta?.Authors ?? "";
                    item.Tip = meta?.Description;
                });
                break;
            }
            case FolderKind.Packs:
            {
                var meta = MetaCache.GetOrAdd(key, _ => LocalContent.ReadPack(item.FullPath)) as LocalMeta;
                var bitmap = meta?.Icon is { } bytes ? MetaCache.GetOrAdd(key + "|icon", _ => Decode(bytes, 64)!) as Bitmap : null;
                Dispatcher.UIThread.Post(() =>
                {
                    if (bitmap != null) item.Icon = bitmap;
                    item.Subtitle = meta?.Description ?? "";
                });
                break;
            }
        }
    }

    static Bitmap? Decode(byte[] bytes, int width)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            return Bitmap.DecodeToWidth(ms, width, BitmapInterpolationMode.None);
        }
        catch (Exception)
        {
            return null;
        }
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (CheckingUpdates) return;
        CheckingUpdates = true;
        UpdateStatus = Loc.T("mods_checking");
        try
        {
            var items = Items.Where(i => !i.IsDirectory).ToList();
            var c = _instance.Config;
            var (updates, projects) = await Task.Run(async () =>
            {
                foreach (var i in items) i.Sha1 ??= Net.Sha1Of(i.FullPath);
                var hashes = items.Select(i => i.Sha1!).Distinct().ToList();
                var latest = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
                var current = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
                foreach (var chunk in hashes.Chunk(200))
                {
                    foreach (var (h, f) in await ModrinthSource.Instance.LatestBySha1Async(chunk, c.Loader.ToString().ToLowerInvariant(), c.MinecraftVersion, CancellationToken.None)) latest[h] = f;
                    foreach (var (h, f) in await ModrinthSource.Instance.LookupBySha1Async(chunk, CancellationToken.None)) current[h] = f;
                }
                var needIcons = items.Where(i => i.Icon == null && current.ContainsKey(i.Sha1!)).Select(i => current[i.Sha1!].ProjectId).Distinct().ToList();
                var icons = new Dictionary<string, Bitmap>();
                foreach (var chunk in needIcons.Chunk(100))
                    foreach (var (id, p) in await ModrinthSource.Instance.ProjectsAsync(chunk, CancellationToken.None))
                    {
                        if (p.IconUrl == null) continue;
                        try
                        {
                            var bytes = await Net.Client.GetByteArrayAsync(p.IconUrl);
                            if (Decode(bytes, 64) is { } bmp) icons[id] = bmp;
                        }
                        catch (Exception)
                        {
                        }
                    }
                var result = new Dictionary<FileEntryViewModel, ContentFile>();
                foreach (var i in items)
                    if (latest.TryGetValue(i.Sha1!, out var f) && !string.Equals(f.Sha1, i.Sha1, StringComparison.OrdinalIgnoreCase) && f.IsDownloadable)
                        result[i] = f;
                var iconMap = items.Where(i => current.TryGetValue(i.Sha1!, out var cf) && icons.ContainsKey(cf.ProjectId)).ToDictionary(i => i, i => icons[current[i.Sha1!].ProjectId]);
                return (result, iconMap);
            });
            foreach (var (item, bmp) in projects) item.Icon ??= bmp;
            foreach (var item in items) item.Update = updates.GetValueOrDefault(item);
            UpdateCount = updates.Count;
            UpdateStatus = updates.Count > 0 ? Loc.T("mods_updatesFound", updates.Count) : Loc.T("mods_upToDate");
        }
        catch (Exception e)
        {
            UpdateStatus = Loc.T("mods_checkFailed", e.Message);
        }
        finally
        {
            CheckingUpdates = false;
        }
    }

    [RelayCommand]
    private async Task UpdateItem(FileEntryViewModel? item)
    {
        if (item?.Update is not { } update || item.Updating) return;
        if (!SafePaths.IsPlainFileName(update.FileName)) return;
        item.Updating = true;
        try
        {
            var target = Path.Combine(FolderPath, update.FileName + (item.IsEnabled ? "" : ".disabled"));
            await Net.DownloadFileAsync(new DownloadItem(update.Url!, target, update.Sha1, update.Size));
            if (!string.Equals(target, item.FullPath, StringComparison.OrdinalIgnoreCase)) File.Delete(item.FullPath);
            item.Update = null;
            UpdateCount = Items.Count(i => i.HasUpdate);
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        finally
        {
            item.Updating = false;
        }
        Refresh();
    }

    [RelayCommand]
    private async Task UpdateAll()
    {
        foreach (var item in Items.Where(i => i.HasUpdate).ToList()) await UpdateItem(item);
        UpdateStatus = Loc.T("mods_upToDate");
    }

    [RelayCommand]
    private async Task PlayWorld()
    {
        if (SelectedItem is not { } item) return;
        if (_instance.IsBusy) return;
        await _instance.Main.LaunchAsync(_instance, joinWorld: Path.GetFileName(item.FullPath));
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanBackup))] private bool _backingUp;

    public bool CanBackup => HasSelection && !BackingUp;

    [RelayCommand]
    private Task BackupWorld() => SelectedItem is not { } item ? Task.CompletedTask : WorldWorkAsync(() =>
    {
        var path = Core.Instances.WorldBackups.Create(_instance.Instance.GameDir, item.FullPath);
        return Loc.T("world_backupDone", FileSize.Text(new FileInfo(path).Length));
    });

    [RelayCommand]
    private async Task RestoreWorld()
    {
        if (SelectedItem is not { } item) return;
        var gameDir = _instance.Instance.GameDir;
        var backups = Core.Instances.WorldBackups.Of(gameDir, Path.GetFileName(item.FullPath));
        if (backups.Count == 0)
        {
            await Dialogs.Info(Loc.T("world_restore"), Loc.T("world_noBackups", item.Title));
            return;
        }
        var pick = await Dialogs.Pick(Loc.T("world_restore"), Loc.T("world_restoreText", item.Title),
            backups.Select(b => $"{b.Time:dd.MM.yyyy HH:mm}, {FileSize.Text(b.Size)}{(b.Auto ? ", " + Loc.T("world_backupAuto") : "")}").ToList(), Loc.T("world_restoreButton"));
        if (pick < 0) return;
        await WorldWorkAsync(() =>
        {
            Core.Instances.WorldBackups.Restore(gameDir, backups[pick]);
            return Loc.T("world_restoreDone");
        });
    }

    async Task WorldWorkAsync(Func<string> work)
    {
        if (BackingUp) return;
        if (_instance.IsRunning)
        {
            await Dialogs.Info(Loc.T("common_error"), Loc.T("error_instanceRunning"));
            return;
        }
        BackingUp = true;
        UpdateStatus = Loc.T("world_backupWorking");
        try
        {
            UpdateStatus = await Task.Run(work);
        }
        catch (Exception e)
        {
            UpdateStatus = "";
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        finally
        {
            BackingUp = false;
        }
        Refresh();
    }

    [RelayCommand]
    private async Task CopyWorld()
    {
        if (SelectedItem is not { } item) return;
        var name = await Dialogs.Prompt(Loc.T("world_copyTitle"), Loc.T("world_copyName"), Path.GetFileName(item.FullPath) + " - copy");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!SafePaths.IsPlainFileName(name.Trim()))
        {
            await Dialogs.Error(Loc.T("common_error"), Loc.T("security_badFileName", name.Trim()));
            return;
        }
        var target = Path.Combine(FolderPath, name.Trim());
        if (Directory.Exists(target))
        {
            await Dialogs.Error(Loc.T("common_error"), Loc.T("files_exists", name));
            return;
        }
        try
        {
            await Task.Run(() => CopyDirectory(item.FullPath, target));
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        Refresh();
    }

    [RelayCommand]
    private async Task RenameItem()
    {
        if (SelectedItem is not { } item) return;
        var ext = item.IsDirectory ? "" : Path.GetExtension(item.Name);
        var name = await Dialogs.Prompt(Loc.T("files_renameTitle"), Loc.T("files_renameName"), Path.GetFileNameWithoutExtension(item.Name));
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!SafePaths.IsPlainFileName(name.Trim() + ext))
        {
            await Dialogs.Error(Loc.T("common_error"), Loc.T("security_badFileName", name.Trim()));
            return;
        }
        var target = Path.Combine(FolderPath, name.Trim() + ext + (item.IsEnabled ? "" : ".disabled"));
        try
        {
            if (item.IsDirectory) Directory.Move(item.FullPath, target);
            else File.Move(item.FullPath, target);
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        Refresh();
    }

    [RelayCommand] private void OpenFolder() => Dialogs.OpenPath(FolderPath);

    [RelayCommand]
    private void OpenItem()
    {
        if (SelectedItem == null) return;
        if (SelectedItem.IsDirectory) Dialogs.OpenPath(SelectedItem.FullPath);
        else Dialogs.OpenFile(SelectedItem.FullPath);
    }

    [RelayCommand]
    private async Task DeleteItem()
    {
        var item = SelectedItem;
        if (item == null) return;
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("files_deleteText", item.Title))) return;
        try
        {
            if (OperatingSystem.IsWindows()) Core.RecycleBin.Send(item.FullPath);
            else if (item.IsDirectory) Directory.Delete(item.FullPath, true);
            else File.Delete(item.FullPath);
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        Refresh();
    }

    public void AddFiles(IEnumerable<string> paths)
    {
        var target = FolderPath;
        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path))
                {
                    if (FolderKind == FolderKind.Worlds && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        Core.Instances.WorldBackups.Unpack(path, target, MainWindowViewModel.FreeName(target, Path.GetFileNameWithoutExtension(path)));
                    else
                        File.Copy(path, Path.Combine(target, Path.GetFileName(path)), true);
                }
                else if (Directory.Exists(path))
                {
                    CopyDirectory(path, Path.Combine(target, Path.GetFileName(path)));
                }
            }
            catch (Exception e)
            {
                _ = Dialogs.Error(Loc.T("common_error"), e.Message);
            }
        }
        Refresh();
    }

    static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            if (Path.GetFileName(file) == "session.lock") continue;
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        }
        foreach (var dir in Directory.GetDirectories(source)) CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
