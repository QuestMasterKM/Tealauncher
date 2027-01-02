using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Launch;

public static class GameOptions
{
    static readonly string[] Dropped = ["onboardAccessibility:", "skipMultiplayerWarning:", "joinedFirstServer:", "resourcePacks:", "incompatibleResourcePacks:", "lastServer:"];

    public static void Prepare(Instance target, IEnumerable<Instance> own, string language)
    {
        var path = Path.Combine(target.GameDir, "options.txt");
        if (File.Exists(path)) return;
        var source = own.Where(i => i.Dir != target.Dir && i.Config.LastPlayed != null && File.Exists(Path.Combine(i.GameDir, "options.txt"))
                && VersionComparer.Instance.Compare(i.Config.MinecraftVersion, target.Config.MinecraftVersion) <= 0)
            .OrderByDescending(i => i.Config.LastPlayed).FirstOrDefault();
        try
        {
            var lines = source == null
                ? [language == "ru" ? "lang:ru_ru" : "lang:en_us"]
                : File.ReadAllLines(Path.Combine(source.GameDir, "options.txt")).Where(l => !Dropped.Any(d => l.StartsWith(d, StringComparison.Ordinal))).ToList();
            Directory.CreateDirectory(target.GameDir);
            File.WriteAllLines(path, lines.Concat(["onboardAccessibility:false", "skipMultiplayerWarning:true", "joinedFirstServer:true"]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
