using System.Text.Json.Nodes;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Import;

public sealed class PrismInstance
{
    public required string Dir { get; init; }
    public required string FolderName { get; init; }
    public required string Name { get; init; }
    public string Group { get; init; } = "";
    public string? MinecraftVersion { get; init; }
    public LoaderType Loader { get; init; }
    public string? LoaderVersion { get; init; }
    public string? GameDir { get; init; }
    public string? IconFile { get; init; }
    public string IconKind { get; init; } = "grass";
    public required InstanceConfig Template { get; init; }
    public List<string> Problems { get; } = [];
}

public static class PrismImporter
{
    static readonly Dictionary<string, string> BuiltInIcons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["grass"] = "grass", ["default"] = "grass", ["dirt"] = "dirt", ["stone"] = "stone", ["planks"] = "planks",
        ["chest"] = "chest", ["diamond"] = "diamond", ["tnt"] = "tnt", ["gold"] = "diamond", ["iron"] = "stone",
        ["netherstar"] = "diamond", ["enderpearl"] = "obsidian", ["skeleton"] = "stone", ["creeper"] = "grass"
    };

    public static IEnumerable<string> CandidateRoots()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var path in new[]
        {
            Path.Combine(appData, "PrismLauncher"),
            Path.Combine(local, "PrismLauncher"),
            Path.Combine(home, ".local", "share", "PrismLauncher"),
            Path.Combine(home, "Library", "Application Support", "PrismLauncher"),
            Path.Combine(appData, "MultiMC"),
            Path.Combine(appData, "PolyMC")
        })
        {
            if (Directory.Exists(Path.Combine(path, "instances"))) yield return path;
        }
    }

    public static string? DefaultRoot => CandidateRoots().FirstOrDefault();

    public static List<PrismInstance> Scan(string root)
    {
        var instancesDir = Directory.Exists(Path.Combine(root, "instances")) ? Path.Combine(root, "instances") : root;
        var launcherRoot = Directory.Exists(Path.Combine(root, "instances")) ? root : Path.GetDirectoryName(root) ?? root;
        var groups = ReadGroups(Path.Combine(instancesDir, "instgroups.json"));
        var result = new List<PrismInstance>();
        if (!Directory.Exists(instancesDir)) return result;
        foreach (var dir in Directory.GetDirectories(instancesDir))
        {
            var cfgPath = Path.Combine(dir, "instance.cfg");
            if (!File.Exists(cfgPath)) continue;
            try
            {
                result.Add(Read(dir, launcherRoot, ReadCfg(cfgPath), groups));
            }
            catch (Exception)
            {
            }
        }
        return result.OrderBy(r => r.Group == "" ? 0 : 1).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static PrismInstance Read(string dir, string launcherRoot, Dictionary<string, string> cfg, Dictionary<string, string> groups)
    {
        var folder = Path.GetFileName(dir);
        string? mc = null;
        var loader = LoaderType.Vanilla;
        string? loaderVersion = null;
        var problems = new List<string>();

        var packPath = Path.Combine(dir, "mmc-pack.json");
        if (File.Exists(packPath))
        {
            var pack = JsonNode.Parse(File.ReadAllText(packPath));
            foreach (var component in pack.Arr("components") ?? [])
            {
                var uid = component.Str("uid");
                var version = component.Str("version");
                switch (uid)
                {
                    case "net.minecraft": mc = version; break;
                    case "net.minecraftforge": loader = LoaderType.Forge; loaderVersion = version; break;
                    case "net.neoforged": loader = LoaderType.NeoForge; loaderVersion = version; break;
                    case "net.fabricmc.fabric-loader": loader = LoaderType.Fabric; loaderVersion = version; break;
                    case "org.quiltmc.quilt-loader": loader = LoaderType.Quilt; loaderVersion = version; break;
                    case "org.lwjgl" or "org.lwjgl3" or "net.fabricmc.intermediary" or "org.quiltmc.hashed" or null: break;
                    case "com.mumfrey.liteloader": problems.Add(Loc.T("prism_liteloader")); break;
                    default: problems.Add(Loc.T("prism_component", uid)); break;
                }
            }
        }
        else
        {
            mc = cfg.GetValueOrDefault("IntendedVersion");
        }
        if (mc == null) problems.Add(Loc.T("prism_noVersion"));
        if (Directory.Exists(Path.Combine(dir, "jarmods")) && Directory.EnumerateFileSystemEntries(Path.Combine(dir, "jarmods")).Any())
            problems.Add(Loc.T("prism_jarmods"));

        if (mc != null && loaderVersion != null)
        {
            if (loader == LoaderType.Forge && !loaderVersion.StartsWith(mc + "-", StringComparison.Ordinal)) loaderVersion = mc + "-" + loaderVersion;
            if (loader == LoaderType.NeoForge && mc == "1.20.1" && !loaderVersion.StartsWith("1.20.1-", StringComparison.Ordinal)) loaderVersion = "1.20.1-" + loaderVersion;
        }

        string? gameDir = null;
        foreach (var name in new[] { "minecraft", ".minecraft" })
        {
            var candidate = Path.Combine(dir, name);
            if (Directory.Exists(candidate)) { gameDir = candidate; break; }
        }

        var iconKey = cfg.GetValueOrDefault("iconKey") ?? "";
        string? iconFile = null;
        var iconKind = "grass";
        if (BuiltInIcons.TryGetValue(iconKey, out var kind) || iconKey == "")
        {
            iconKind = kind ?? "grass";
            iconFile = FindImage(dir, "icon");
        }
        else
        {
            iconFile = FindImage(Path.Combine(launcherRoot, "icons"), iconKey) ?? FindImage(dir, iconKey) ?? FindImage(dir, "icon");
        }
        if (iconFile != null) iconKind = "custom";

        var config = new InstanceConfig
        {
            Name = cfg.GetValueOrDefault("name") is { Length: > 0 } n ? n : folder,
            Group = groups.GetValueOrDefault(folder, ""),
            MinecraftVersion = mc ?? "",
            Loader = loader,
            LoaderVersion = loaderVersion,
            Notes = cfg.GetValueOrDefault("notes") ?? "",
            TotalPlaySeconds = ParseLong(cfg.GetValueOrDefault("totalTimePlayed")),
            LastSessionSeconds = ParseLong(cfg.GetValueOrDefault("lastTimePlayed")),
            Icon = iconKind,
            ImportedFrom = dir
        };
        var lastLaunch = ParseLong(cfg.GetValueOrDefault("lastLaunchTime"));
        if (lastLaunch > 0) config.LastPlayed = DateTimeOffset.FromUnixTimeMilliseconds(lastLaunch);
        if (IsTrue(cfg, "OverrideMemory"))
        {
            var max = (int)ParseLong(cfg.GetValueOrDefault("MaxMemAlloc"));
            var min = (int)ParseLong(cfg.GetValueOrDefault("MinMemAlloc"));
            if (max > 0) config.MaxMemory = max;
            if (min > 0) config.MinMemory = Math.Min(min, max > 0 ? max : min);
        }
        if (IsTrue(cfg, "OverrideJavaArgs") && cfg.GetValueOrDefault("JvmArgs") is { Length: > 0 } jvm) config.JvmArgs = jvm;
        if (IsTrue(cfg, "OverrideWindow"))
        {
            var w = (int)ParseLong(cfg.GetValueOrDefault("MinecraftWinWidth"));
            var h = (int)ParseLong(cfg.GetValueOrDefault("MinecraftWinHeight"));
            if (w > 0 && h > 0)
            {
                config.WindowWidth = w;
                config.WindowHeight = h;
            }
        }

        var instance = new PrismInstance
        {
            Dir = dir,
            FolderName = folder,
            Name = config.Name,
            Group = config.Group,
            MinecraftVersion = mc,
            Loader = loader,
            LoaderVersion = loaderVersion,
            GameDir = gameDir,
            IconFile = iconFile,
            IconKind = iconKind,
            Template = config
        };
        instance.Problems.AddRange(problems);
        return instance;
    }

    public static async Task ResolveLoaderVersionAsync(PrismInstance p, InstanceConfig config, CancellationToken ct)
    {
        if (p.Loader != LoaderType.Forge || p.MinecraftVersion == null || p.LoaderVersion == null) return;
        try
        {
            var versions = await LoaderCatalog.GetVersionsAsync(LoaderType.Forge, p.MinecraftVersion, ct);
            if (versions.Any(v => v.Id == p.LoaderVersion)) return;
            var match = versions.FirstOrDefault(v => v.Id.StartsWith(p.LoaderVersion + "-", StringComparison.Ordinal));
            if (match != null) config.LoaderVersion = match.Id;
        }
        catch (Exception)
        {
        }
    }

    public static async Task<Instance> ImportAsync(PrismInstance p, IProgressSink sink, CancellationToken ct)
    {
        var config = Clone(p.Template);
        await ResolveLoaderVersionAsync(p, config, ct);
        var instance = InstanceStore.Create(config);
        try
        {
            if (p.GameDir != null) await CopyTreeAsync(p.GameDir, instance.GameDir, sink, ct);
            if (p.IconFile != null) File.Copy(p.IconFile, instance.IconPath, true);
            instance.Save();
            return instance;
        }
        catch
        {
            try
            {
                Directory.Delete(instance.Dir, true);
            }
            catch (IOException)
            {
            }
            throw;
        }
    }

    static async Task CopyTreeAsync(string source, string target, IProgressSink sink, CancellationToken ct)
    {
        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).ToList();
        long total = 0;
        foreach (var f in files)
        {
            try { total += new FileInfo(f).Length; } catch (IOException) { }
        }
        long done = 0;
        var buffer = new byte[1 << 20];
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(source, file);
            var dst = Path.Combine(target, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            try
            {
                await using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                await using (var output = File.Create(dst))
                {
                    int read;
                    while ((read = await input.ReadAsync(buffer, ct)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), ct);
                        done += read;
                        if (total > 0) sink.Progress((double)done / total);
                    }
                }
                File.SetLastWriteTimeUtc(dst, File.GetLastWriteTimeUtc(file));
            }
            catch (IOException e)
            {
                sink.Log(rel + ": " + e.Message);
            }
            catch (UnauthorizedAccessException e)
            {
                sink.Log(rel + ": " + e.Message);
            }
        }
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
    }

    public static long DirectorySize(string? path, CancellationToken ct)
    {
        if (path == null || !Directory.Exists(path)) return 0;
        long size = 0;
        try
        {
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                ct.ThrowIfCancellationRequested();
                size += file.Length;
            }
        }
        catch (IOException)
        {
        }
        return size;
    }

    static InstanceConfig Clone(InstanceConfig c) =>
        System.Text.Json.JsonSerializer.Deserialize<InstanceConfig>(System.Text.Json.JsonSerializer.Serialize(c, JsonUtil.Options), JsonUtil.Options)!;

    static string? FindImage(string dir, string name)
    {
        if (!Directory.Exists(dir)) return null;
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ico" })
        {
            var path = Path.Combine(dir, name + ext);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    static bool IsTrue(Dictionary<string, string> cfg, string key) => string.Equals(cfg.GetValueOrDefault(key), "true", StringComparison.OrdinalIgnoreCase);

    static long ParseLong(string? s) => long.TryParse(s, out var v) ? v : 0;

    static Dictionary<string, string> ReadGroups(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return map;
        try
        {
            foreach (var (group, value) in JsonNode.Parse(File.ReadAllText(path)).Obj("groups") ?? new JsonObject())
                foreach (var inst in value.Arr("instances") ?? [])
                    if (inst?.GetValue<string>() is { } name) map[name] = group;
        }
        catch (Exception)
        {
        }
        return map;
    }

    public static Dictionary<string, string> ReadCfg(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var section = "";
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1];
                continue;
            }
            if (section is not ("" or "General")) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            result[line[..eq].Trim()] = Unescape(line[(eq + 1)..].Trim());
        }
        return result;
    }

    static string Unescape(string value)
    {
        if (value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"')) value = value[1..^1];
        var sb = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length)
            {
                var next = value[++i];
                sb.Append(next switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => next });
            }
            else
            {
                sb.Append(value[i]);
            }
        }
        return sb.ToString();
    }
}
