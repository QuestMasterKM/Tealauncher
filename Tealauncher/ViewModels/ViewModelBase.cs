using CommunityToolkit.Mvvm.ComponentModel;

namespace Tealauncher.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
}

public static class TimeText
{
    public static string Duration(long seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        var hours = (long)t.TotalHours;
        return hours > 0 ? Loc.T("time_hm", hours, t.Minutes) : Loc.T("time_m", t.Minutes);
    }
}
