using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Content;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class ExportPartViewModel(ExportPart part) : ViewModelBase
{
    public ExportPart Part { get; } = part;
    public string Name => Loc.T("export_part_" + Part.Id);
    public string SizeText => FileSize.Text(Part.Size);

    [ObservableProperty] private bool _isOn = part.Id is not ("saves" or "screenshots" or "options");
}

public partial class ExportViewModel : ViewModelBase, IProgressSink
{
    readonly InstanceViewModel _instance;
    CancellationTokenSource? _cts;
    int _scheduled;
    double _fraction;

    public ExportViewModel(InstanceViewModel instance)
    {
        _instance = instance;
        _ = LoadAsync();
    }

    public string InstanceName => _instance.Name;
    public string FileName => string.Join("_", InstanceName.Split(Path.GetInvalidFileNameChars())) + (ForOthers ? ".mrpack" : ".zip");

    [ObservableProperty] private IReadOnlyList<ExportPartViewModel> _parts = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ForFriend))] private bool _forOthers;
    [ObservableProperty] private string _total = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotWorking), nameof(CanExport))] private bool _isWorking;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsDone))] private string? _savedPath;

    public bool ForFriend
    {
        get => !ForOthers;
        set => ForOthers = !value;
    }

    public bool NotWorking => !IsWorking;
    public bool IsDone => SavedPath != null;
    public bool CanExport => NotWorking && Parts.Any(p => p.IsOn);

    async Task LoadAsync()
    {
        Status = Loc.T("export_counting");
        var parts = await Task.Run(() => ModpackExporter.Parts(_instance.Instance));
        Parts = parts.Select(p => new ExportPartViewModel(p)).ToList();
        foreach (var part in Parts) part.PropertyChanged += (_, _) => Recount();
        Status = Parts.Count == 0 ? Loc.T("export_empty") : "";
        Recount();
    }

    void Recount()
    {
        Total = Loc.T("export_total", FileSize.Text(Parts.Where(p => p.IsOn).Sum(p => p.Part.Size)));
        SavedPath = null;
        OnPropertyChanged(nameof(CanExport));
    }

    partial void OnForOthersChanged(bool value) => SavedPath = null;

    public async Task ExportAsync(string path)
    {
        if (!CanExport) return;
        var selected = Parts.Where(p => p.IsOn).Select(p => p.Part).ToList();
        IsWorking = true;
        SavedPath = null;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            var result = await Task.Run(() => ModpackExporter.ExportAsync(_instance.Instance, selected, ForOthers, path, this, token), token);
            SavedPath = path;
            Status = Loc.T("export_ready", FileSize.Text(new FileInfo(path).Length)) + (ForOthers ? " " + Loc.T("export_linked", result.Linked, result.Packed) : "");
        }
        catch (OperationCanceledException)
        {
            Status = Loc.T("export_cancelled");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Loc.T("export_failed", e.Message);
        }
        finally
        {
            IsWorking = false;
            ProgressValue = 0;
        }
    }

    [RelayCommand] private void Cancel() => _cts?.Cancel();
    [RelayCommand] private void Reveal() { if (SavedPath != null) Dialogs.RevealInFolder(SavedPath); }

    void IProgressSink.Status(string text) => Dispatcher.UIThread.Post(() => { if (IsWorking) Status = text; });
    void IProgressSink.Log(string line) { }

    void IProgressSink.Progress(double fraction)
    {
        _fraction = fraction;
        if (Interlocked.Exchange(ref _scheduled, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _scheduled, 0);
            if (IsWorking) ProgressValue = Math.Clamp(_fraction, 0, 1) * 100;
        }, DispatcherPriority.Background);
    }
}
