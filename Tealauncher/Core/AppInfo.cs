namespace Tealauncher.Core;

public static class AppInfo
{
    public const string Name = "Tealauncher";
    public const string DiscordUrl = "https://discord.gg/EternalTea";
    public const string DiscordAppId = "1571275678261842063";
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
}
