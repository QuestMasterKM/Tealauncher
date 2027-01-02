using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Content;

public sealed record ExportPart(string Id, IReadOnlyList<string> Files, long Size);

public sealed record ExportResult(int Linked, int Packed);

public static class ModpackExporter
{
    static readonly (string Id, string[] Names)[] Groups =
    [
        ("mods", ["mods"]),
        ("config", ["config", "defaultconfigs", "kubejs", "scripts", "global_packs"]),
        ("resourcepacks", ["resourcepacks"]),
        ("shaderpacks", ["shaderpacks"]),
        ("saves", ["saves"]),
        ("options", ["options.txt", "optionsof.txt", "optionsshaders.txt", "servers.dat"]),
        ("screenshots", ["screenshots"])
    ];

    static readonly string[] Skipped = ["logs", "crash-reports", "backups", "cache", "downloads", "usercache.json", "usernamecache.json", "launcher_profiles.json", "launcher_accounts.json"];

    public static List<ExportPart> Parts(Instance instance)
    {
        var root = instance.GameDir;
        if (!Directory.Exists(root)) return [];
        var files = new Dictionary<string, List<FileInfo>>();
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            var top = Path.GetRelativePath(root, file.FullName).Split(Path.DirectorySeparatorChar)[0];
            if (top.StartsWith('.') || Skipped.Contains(top, StringComparer.OrdinalIgnoreCase) || file.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || file.Name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
                || file.Name == "session.lock" || Bridge.TealMod.IsManaged(file.Name)) continue;
            var id = Groups.FirstOrDefault(g => g.Names.Contains(top, StringComparer.OrdinalIgnoreCase)).Id ?? "other";
            if (!files.TryGetValue(id, out var list)) files[id] = list = [];
            list.Add(file);
        }
        return Groups.Select(g => g.Id).Append("other").Where(files.ContainsKey)
            .Select(id => new ExportPart(id, files[id].Select(f => f.FullName).ToList(), files[id].Sum(f => f.Length))).ToList();
    }

    public static async Task<ExportResult> ExportAsync(Instance instance, IReadOnlyList<ExportPart> parts, bool forOthers, string target, IProgressSink sink, CancellationToken ct)
    {
        var tmp = target + ".part";
        try
        {
            ExportResult result;
            await using (var stream = File.Create(tmp))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                result = forOthers ? await WriteModrinthAsync(instance, parts, zip, sink, ct) : await WriteOwnAsync(instance, parts, zip, sink, ct);
            File.Move(tmp, target, true);
            return result;
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    static async Task<ExportResult> WriteOwnAsync(Instance instance, IReadOnlyList<ExportPart> parts, ZipArchive zip, IProgressSink sink, CancellationToken ct)
    {
        var c = instance.Config;
        WriteText(zip, "instance.json", JsonSerializer.Serialize(new InstanceConfig
        {
            Name = c.Name, MinecraftVersion = c.MinecraftVersion, Loader = c.Loader, LoaderVersion = c.LoaderVersion, Icon = c.Icon
        }, JsonUtil.Options));
        var index = Path.Combine(instance.Dir, "content.json");
        if (File.Exists(index)) zip.CreateEntryFromFile(index, "content.json");
        if (File.Exists(instance.IconPath)) zip.CreateEntryFromFile(instance.IconPath, "icon.png");
        var files = parts.SelectMany(p => p.Files).ToList();
        await PackAsync(zip, files, instance.GameDir, "minecraft/", sink, ct);
        return new ExportResult(0, files.Count);
    }

    static async Task<ExportResult> WriteModrinthAsync(Instance instance, IReadOnlyList<ExportPart> parts, ZipArchive zip, IProgressSink sink, CancellationToken ct)
    {
        sink.Status(Loc.T("export_looking"));
        var hashes = new Dictionary<string, string>();
        foreach (var path in parts.Where(p => p.Id is "mods" or "resourcepacks" or "shaderpacks").SelectMany(p => p.Files).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jar" or ".zip"))
        {
            ct.ThrowIfCancellationRequested();
            hashes[path] = Net.Sha1Of(path);
        }
        var found = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var chunk in hashes.Values.Distinct().Chunk(200))
                foreach (var (hash, file) in await ModrinthSource.Instance.LookupBySha1Async(chunk, ct)) found[hash] = file;
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            sink.Log(Loc.T("export_offline"));
        }

        var linked = new JsonArray();
        var packed = new List<string>();
        foreach (var path in parts.SelectMany(p => p.Files))
        {
            if (!hashes.TryGetValue(path, out var sha1) || !found.TryGetValue(sha1, out var file) || !SafePaths.IsHttps(file.Url, "modrinth.com"))
            {
                packed.Add(path);
                continue;
            }
            await using var input = File.OpenRead(path);
            linked.Add(new JsonObject
            {
                ["path"] = Path.GetRelativePath(instance.GameDir, path).Replace('\\', '/'),
                ["hashes"] = new JsonObject { ["sha1"] = sha1.ToLowerInvariant(), ["sha512"] = Convert.ToHexStringLower(await SHA512.HashDataAsync(input, ct)) },
                ["downloads"] = new JsonArray(file.Url),
                ["fileSize"] = input.Length
            });
        }

        var c = instance.Config;
        var dependencies = new JsonObject { ["minecraft"] = c.MinecraftVersion };
        var key = c.Loader switch
        {
            LoaderType.Forge => "forge",
            LoaderType.NeoForge => "neoforge",
            LoaderType.Fabric => "fabric-loader",
            LoaderType.Quilt => "quilt-loader",
            _ => null
        };
        if (key != null && c.LoaderVersion is { } version)
            dependencies[key] = version.StartsWith(c.MinecraftVersion + "-", StringComparison.Ordinal) ? version[(c.MinecraftVersion.Length + 1)..] : version;
        var count = linked.Count;
        WriteText(zip, "modrinth.index.json", new JsonObject
        {
            ["formatVersion"] = 1,
            ["game"] = "minecraft",
            ["versionId"] = "1.0.0",
            ["name"] = c.Name,
            ["files"] = linked,
            ["dependencies"] = dependencies
        }.ToJsonString(JsonUtil.Options));
        await PackAsync(zip, packed, instance.GameDir, "overrides/", sink, ct);
        return new ExportResult(count, packed.Count);
    }

    static void WriteText(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }

    static async Task PackAsync(ZipArchive zip, IReadOnlyList<string> files, string root, string prefix, IProgressSink sink, CancellationToken ct)
    {
        sink.Status(Loc.T("export_packing"));
        var total = Math.Max(1, files.Sum(f => new FileInfo(f).Length));
        long done = 0;
        var buffer = new byte[1 << 20];
        foreach (var path in files)
        {
            var packed = Path.GetExtension(path).ToLowerInvariant() is ".jar" or ".zip" or ".png" or ".mca" or ".ogg";
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var entry = zip.CreateEntry(prefix + Path.GetRelativePath(root, path).Replace('\\', '/'), packed ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            await using var output = entry.Open();
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                sink.Progress((double)done / total);
            }
        }
    }
}
