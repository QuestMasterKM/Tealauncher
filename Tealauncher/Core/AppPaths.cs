namespace Tealauncher.Core;

public static class AppPaths
{
    public static string Root { get; } = ResolveRoot();
    public static string Libraries => Path.Combine(Root, "libraries");
    public static string Assets => Path.Combine(Root, "assets");
    public static string Versions => Path.Combine(Root, "versions");
    public static string Runtimes => Path.Combine(Root, "runtimes");
    public static string Instances => Path.Combine(Root, "instances");
    public static string Cache => Path.Combine(Root, "cache");
    public static string AccountsFile => Path.Combine(Root, "accounts.json");
    public static string SettingsFile => Path.Combine(Root, "settings.json");

    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"));

    static string ResolveRoot()
    {
        if (IsPortable) return Path.Combine(AppContext.BaseDirectory, "data");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tealauncher");
    }

    public static void EnsureCreated()
    {
        foreach (var dir in new[] { Root, Libraries, Assets, Versions, Runtimes, Instances, Cache })
            Directory.CreateDirectory(dir);
    }

    public static string Library(string relativePath) =>
        SafePaths.Combine(Libraries, relativePath) ?? throw new InvalidDataException("Unsafe library path: " + relativePath);
}
