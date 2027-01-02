using System.Reflection;

namespace Tealauncher.Core;

public static class AppInfo
{
    public const string Name = "Tealauncher";
    public const string DiscordUrl = "https://discord.gg/EternalTea";
    public const string DiscordAppId = "1571275678261842063";
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.1.0";
    public static bool IsTest => Version.Contains('-');

    public static bool IsOlderThan(System.Version release)
    {
        var current = System.Version.Parse(Version.Split('-')[0]);
        return release > current || IsTest && release == current;
    }
}
