using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Import;

public sealed record FoundLauncher(string Name, string Root);

public static partial class LauncherFinder
{
    static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly string Documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    static readonly Func<string, string, List<ForeignInstance>>[] Readers =
        [ReadPrism, ReadCurseForge, ReadModrinth, ReadAtLauncher, ReadGdLauncher, ReadFtb, ReadXmcl, ReadTechnic, ReadMinecraft];

    static readonly string[] SkippedFolders =
        ["versions", "libraries", "assets", "runtime", "bin", "natives", "logs", "crash-reports", "staging", "downloads", "global", "quickPlay", "cache", "temp", "tmp", "instances", "profiles"];

    static readonly string[] KeptFiles = ["options.txt", "optionsof.txt", "optionsshaders.txt", "servers.dat", "hotbar.nbt"];

    static readonly string[] SkippedFiles = ["instance.json", "minecraftinstance.json", "profile.json", "manifest.json", "usercache.json", "config.json", "modpack.jar"];

    [GeneratedRegex(@"^(\d+\.\d+(\.\d+)?([-_ ].+)?|\d{2}w\d{2}[a-z]|[abc]\d.*|rd-.*)$")]
    private static partial Regex PlainVersion();

    public static List<FoundLauncher> Find()
    {
        var found = new List<FoundLauncher>();
        void Add(string name, params string?[] roots)
        {
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                if (found.All(f => !f.Root.Equals(full, StringComparison.OrdinalIgnoreCase))) found.Add(new FoundLauncher(name, full));
            }
        }

        var places = Places().ToList();
        foreach (var (name, folder) in new[]
        {
            ("Prism Launcher", "PrismLauncher"), ("MultiMC", "MultiMC"), ("PolyMC", "PolyMC"), ("PollyMC", "PollyMC"), ("UltimMC", "UltimMC"),
            ("ElyPrism", "ElyPrismLauncher"), ("Fjord Launcher", "FjordLauncher"), ("Freesm Launcher", "FreesmLauncher")
        })
            Add(name, places.Append(Path.Combine(Home, ".local", "share")).Append(Path.Combine(Home, "Library", "Application Support"))
                .Select(p => Path.Combine(p, folder)).Where(p => Directory.Exists(Path.Combine(p, "instances")) || File.Exists(Path.Combine(p, "prismlauncher.cfg"))).ToArray());
        Add("CurseForge", [Path.Combine(Home, "curseforge", "minecraft", "Instances"), Path.Combine(Documents, "Curse", "Minecraft", "Instances"),
            .. places.Select(p => Path.Combine(p, "curseforge", "minecraft", "Instances"))]);
        Add("Modrinth App", Path.Combine(Roaming, "ModrinthApp"), Path.Combine(Roaming, "com.modrinth.theseus"));
        Add("ATLauncher", [.. places.Select(p => Path.Combine(p, "ATLauncher", "instances"))]);
        Add("GDLauncher", Path.Combine(Roaming, "gdlauncher_carbon", "data", "instances"), Path.Combine(Roaming, "gdlauncher_next", "instances"));
        Add("FTB App", Path.Combine(Local, ".ftba", "instances"), Path.Combine(Home, ".ftba", "instances"));
        Add("X Minecraft Launcher", Path.Combine(Home, ".minecraftx", "instances"));
        Add("Technic", Path.Combine(Roaming, ".technic", "modpacks"));
        var standard = Path.Combine(Roaming, ".minecraft");
        var tlauncher = TLauncherFolder();
        Add(File.Exists(Path.Combine(standard, "TlauncherProfiles.json")) ? "Minecraft / TLauncher" : "Minecraft Launcher", standard);
        Add("TLauncher", tlauncher);
        return found;
    }

    static IEnumerable<string> Places()
    {
        yield return Roaming;
        yield return Local;
        yield return Path.Combine(Local, "Programs");
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Path.Combine(Home, "Downloads");
        yield return Documents;
        yield return Home;
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
            yield return drive.RootDirectory.FullName;
            yield return Path.Combine(drive.RootDirectory.FullName, "Games");
            yield return Path.Combine(drive.RootDirectory.FullName, "Minecraft");
        }
    }

    static string? TLauncherFolder()
    {
        var file = Path.Combine(Roaming, ".tlauncher", "tlauncher-2.0.properties");
        try
        {
            return File.Exists(file)
                ? File.ReadLines(file).FirstOrDefault(l => l.StartsWith("minecraft.gamedir=", StringComparison.Ordinal))?.Split('=', 2)[1].Trim().Replace("\\:", ":").Replace("\\\\", "\\")
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static List<ForeignInstance> Scan(FoundLauncher launcher)
    {
        foreach (var reader in Readers)
        {
            try
            {
                var list = reader(launcher.Root, launcher.Name);
                if (list.Count > 0) return list.OrderBy(i => i.Group == "" ? 0 : 1).ThenByDescending(i => i.Suggested).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            catch (Exception)
            {
            }
        }
        return [];
    }

    public static List<ForeignInstance> ScanFolder(string folder)
    {
        foreach (var name in new[] { "", "instances", "Instances", "modpacks", ".minecraft", Path.Combine("data", "instances"), Path.Combine("minecraft", "Instances") })
        {
            var path = Path.Combine(folder, name);
            if (Directory.Exists(path) && Scan(new FoundLauncher(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), path)) is { Count: > 0 } list) return list;
        }
        return [];
    }

    static List<ForeignInstance> ReadPrism(string root, string launcher) =>
        PrismImporter.Scan(root).Select(i => i.Launcher == launcher ? i : Renamed(i, launcher)).ToList();

    static ForeignInstance Renamed(ForeignInstance i, string launcher)
    {
        var copy = new ForeignInstance
        {
            Launcher = launcher, Dir = i.Dir, Name = i.Name, Group = i.Group, MinecraftVersion = i.MinecraftVersion, Loader = i.Loader, LoaderVersion = i.LoaderVersion,
            GameDir = i.GameDir, IconFile = i.IconFile, IconKind = i.IconKind, Template = i.Template
        };
        copy.Problems.AddRange(i.Problems);
        return copy;
    }

    static List<ForeignInstance> Each(string root, string file, Func<string, JsonObject, ForeignInstance?> read)
    {
        var result = new List<ForeignInstance>();
        foreach (var dir in Directory.GetDirectories(root))
        {
            var path = Path.Combine(dir, file);
            if (!File.Exists(path)) continue;
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject json && read(dir, json) is { } instance) result.Add(instance);
            }
            catch (Exception)
            {
            }
        }
        return result;
    }

    static ForeignInstance Make(string launcher, string dir, string gameDir, string? name, string? mc, LoaderType loader, string? loaderVersion,
        string? icon = null, string? group = null, bool suggested = true, bool shared = false, string? jvm = null, long memory = 0, long played = 0)
    {
        if (mc != null && loaderVersion != null)
        {
            if (loader == LoaderType.Forge && !loaderVersion.StartsWith(mc + "-", StringComparison.Ordinal)) loaderVersion = mc + "-" + loaderVersion;
            if (loader == LoaderType.NeoForge && mc == "1.20.1" && !loaderVersion.StartsWith("1.20.1-", StringComparison.Ordinal)) loaderVersion = "1.20.1-" + loaderVersion;
        }
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(dir);
        if (icon != null && !File.Exists(icon)) icon = null;
        var instance = new ForeignInstance
        {
            Launcher = launcher, Dir = dir, Name = name, Group = group ?? "", MinecraftVersion = mc, Loader = loader, LoaderVersion = loaderVersion,
            GameDir = gameDir, IconFile = icon, IconKind = icon != null ? "custom" : "grass", Suggested = suggested, Skip = shared ? SkipShared : SkipOwn,
            Template = new InstanceConfig
            {
                Name = name, Group = group ?? "", MinecraftVersion = mc ?? "", Loader = loader, LoaderVersion = loaderVersion, Icon = icon != null ? "custom" : "grass",
                ImportedFrom = dir, JvmArgs = string.IsNullOrWhiteSpace(jvm) ? null : jvm, MaxMemory = memory >= 512 ? (int)Math.Min(memory, 65536) : null, TotalPlaySeconds = Math.Max(0, played)
            }
        };
        if (mc == null) instance.Problems.Add(Loc.T("prism_noVersion"));
        return instance;
    }

    static bool SkipShared(string name, bool folder) =>
        folder ? name.StartsWith('.') || SkippedFolders.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("webcache", StringComparison.OrdinalIgnoreCase) || name.StartsWith("launcher", StringComparison.OrdinalIgnoreCase)
            : !KeptFiles.Contains(name, StringComparer.OrdinalIgnoreCase);

    static bool SkipOwn(string name, bool folder) =>
        folder ? name.StartsWith('.') || name is "logs" or "crash-reports" or "natives" or "bin" or "libraries" or "versions" or "assets"
            : SkippedFiles.Contains(name, StringComparer.OrdinalIgnoreCase) || name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);

    static LoaderType LoaderOf(string? name) => name?.ToLowerInvariant() switch
    {
        "forge" => LoaderType.Forge,
        "neoforge" or "neo_forge" or "neo" => LoaderType.NeoForge,
        "fabric" or "fabric-loader" => LoaderType.Fabric,
        "quilt" or "quilt-loader" => LoaderType.Quilt,
        _ => LoaderType.Vanilla
    };

    static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    static List<ForeignInstance> ReadCurseForge(string root, string launcher) => Each(root, "minecraftinstance.json", (dir, json) =>
    {
        var modLoader = json.Obj("baseModLoader");
        var full = modLoader.Str("name") ?? "";
        var dash = full.IndexOf('-');
        var loader = dash > 0 ? LoaderOf(full[..dash]) : LoaderType.Vanilla;
        var mc = Text(json.Str("gameVersion")) ?? Text(modLoader.Str("minecraftVersion"));
        var version = dash > 0 ? full[(dash + 1)..] : null;
        if (version != null && mc != null && loader is LoaderType.Fabric or LoaderType.Quilt && version!.EndsWith("-" + mc, StringComparison.Ordinal)) version = version[..^(mc!.Length + 1)];
        return Make(launcher, dir, dir, json.Str("name"), mc, loader, loader == LoaderType.Vanilla ? null : version,
            jvm: json.Str("javaArgsOverride"), memory: json.Bool("isMemoryOverride") == true ? json.Long("allocatedMemory") : 0);
    });

    static List<ForeignInstance> ReadAtLauncher(string root, string launcher) => Each(root, "instance.json", (dir, json) =>
    {
        if (json.Obj("launcher") is not { } own) return null;
        var loader = own.Obj("loaderVersion");
        return Make(launcher, dir, dir, own.Str("name"), Text(json.Str("id")), LoaderOf(loader.Str("type")), loader.Str("version"),
            Path.Combine(dir, "instance.png"), jvm: own.Str("javaArguments"), memory: own.Long("maximumMemory"));
    });

    static List<ForeignInstance> ReadGdLauncher(string root, string launcher)
    {
        var carbon = Each(root, "instance.json", (dir, json) =>
        {
            if (json.Obj("game_configuration") is not { } game) return null;
            var version = game.Obj("version");
            var loader = (version.Arr("modloaders") ?? []).OfType<JsonObject>().FirstOrDefault();
            var icon = json["icon"] is JsonValue value && value.TryGetValue<string>(out var rel) ? SafePaths.Combine(dir, rel) : null;
            return Make(launcher, dir, Path.Combine(dir, "instance"), json.Str("name"), Text(version.Str("release")), LoaderOf(loader.Str("type")), loader.Str("version"),
                icon, jvm: game.Str("extra_java_args"), memory: game.Obj("memory").Long("max_mb"), played: json.Long("seconds_played"));
        });
        if (carbon.Count > 0) return carbon;
        return Each(root, "config.json", (dir, json) =>
        {
            if (json.Obj("loader") is not { } loader) return null;
            return Make(launcher, dir, dir, Path.GetFileName(dir), Text(loader.Str("mcVersion")), LoaderOf(loader.Str("loaderType")), loader.Str("loaderVersion"),
                PrismImporter.FindImage(dir, "background"));
        });
    }

    static List<ForeignInstance> ReadFtb(string root, string launcher) => Each(root, "instance.json", (dir, json) =>
    {
        if (Text(json.Str("mcVersion")) is not { } mc || json["runtime"] != null) return null;
        var full = json.Str("modLoader") ?? "";
        var match = FtbLoader().Match(full);
        var loader = match.Success ? LoaderOf(match.Groups[1].Value) : LoaderType.Vanilla;
        var version = match.Groups[2].Value.Trim('-');
        if (loader is LoaderType.Fabric or LoaderType.Quilt && version.EndsWith("-" + mc, StringComparison.Ordinal)) version = version[..^(mc.Length + 1)];
        return Make(launcher, dir, dir, json.Str("name"), mc, loader, loader == LoaderType.Vanilla ? null : Text(version),
            PrismImporter.FindImage(dir, "folder"), jvm: json.Str("jvmArgs"), memory: json.Long("memory"));
    });

    [GeneratedRegex(@"(neoforge|forge|fabric|quilt)(?:-loader)?-?(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex FtbLoader();

    static List<ForeignInstance> ReadXmcl(string root, string launcher) => Each(root, "instance.json", (dir, json) =>
    {
        if (json.Obj("runtime") is not { } runtime) return null;
        var (loader, version) = Text(runtime.Str("neoForged")) is { } neo ? (LoaderType.NeoForge, neo)
            : Text(runtime.Str("forge")) is { } forge ? (LoaderType.Forge, forge)
            : Text(runtime.Str("fabricLoader")) is { } fabric ? (LoaderType.Fabric, fabric)
            : Text(runtime.Str("quiltLoader")) is { } quilt ? (LoaderType.Quilt, quilt)
            : (LoaderType.Vanilla, (string?)null);
        return Make(launcher, dir, dir, json.Str("name"), Text(runtime.Str("minecraft")), loader, version, memory: json.Long("maxMemory"));
    });

    static List<ForeignInstance> ReadTechnic(string root, string launcher)
    {
        var result = new List<ForeignInstance>();
        foreach (var dir in Directory.GetDirectories(root))
        {
            var file = Path.Combine(dir, "bin", "version.json");
            if (!File.Exists(file) || JsonNode.Parse(File.ReadAllText(file)) is not JsonObject json) continue;
            var (mc, loader, version, _) = ReadVersion(json, "");
            result.Add(Make(launcher, dir, dir, Path.GetFileName(dir), mc, loader, version));
        }
        return result;
    }

    static List<ForeignInstance> ReadModrinth(string root, string launcher)
    {
        var db = Path.Combine(root, "app.db");
        if (!File.Exists(db))
        {
            var old = Path.Combine(root, "profiles");
            return !Directory.Exists(old) ? [] : Each(old, "profile.json", (dir, json) =>
            {
                if (json.Obj("metadata") is not { } data) return null;
                return Make(launcher, dir, dir, data.Str("name"), Text(data.Str("game_version")), LoaderOf(data.Str("loader")), data.Obj("loader_version").Str("id"), data.Str("icon"));
            });
        }
        var rows = SystemSqlite.Query(db, "SELECT i.path, i.name, i.icon_path, s.game_version, s.loader, s.loader_version, i.submitted_time_played + i.recent_time_played, " +
                "(SELECT group_name FROM instance_groups g WHERE g.instance_id = i.id LIMIT 1) FROM instances i JOIN instance_content_sets s ON s.id = i.applied_content_set_id")
            ?? SystemSqlite.Query(db, "SELECT path, name, icon_path, game_version, mod_loader, mod_loader_version, submitted_time_played + recent_time_played, json_extract(groups, '$[0]') FROM profiles")
            ?? [];
        var folder = SystemSqlite.Query(db, "SELECT custom_dir FROM settings") is [[{ Length: > 0 } custom], ..] && Directory.Exists(custom) ? custom : root;
        var result = new List<ForeignInstance>();
        foreach (var r in rows)
        {
            if (r[0] is not { Length: > 0 } path) continue;
            var dir = new[] { "profiles", "instances" }.Select(n => Path.Combine(folder, n, path)).FirstOrDefault(Directory.Exists);
            if (dir == null) continue;
            result.Add(Make(launcher, dir, dir, r[1], Text(r[3]), LoaderOf(r[4]), Text(r[5]), r[2], r[7], played: long.TryParse(r[6], out var seconds) ? seconds : 0));
        }
        return result;
    }

    static (string? Mc, LoaderType Loader, string? Version, bool OptiFine) ReadVersion(JsonObject json, string id)
    {
        var args = (json.Obj("arguments").Arr("game") ?? []).OfType<JsonValue>().Select(v => v.ToString())
            .Concat((json.Str("minecraftArguments") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        string? Arg(string name) => args.IndexOf(name) is var at and >= 0 && at + 1 < args.Count ? args[at + 1] : null;
        var libraries = (json.Arr("libraries") ?? []).Select(l => l.Str("name")).OfType<string>().ToList();
        string? Library(string prefix) => libraries.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..].Split(':')[0];

        var mc = Arg("--fml.mcVersion") ?? Library("net.fabricmc:intermediary:") ?? Text(json.Str("inheritsFrom")) ?? Text(json.Str("clientVersion"))
            ?? (PlainVersion().IsMatch(json.Str("jar") ?? "") ? json.Str("jar") : null);
        var optiFine = libraries.Any(l => l.StartsWith("optifine:", StringComparison.OrdinalIgnoreCase));
        var (loader, version) = Arg("--fml.neoForgeVersion") is { } neo ? (LoaderType.NeoForge, neo)
            : (Library("net.neoforged:neoforge:") ?? Library("net.neoforged:forge:")) is { } neoLibrary ? (LoaderType.NeoForge, neoLibrary)
            : Arg("--fml.forgeVersion") is { } forge ? (LoaderType.Forge, forge)
            : (Library("net.minecraftforge:forge:") ?? Library("net.minecraftforge:fmlloader:") ?? Library("net.minecraftforge:minecraftforge:")) is { } forgeLibrary ? (LoaderType.Forge, forgeLibrary)
            : Library("org.quiltmc:quilt-loader:") is { } quilt ? (LoaderType.Quilt, quilt)
            : Library("net.fabricmc:fabric-loader:") is { } fabric ? (LoaderType.Fabric, fabric)
            : (LoaderType.Vanilla, (string?)null);
        if (mc == null && loader == LoaderType.Forge && version!.Contains('-')) mc = version[..version.IndexOf('-')];
        if (mc == null && loader == LoaderType.Vanilla && PlainVersion().IsMatch(id)) mc = id;
        return (mc, loader, version, optiFine);
    }

    static List<ForeignInstance> ReadMinecraft(string root, string launcher)
    {
        var versions = Path.Combine(root, "versions");
        var result = new List<ForeignInstance>();
        if (!Directory.Exists(versions)) return result;
        var profiles = ReadProfiles(Path.Combine(root, "launcher_profiles.json"));
        var last = profiles.OrderByDescending(p => p.Used).FirstOrDefault()?.Version;
        var useful = HasContent(Path.Combine(root, "mods")) || HasContent(Path.Combine(root, "saves"));

        foreach (var dir in Directory.GetDirectories(versions))
        {
            var id = Path.GetFileName(dir);
            var file = Path.Combine(dir, id + ".json");
            if (!File.Exists(file)) continue;
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject json) continue;
                var (mc, loader, version, optiFine) = ReadVersion(json, id);
                var own = HasContent(Path.Combine(dir, "mods")) || HasContent(Path.Combine(dir, "saves")) || File.Exists(Path.Combine(dir, "options.txt"));
                var separate = profiles.Where(p => p.Version == id && p.Folder != null && Directory.Exists(p.Folder) && !SamePath(p.Folder, root)).ToList();
                foreach (var profile in separate)
                    Put(Make(launcher, profile.Folder!, profile.Folder!, Text(profile.Name) ?? id, mc, loader, version, shared: true));
                if (own) Put(Make(launcher, dir, dir, id, mc, loader, version));
                else if (separate.Count == 0) Put(Make(launcher, dir, root, id, mc, loader, version, suggested: useful && id == last, shared: true));

                void Put(ForeignInstance instance)
                {
                    if (optiFine) instance.Problems.Add(Loc.T("import_optifine"));
                    if (SamePath(instance.GameDir!, root)) instance.Problems.Add(Loc.T("import_sharedFolder"));
                    result.Add(instance);
                }
            }
            catch (Exception)
            {
            }
        }
        return result;
    }

    sealed record Profile(string? Name, string Version, string? Folder, string Used);

    static List<Profile> ReadProfiles(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            return (JsonNode.Parse(File.ReadAllText(path)).Obj("profiles") ?? []).Select(p => p.Value).OfType<JsonObject>()
                .Where(p => p.Str("lastVersionId") != null)
                .Select(p => new Profile(p.Str("name"), p.Str("lastVersionId")!, Text(p.Str("gameDir")), p.Str("lastUsed") ?? "")).ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    static bool HasContent(string dir) => Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any();
}
