using System.Globalization;
using System.Text.Json;
using Tealauncher.Core.Instances;

namespace Tealauncher.Core;

public static class PlayLog
{
    const int KeepDays = 14;

    static readonly object Gate = new();

    static string FilePath => Path.Combine(AppPaths.Root, "playtime.json");

    static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    static Dictionary<string, long> Load(IEnumerable<InstanceConfig> configs)
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(FilePath)) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
        var days = new Dictionary<string, long>();
        foreach (var config in configs)
        {
            if (config.LastPlayed is not { } last) continue;
            var key = Key(last.LocalDateTime);
            days[key] = days.GetValueOrDefault(key) + config.LastSessionSeconds;
        }
        return days;
    }

    public static void Add(IReadOnlyList<InstanceConfig> before, long seconds)
    {
        lock (Gate)
        {
            var days = Load(before);
            var today = Key(DateTime.Today);
            days[today] = days.GetValueOrDefault(today) + seconds;
            var oldest = Key(DateTime.Today.AddDays(-KeepDays));
            foreach (var stale in days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList()) days.Remove(stale);
            try
            {
                File.WriteAllText(FilePath, JsonSerializer.Serialize(days));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public static long WeekSeconds(IEnumerable<InstanceConfig> configs)
    {
        lock (Gate)
        {
            var days = Load(configs);
            return Enumerable.Range(0, 7).Sum(i => days.GetValueOrDefault(Key(DateTime.Today.AddDays(-i))));
        }
    }
}
