using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Social;

namespace Tealauncher.ViewModels;

public partial class ReportViewModel(ReportsViewModel owner, JsonObject data) : ViewModelBase
{
    const double PictureWidth = 420;
    const double PictureHeight = 260;

    public string Kind { get; } = data.Str("kind") ?? "";
    public long Target { get; } = data.Long("target");
    public PenaltyViewModel Penalty { get; } = new(owner.Social, data.Str("user") ?? "");
    public string Header { get; } = Loc.T(data.Str("kind") == "post" ? "reports_post" : "reports_comment", data.Str("user") ?? "");
    public string Text { get; } = data.Str("text") ?? "";
    public bool HasText => Text.Length > 0;
    public SharedPictureViewModel? Picture { get; } = data["image"] is JsonObject image ? new SharedPictureViewModel(owner.Social, image, PictureWidth, PictureHeight) : null;
    public SharedPackViewModel? Pack { get; } = data["pack"] is JsonObject pack ? new SharedPackViewModel(owner.Social, pack, data.Str("user") ?? "") : null;
    public IReadOnlyList<string> Reasons { get; } = (data.Arr("reports") ?? []).OfType<JsonObject>()
        .Select(r => $"{r.Str("from")}: {r.Str("reason")} ({TimeText.Moment(r.Long("created"))})").ToList();

    [RelayCommand] private Task Delete() => owner.ResolveAsync(this, Kind == "post" ? SocialApi.PostPath(Target) : SocialApi.CommentPath(Target));
    [RelayCommand] private Task Dismiss() => owner.ResolveAsync(this, SocialApi.ReportsPath + "/" + Kind + "/" + Target);
}

public partial class ReportsViewModel : ViewModelBase
{
    public ReportsViewModel(SocialViewModel social)
    {
        Social = social;
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public SocialViewModel Social { get; }
    public ObservableCollection<ReportViewModel> Items { get; } = [];

    [ObservableProperty] private string _error = "";

    public bool IsEmpty => Items.Count == 0;

    [RelayCommand]
    public async Task Refresh()
    {
        if (Social.Token is not { } token) return;
        Error = "";
        try
        {
            var list = await SocialApi.ReportsAsync(token);
            Items.Clear();
            foreach (var report in list.OfType<JsonObject>()) Items.Add(new ReportViewModel(this, report));
        }
        catch (SocialException e)
        {
            Error = e.Message;
        }
    }

    public async Task ResolveAsync(ReportViewModel report, string path)
    {
        if (Social.Token is not { } token) return;
        Error = "";
        try
        {
            await SocialApi.DeleteAsync(token, path);
            Items.Remove(report);
        }
        catch (SocialException e)
        {
            if (e.Code == "not_found") Items.Remove(report);
            else Error = e.Message;
        }
    }
}
