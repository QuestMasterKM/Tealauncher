using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Tealauncher.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
}

public static class FileSize
{
    public static string Text(long bytes) => bytes switch
    {
        >= 1L << 30 => Loc.T("size_gb", (bytes / (double)(1L << 30)).ToString("0.##")),
        >= 1L << 20 => Loc.T("size_mb", (bytes / (double)(1L << 20)).ToString("0.#")),
        _ => Loc.T("size_kb", (bytes / 1024.0).ToString("0.#"))
    };

    public static string Of(long done, long total) =>
        total >= 1L << 20 ? Loc.T("size_of", (done / (double)(1L << 20)).ToString(total < 100L << 20 ? "0.0" : "0"), Text(total)) : Text(total);
}

public static class TimeText
{
    public static string Duration(long seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        var hours = (long)t.TotalHours;
        return hours > 0 ? Loc.T("time_hm", hours, t.Minutes) : Loc.T("time_m", t.Minutes);
    }

    public static string Short(long seconds) => seconds is 0 or >= 36000 || seconds >= 3600 && seconds % 3600 < 60 ? Loc.T("packs_hours", seconds / 3600) : Duration(seconds);

    static string Date(DateTime day) => day.ToString(day.Year == DateTime.Today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.GetCultureInfo(Loc.Instance.Language));

    public static string Day(DateTimeOffset time)
    {
        var day = time.ToLocalTime().Date;
        return day == DateTime.Today ? Loc.T("chat_today") : day == DateTime.Today.AddDays(-1) ? Loc.T("chat_yesterday") : Date(day);
    }

    public static string Moment(long seconds)
    {
        var time = DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime();
        var ago = DateTimeOffset.Now - time;
        var clock = time.ToString("HH:mm");
        if (ago.TotalMinutes < 1) return Loc.T("notif_justNow");
        if (ago.TotalMinutes < 60) return Loc.T("notif_minAgo", (int)ago.TotalMinutes);
        if (time.Date == DateTime.Today) return Loc.T("time_todayAt", clock);
        if (time.Date == DateTime.Today.AddDays(-1)) return Loc.T("notif_yesterday", clock);
        return Loc.T("time_dateAt", Date(time.Date), clock);
    }

    public static string Plural(string key, long count)
    {
        var tens = count % 100;
        var ones = count % 10;
        var form = Loc.Instance.Language == "en" ? count == 1 ? "one" : "many"
            : tens is >= 11 and <= 14 ? "many" : ones == 1 ? "one" : ones is >= 2 and <= 4 ? "few" : "many";
        return Loc.T(key + "_" + form);
    }
}
