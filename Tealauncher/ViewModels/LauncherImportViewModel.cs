using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Import;
using Tealauncher.Core.Loaders;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class ForeignItemViewModel : ViewModelBase
{
    public ForeignItemViewModel(ForeignInstance source, bool alreadyImported)
    {
        Source = source;
        AlreadyImported = alreadyImported;
    }

    public ForeignInstance Source { get; }
    public bool AlreadyImported { get; }
    public string Name => Source.Name;
    public string Group => Source.Group;
    public string Launcher => Source.Launcher;
    public string IconKind => Source.IconKind;
    public string? IconPath => Source.IconFile;
    public string? Badge => Source.Loader == LoaderType.Vanilla ? null : Source.Loader.ToString();
    public string VersionText => Source.Loader == LoaderType.Vanilla
        ? Source.MinecraftVersion ?? "?"
        : $"{Source.MinecraftVersion} • {LoaderNames.Display(Source.Loader)} {Source.LoaderVersion?.Replace(Source.MinecraftVersion + "-", "")}";
    public string ProblemsText => string.Join("; ", Source.Problems);
    public bool HasProblems => Source.Problems.Count > 0;

    public void MarkUnknownVersion()
    {
        Source.Problems.Add(Loc.T("prism_unknownVersion", Source.MinecraftVersion));
        IsChecked = false;
        OnPropertyChanged(nameof(ProblemsText));
        OnPropertyChanged(nameof(HasProblems));
    }

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private long _size = -1;

    public string SizeText => Size < 0 ? "…" : FileSize.Text(Size);

    partial void OnSizeChanged(long value) => OnPropertyChanged(nameof(SizeText));
}

public sealed record ImportSource(string? Name, int Count)
{
    public string Title => $"{Name ?? Loc.T("import_all")} ({Count})";
}

public partial class LauncherImportViewModel : ViewModelBase
{
    readonly MainWindowViewModel _main;
    CancellationTokenSource? _sizeCts;
    CancellationTokenSource? _importCts;

    public LauncherImportViewModel(MainWindowViewModel main)
    {
        _main = main;
        _ = ScanAsync();
    }

    public ObservableCollection<ForeignItemViewModel> Items { get; } = [];
    public ObservableCollection<ForeignItemViewModel> Visible { get; } = [];
    public ObservableCollection<ImportSource> Sources { get; } = [];

    [ObservableProperty] private ImportSource? _selectedSource;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isImporting;
    [ObservableProperty] private string _selectionText = "";

    public bool NotImporting => !IsImporting;

    partial void OnIsImportingChanged(bool value) => OnPropertyChanged(nameof(NotImporting));

    partial void OnSelectedSourceChanged(ImportSource? value)
    {
        Visible.Clear();
        foreach (var item in Items.Where(i => value?.Name == null || i.Launcher == value.Name)) Visible.Add(item);
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        Status = Loc.T("import_scanning");
        try
        {
            var found = await Task.Run(() => LauncherFinder.Find().SelectMany(LauncherFinder.Scan).Concat(_folders.SelectMany(LauncherFinder.ScanFolder)).DistinctBy(i => i.Dir, StringComparer.OrdinalIgnoreCase).ToList());
            Show(found);
        }
        finally
        {
            IsScanning = false;
        }
    }

    readonly List<string> _folders = [];

    public async Task AddFolderAsync(string path)
    {
        var found = await Task.Run(() => LauncherFinder.ScanFolder(path));
        if (found.Count == 0)
        {
            await Dialogs.Info(Loc.T("import_title"), Loc.T("import_folderEmpty", path));
            return;
        }
        _folders.Add(path);
        await ScanAsync();
        SelectedSource = Sources.FirstOrDefault(s => s.Name == found[0].Launcher) ?? SelectedSource;
    }

    void Show(List<ForeignInstance> found)
    {
        _sizeCts?.Cancel();
        foreach (var item in Items) item.PropertyChanged -= OnItemChanged;
        Items.Clear();
        var imported = _main.Instances.Select(i => i.Config.ImportedFrom).Where(p => p != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in found)
        {
            var item = new ForeignItemViewModel(p, imported.Contains(p.Dir));
            item.PropertyChanged += OnItemChanged;
            Items.Add(item);
        }
        var selected = SelectedSource?.Name;
        Sources.Clear();
        Sources.Add(new ImportSource(null, Items.Count));
        foreach (var group in Items.GroupBy(i => i.Launcher)) Sources.Add(new ImportSource(group.Key, group.Count()));
        SelectedSource = Sources.FirstOrDefault(s => s.Name == selected) ?? Sources[0];
        Status = Items.Count == 0 ? Loc.T("import_notFound") : Loc.T("prism_found", Items.Count);
        UpdateSelection();
        _ = CheckVersionsAsync();
        _ = ComputeSizesAsync();
    }

    async Task CheckVersionsAsync()
    {
        try
        {
            var known = (await Core.Minecraft.VersionManifest.GetAsync()).Select(v => v.Id).ToHashSet();
            foreach (var item in Items.Where(i => i.Source.MinecraftVersion is { } v && !known.Contains(v)))
                item.MarkUnknownVersion();
        }
        catch (Exception)
        {
        }
    }

    void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ForeignItemViewModel.IsChecked) or nameof(ForeignItemViewModel.Size)) UpdateSelection();
    }

    async Task ComputeSizesAsync()
    {
        var cts = new CancellationTokenSource();
        _sizeCts = cts;
        foreach (var item in Items.ToList())
        {
            try
            {
                var size = await Task.Run(() => ForeignImport.Size(item.Source, cts.Token), cts.Token);
                if (cts.IsCancellationRequested) return;
                item.Size = size;
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    void UpdateSelection()
    {
        var selected = Items.Where(i => i.IsChecked).ToList();
        var known = selected.Where(i => i.Size >= 0).Sum(i => i.Size);
        var pending = selected.Any(i => i.Size < 0);
        long free = -1;
        try
        {
            free = new DriveInfo(Path.GetPathRoot(AppPaths.Root)!).AvailableFreeSpace;
        }
        catch (Exception)
        {
        }
        _fits = free < 0 || known < free;
        SelectionText = Loc.T("prism_selection", selected.Count, FileSize.Text(known) + (pending ? "+" : ""), free >= 0 ? FileSize.Text(free) : "?") + (_fits ? "" : " " + Loc.T("import_noSpace"));
        ImportCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand] private void SelectAll() { foreach (var i in Visible) i.IsChecked = i.Source.MinecraftVersion != null; }
    [RelayCommand] private void SelectNone() { foreach (var i in Visible) i.IsChecked = false; }

    bool _fits = true;

    bool CanImport() => !IsImporting && _fits && Items.Any(i => i.IsChecked);

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task Import()
    {
        var selected = Items.Where(i => i.IsChecked).ToList();
        if (selected.Count == 0) return;
        IsImporting = true;
        ImportCommand.NotifyCanExecuteChanged();
        var cts = new CancellationTokenSource();
        _importCts = cts;
        var done = new List<string>();
        var failed = new List<string>();
        try
        {
            for (var index = 0; index < selected.Count; index++)
            {
                var item = selected[index];
                Status = Loc.T("prism_copying", item.Name, index + 1, selected.Count);
                var sink = new Sink(this, index, selected.Count);
                try
                {
                    await Task.Run(() => ForeignImport.ImportAsync(item.Source, sink, cts.Token), cts.Token);
                    done.Add(item.Name);
                    item.IsChecked = false;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception e)
                {
                    failed.Add(item.Name + ": " + e.Message);
                }
            }
        }
        finally
        {
            IsImporting = false;
            _importCts = null;
            Progress = 0;
            _main.ReloadInstancesCommand.Execute(null);
            ImportCommand.NotifyCanExecuteChanged();
        }
        Status = cts.IsCancellationRequested ? Loc.T("prism_cancelled", done.Count) : Loc.T("prism_done", done.Count);
        var report = Loc.T("prism_done", done.Count);
        if (failed.Count > 0) report += "\n\n" + Loc.T("prism_failed") + "\n" + string.Join("\n", failed);
        await Dialogs.Info(Loc.T("import_title"), report);
        await ScanAsync();
    }

    [RelayCommand] private void Cancel() => _importCts?.Cancel();

    sealed class Sink(LauncherImportViewModel vm, int index, int count) : IProgressSink
    {
        int _scheduled;
        double _fraction;

        public void Status(string text) { }
        public void Log(string line) { }

        public void Progress(double fraction)
        {
            _fraction = fraction;
            if (Interlocked.Exchange(ref _scheduled, 1) == 1) return;
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref _scheduled, 0);
                vm.Progress = (index + Math.Clamp(_fraction, 0, 1)) / count * 100;
            }, DispatcherPriority.Background);
        }
    }
}
