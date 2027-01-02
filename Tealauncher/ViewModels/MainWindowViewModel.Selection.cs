using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;
using Tealauncher.Services;
using Tealauncher.Views;

namespace Tealauncher.ViewModels;

public partial class ArchivedInstanceViewModel : ViewModelBase
{
    public ArchivedInstanceViewModel(MainWindowViewModel main, ArchivedInstance archived)
    {
        Main = main;
        Archived = archived;
    }

    public MainWindowViewModel Main { get; }
    public ArchivedInstance Archived { get; }
    public string Name => Archived.Info.Name;
    public string IconKind => Archived.Info.Icon;
    public string IconImagePath => Archived.IconPath;
    public string? LoaderBadge => Archived.Info.Loader == LoaderType.Vanilla ? null : Archived.Info.Loader.ToString();
    public string VersionText => Archived.Info.Loader == LoaderType.Vanilla
        ? $"{Archived.Info.MinecraftVersion} • {SizeText}"
        : $"{Archived.Info.MinecraftVersion} • {LoaderNames.Display(Archived.Info.Loader)} • {SizeText}";
    string SizeText => Archived.Info.Size >= 1024L * 1024 * 1024
        ? $"{Archived.Info.Size / 1024.0 / 1024 / 1024:0.0} GB"
        : $"{Math.Max(1, Archived.Info.Size / 1024 / 1024)} MB";

    [RelayCommand] private Task Restore() => Main.RestoreArchivedAsync(this);
    [RelayCommand] private Task Delete() => Main.DeleteArchivedAsync(this);
}

public partial class InstanceGroupViewModel
{
    [ObservableProperty] private bool _isDropTarget;
    public bool IsEmpty => Items.Count == 0;
    public bool IsFolder => !string.IsNullOrEmpty(Key);

    [ObservableProperty] private bool _hasMatches = true;
    public bool ShowHeader { get; init; } = true;

    public bool IsOpen
    {
        get => !ShowHeader || IsExpanded;
        set
        {
            if (ShowHeader) IsExpanded = value;
        }
    }
}

public partial class MainWindowViewModel
{
    bool _keepSelection;
    InstanceViewModel? _anchor;

    public ObservableCollection<ArchivedInstanceViewModel> Archived { get; } = [];
    public bool HasArchived => Archived.Count > 0;
    public string ArchiveTitle => Loc.T("archive_group", Archived.Count);
    bool _archiveHooked;

    [ObservableProperty] private bool _isArchiveExpanded;
    [ObservableProperty] private bool _isArchiveDropTarget;
    [ObservableProperty] private string _packSearch = "";
    [ObservableProperty] private bool _nothingFound;

    partial void OnPackSearchChanged(string value) => ApplyPackSearch();

    void ApplyPackSearch()
    {
        var text = PackSearch?.Trim() ?? "";
        foreach (var i in _instances)
            i.IsMatch = text.Length == 0 || i.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) || i.ShortVersion.Contains(text, StringComparison.CurrentCultureIgnoreCase);
        foreach (var g in Groups) g.HasMatches = text.Length == 0 || g.Items.Any(i => i.IsMatch);
        NothingFound = text.Length > 0 && _instances.Count > 0 && !_instances.Any(i => i.IsMatch);
    }

    public List<InstanceViewModel> SelectedItems => _instances.Where(i => i.IsSelected).ToList();
    public int SelectedCount => _instances.Count(i => i.IsSelected);

    public IReadOnlyList<string> AllGroupNames =>
        GroupNames.Concat(LauncherSettings.Current.Folders).Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase).ToList();

    void LoadArchived()
    {
        if (!_archiveHooked)
        {
            _archiveHooked = true;
            Archived.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(HasArchived));
                OnPropertyChanged(nameof(ArchiveTitle));
            };
            Loc.Instance.LanguageChanged += () => OnPropertyChanged(nameof(ArchiveTitle));
        }
        Archived.Clear();
        foreach (var a in InstanceArchive.LoadAll().OrderBy(a => a.Info.Name, StringComparer.CurrentCultureIgnoreCase))
            Archived.Add(new ArchivedInstanceViewModel(this, a));
        OnPropertyChanged(nameof(HasArchived));
    }

    void ApplySelection(InstanceViewModel? oldValue, InstanceViewModel? newValue)
    {
        if (!_keepSelection)
        {
            foreach (var i in _instances)
                if (i != newValue) i.IsSelected = false;
            _anchor = newValue;
        }
        if (newValue != null) newValue.IsSelected = true;
        OnPropertyChanged(nameof(SelectedCount));
    }

    void SetPrimary(InstanceViewModel? vm)
    {
        _keepSelection = true;
        try
        {
            Selected = vm;
        }
        finally
        {
            _keepSelection = false;
        }
    }

    public void SelectOnly(InstanceViewModel vm)
    {
        if (Selected == vm)
        {
            foreach (var i in _instances) i.IsSelected = i == vm;
            _anchor = vm;
            OnPropertyChanged(nameof(SelectedCount));
            return;
        }
        Selected = vm;
    }

    public void ToggleSelect(InstanceViewModel vm)
    {
        if (vm.IsSelected && SelectedCount > 1)
        {
            vm.IsSelected = false;
            if (Selected == vm) SetPrimary(_instances.FirstOrDefault(i => i.IsSelected));
        }
        else if (!vm.IsSelected)
        {
            vm.IsSelected = true;
            SetPrimary(vm);
        }
        _anchor = vm;
        OnPropertyChanged(nameof(SelectedCount));
    }

    public void SelectRange(IReadOnlyList<InstanceViewModel> order, InstanceViewModel vm, bool add)
    {
        var from = _anchor != null ? IndexOf(order, _anchor) : -1;
        var to = IndexOf(order, vm);
        if (from < 0 || to < 0)
        {
            SelectOnly(vm);
            return;
        }
        var anchor = _anchor;
        var (a, b) = from <= to ? (from, to) : (to, from);
        var range = order.Skip(a).Take(b - a + 1).ToHashSet();
        foreach (var i in _instances)
            if (range.Contains(i)) i.IsSelected = true;
            else if (!add) i.IsSelected = false;
        SetPrimary(vm);
        _anchor = anchor;
        OnPropertyChanged(nameof(SelectedCount));
    }

    static int IndexOf(IReadOnlyList<InstanceViewModel> list, InstanceViewModel vm)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == vm) return i;
        return -1;
    }

    public void SetSelection(IEnumerable<InstanceViewModel> items, bool add, IReadOnlySet<InstanceViewModel>? keep = null)
    {
        var set = items.ToHashSet();
        foreach (var i in _instances)
            i.IsSelected = set.Contains(i) || (add && keep != null && keep.Contains(i));
        var primary = Selected != null && Selected.IsSelected ? Selected : _instances.FirstOrDefault(i => i.IsSelected);
        SetPrimary(primary);
        if (primary != null) primary.IsSelected = true;
        OnPropertyChanged(nameof(SelectedCount));
    }

    public void ClearSelection()
    {
        foreach (var i in _instances) i.IsSelected = false;
        SetPrimary(null);
        OnPropertyChanged(nameof(SelectedCount));
    }

    public void SelectAll()
    {
        foreach (var i in _instances) i.IsSelected = true;
        if (Selected == null) SetPrimary(InstanceList.FirstOrDefault());
        OnPropertyChanged(nameof(SelectedCount));
    }

    public async Task AddInstanceToGroupAsync(string? group)
    {
        var vm = new NewInstanceViewModel(AllGroupNames);
        if (!string.IsNullOrEmpty(group)) vm.Group = group;
        var window = new NewInstanceWindow { DataContext = vm };
        var result = await window.ShowDialog<NewInstanceResult?>(App.MainWindow!);
        if (result == null) return;
        if (result.ModpackArchive != null || result.ModpackFile != null)
        {
            await CreateFromModpackAsync(result);
            return;
        }
        Select(AddInstance(InstanceStore.Create(result.Config)));
    }

    public async Task<string?> CreateFolderAsync()
    {
        var name = await Dialogs.Prompt(Loc.T("folder_newTitle"), Loc.T("folder_name"), "");
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        var existing = AllGroupNames.FirstOrDefault(g => string.Equals(g, name, StringComparison.CurrentCultureIgnoreCase));
        if (existing != null) return existing;
        LauncherSettings.Current.Folders.Add(name);
        LauncherSettings.Current.CollapsedGroups.Remove(name);
        LauncherSettings.Save();
        RebuildGroups();
        return name;
    }

    public static string FriendsFolder => LauncherSettings.Current.FriendsFolder ?? Loc.T("sync_group");

    public async Task RenameFolderAsync(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var name = await Dialogs.Prompt(Loc.T("folder_renameTitle"), Loc.T("folder_name"), key);
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == key) return;
        name = name.Trim();
        foreach (var i in _instances.Where(i => i.Config.Group == key))
        {
            i.Config.Group = name;
            i.Instance.Save();
            i.Refresh();
        }
        var folders = LauncherSettings.Current.Folders;
        if (folders.Remove(key) && !folders.Contains(name)) folders.Add(name);
        if (LauncherSettings.Current.CollapsedGroups.Remove(key)) LauncherSettings.Current.CollapsedGroups.Add(name);
        if (key == FriendsFolder) LauncherSettings.Current.FriendsFolder = name;
        LauncherSettings.Save();
        RebuildGroups();
    }

    public async Task DeleteFolderAsync(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var members = _instances.Where(i => i.Config.Group == key).ToList();
        if (members.Count > 0 && !await Dialogs.Confirm(Loc.T("folder_deleteTitle"), Loc.T("folder_deleteText", key, members.Count))) return;
        foreach (var i in members)
        {
            i.Config.Group = "";
            i.Instance.Save();
            i.Refresh();
        }
        LauncherSettings.Current.Folders.Remove(key);
        LauncherSettings.Current.CollapsedGroups.Remove(key);
        LauncherSettings.Save();
        RebuildGroups();
    }

    public void MoveToGroup(IReadOnlyCollection<InstanceViewModel> items, string group)
    {
        if (items.Count == 0) return;
        var keep = items.ToList();
        foreach (var i in keep)
        {
            if (i.Config.Group == group) continue;
            i.Config.Group = group;
            i.Instance.Save();
            i.Refresh();
        }
        if (!string.IsNullOrEmpty(group) && LauncherSettings.Current.CollapsedGroups.Remove(group)) LauncherSettings.Save();
        RebuildGroups();
        SetSelection(keep, false);
    }

    public async Task MoveToNewFolderAsync(IReadOnlyCollection<InstanceViewModel> items)
    {
        var name = await CreateFolderAsync();
        if (name != null) MoveToGroup(items, name);
    }

    public async Task DeleteManyAsync(IReadOnlyCollection<InstanceViewModel> items)
    {
        if (items.Count == 0) return;
        if (items.Count == 1)
        {
            await DeleteAsync(items.First());
            return;
        }
        if (items.Any(i => i.IsBusy))
        {
            await Dialogs.Info(Loc.T("common_error"), Loc.T("error_instanceRunning"));
            return;
        }
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("dialog_deleteMany", items.Count, Names(items)))) return;
        var errors = new List<string>();
        foreach (var vm in items.ToList())
        {
            try
            {
                if (_windows.TryGetValue(vm, out var w)) w.Close();
                InstanceStore.Delete(vm.Instance);
                _instances.Remove(vm);
                if (Selected == vm) SetPrimary(null);
            }
            catch (Exception e)
            {
                errors.Add($"{vm.Name}: {e.Message}");
            }
        }
        RebuildGroups();
        if (errors.Count > 0) await Dialogs.Error(Loc.T("common_error"), string.Join("\n", errors));
    }

    public async Task ArchiveManyAsync(IReadOnlyCollection<InstanceViewModel> items)
    {
        if (items.Count == 0) return;
        if (items.Any(i => i.IsBusy))
        {
            await Dialogs.Info(Loc.T("common_error"), Loc.T("error_instanceRunning"));
            return;
        }
        if (!await Dialogs.Confirm(Loc.T("archive_title"), Loc.T("archive_confirm", items.Count, Names(items)))) return;
        var errors = new List<string>();
        IsBusy = true;
        try
        {
            var n = 0;
            foreach (var vm in items.ToList())
            {
                n++;
                StatusText = Loc.T("archive_status", vm.Name, n, items.Count);
                if (_windows.TryGetValue(vm, out var w)) w.Close();
                var progress = new Progress<double>(p => Progress = p * 100);
                try
                {
                    var archived = await Task.Run(() => InstanceArchive.Archive(vm.Instance, progress));
                    _instances.Remove(vm);
                    if (Selected == vm) SetPrimary(null);
                    Archived.Add(new ArchivedInstanceViewModel(this, archived));
                }
                catch (Exception e)
                {
                    errors.Add($"{vm.Name}: {e.Message}");
                }
            }
        }
        finally
        {
            IsBusy = false;
            StatusText = "";
            Progress = 0;
        }
        SortArchived();
        RebuildGroups();
        if (errors.Count > 0) await Dialogs.Error(Loc.T("common_error"), string.Join("\n", errors));
    }

    public async Task RestoreArchivedAsync(ArchivedInstanceViewModel item)
    {
        if (IsBusy) return;
        if (!await Dialogs.Confirm(Loc.T("archive_restoreTitle"), Loc.T("archive_restoreText", item.Name))) return;
        IsBusy = true;
        StatusText = Loc.T("archive_restoring", item.Name);
        try
        {
            var progress = new Progress<double>(p => Progress = p * 100);
            var instance = await Task.Run(() => InstanceArchive.Restore(item.Archived, progress));
            Archived.Remove(item);
            OnPropertyChanged(nameof(HasArchived));
            var vm = new InstanceViewModel(this, instance);
            _instances.Add(vm);
            RebuildGroups();
            Select(vm);
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        finally
        {
            IsBusy = false;
            StatusText = "";
            Progress = 0;
        }
    }

    public async Task DeleteArchivedAsync(ArchivedInstanceViewModel item)
    {
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("archive_deleteText", item.Name))) return;
        try
        {
            InstanceArchive.Delete(item.Archived);
            Archived.Remove(item);
            OnPropertyChanged(nameof(HasArchived));
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
    }

    void SortArchived()
    {
        var sorted = Archived.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Archived.Clear();
        foreach (var a in sorted) Archived.Add(a);
        if (sorted.Count > 0) IsArchiveExpanded = true;
        OnPropertyChanged(nameof(HasArchived));
    }

    static string Names(IEnumerable<InstanceViewModel> items)
    {
        var list = items.Select(i => "• " + i.Name).ToList();
        return list.Count > 10 ? string.Join("\n", list.Take(10)) + "\n…" : string.Join("\n", list);
    }

    List<InstanceViewModel> ActionTargets() =>
        Selected != null && Selected.IsSelected && SelectedCount > 1 ? SelectedItems : Selected != null ? [Selected] : [];

    [RelayCommand] private Task ArchiveSelected() => ArchiveManyAsync(ActionTargets());
    [RelayCommand] private Task CreateFolder() => CreateFolderAsync();
}
