using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Layout;
using CommunityToolkit.Mvvm.ComponentModel;
using Tealauncher.Core;

namespace Tealauncher.ViewModels;

public partial class ChatLineViewModel : ViewModelBase
{
    const double PictureWidth = 380;
    const double PictureHeight = 300;

    public ChatLineViewModel(SocialViewModel social, JsonObject m)
    {
        Id = m.Long("id");
        From = m.Str("from") ?? "";
        IsMine = From.Equals(social.MyName, StringComparison.OrdinalIgnoreCase);
        Text = m.Str("body") ?? m.Str("text") ?? "";
        Time = DateTimeOffset.FromUnixTimeSeconds(m.Long("created"));
        _read = m.Bool("read") == true;
        if (m["image"] is JsonObject image) Picture = new SharedPictureViewModel(social, image, PictureWidth, PictureHeight);
        if (m["pack"] is JsonObject pack) Pack = new SharedPackViewModel(social, pack, From);
        if (m["reply"] is JsonObject reply)
        {
            ReplyFrom = reply.Str("from");
            ReplyText = Describe(reply.Str("text") ?? "", reply.Bool("image") == true, reply.Str("pack"));
        }
    }

    public long Id { get; }
    public string From { get; }
    public string Text { get; }
    public DateTimeOffset Time { get; }
    public bool IsMine { get; }
    public SharedPictureViewModel? Picture { get; }
    public SharedPackViewModel? Pack { get; }
    public string? ReplyFrom { get; }
    public string? ReplyText { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDay))] private string? _dayText;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimeText))] private bool _read;

    public bool HasDay => DayText != null;
    public bool HasText => Text.Length > 0;
    public bool HasReply => ReplyFrom != null;
    public string Preview => Describe(Text, Picture != null, Pack?.Name);
    public string FullTimeText => Time.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public string TimeText => IsMine && Read ? Loc.T("chat_read", Time.ToLocalTime().ToString("HH:mm")) : Time.ToLocalTime().ToString("HH:mm");
    public HorizontalAlignment Alignment => IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    public Dock ReplySide => IsMine ? Dock.Left : Dock.Right;

    static string Describe(string text, bool picture, string? pack) =>
        text.Length > 0 ? text : pack != null ? Loc.T("share_packNamed", pack) : picture ? Loc.T("share_picture") : "";
}
