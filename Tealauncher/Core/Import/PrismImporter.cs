using System.Text.Json.Nodes;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Import;

public static class PrismImporter
{
    static readonly Dictionary<string, string> BuiltInIcons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["grass"] = "grass", ["default"] = "dirt", ["dirt"] = "dirt", ["stone"] = "stone", ["planks"] = "planks",
        ["chest"] = "chest", ["diamond"] = "diamond", ["tnt"] = "tnt", ["gold"] = "diamond", ["iron"] = "stone",
        ["netherstar"] = "diamond", ["enderpearl"] = "obsidian", ["skeleton"] = "stone", ["creeper"] = "grass"
    };

    public static List<ForeignInstance> Scan(string root)
    {
        var instancesDir = InstancesDir(root) ?? root;
        var launcherRoot = InstancesDir(root) != null ? root : Path.GetDirectoryName(root) ?? root;
        var groups = ReadGroups(Path.Combine(instancesDir, "instgroups.json"));
        var result = new List<ForeignInstance>();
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

    static string? InstancesDir(string root)
    {
        foreach (var name in new[] { "prismlauncher.cfg", "multimc.cfg", "polymc.cfg" })
        {
            var cfg = Path.Combine(root, name);
            if (!File.Exists(cfg) || ReadCfg(cfg).GetValueOrDefault("InstanceDir") is not { Length: > 0 } dir) continue;
            var path = Path.Combine(root, dir);
            if (Directory.Exists(path)) return path;
        }
        var standard = Path.Combine(root, "instances");
        return Directory.Exists(standard) ? standard : null;
    }

    static ForeignInstance Read(string dir, string launcherRoot, Dictionary<string, string> cfg, Dictionary<string, string> groups)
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
            iconKind = kind ?? "dirt";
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

        var instance = new ForeignInstance
        {
            Dir = dir,
            Launcher = "Prism Launcher",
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

    public static string? FindImage(string dir, string name)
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
