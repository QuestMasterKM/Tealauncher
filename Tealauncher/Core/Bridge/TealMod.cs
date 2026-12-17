using System.Reflection;
using System.Text.Json.Nodes;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Bridge;

public static class TealMod
{
    public const string FilePrefix = "tealauncher-friends-";

    sealed record Build(string File, string[] Loaders, string Min, string Max);

    static readonly Lazy<List<Build>> Builds = new(LoadIndex);

    static List<Build> LoadIndex()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TealMod/index.json");
        if (stream == null || JsonNode.Parse(stream) is not JsonArray arr) return [];
        return arr.OfType<JsonObject>()
            .Select(o => new Build(o.Str("file") ?? "", (o.Arr("loaders") ?? []).Select(l => l?.ToString() ?? "").ToArray(), o.Str("min") ?? "", o.Str("max") ?? ""))
            .Where(b => SafePaths.IsPlainFileName(b.File) && b.File.StartsWith(FilePrefix, StringComparison.Ordinal))
            .ToList();
    }

    public static bool IsManaged(string fileName) => Path.GetFileName(fileName).StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase);

    static Build? Find(InstanceConfig c)
    {
        if (c.Loader == LoaderType.Vanilla) return null;
        var loader = c.Loader.ToString().ToLowerInvariant();
        return Builds.Value.FirstOrDefault(b => b.Loaders.Contains(loader)
            && VersionComparer.Instance.Compare(c.MinecraftVersion, b.Min) >= 0
            && VersionComparer.Instance.Compare(c.MinecraftVersion, b.Max) <= 0);
    }

    public static bool IsSupported(InstanceConfig c) => Find(c) != null;

    public static bool Sync(Instance instance)
    {
        var mods = instance.Subfolder("mods");
        var build = instance.Config.TealModEnabled ? Find(instance.Config) : null;
        foreach (var existing in Directory.GetFiles(mods).Where(IsManaged))
        {
            if (build != null && Path.GetFileName(existing) == build.File) continue;
            try
            {
                File.Delete(existing);
            }
            catch (IOException)
            {
            }
        }
        if (build == null) return false;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TealMod/" + build.File);
        if (stream == null) return false;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var target = Path.Combine(mods, build.File);
        if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(ms.ToArray()))
            File.WriteAllBytes(target, ms.ToArray());
        return true;
    }
}
