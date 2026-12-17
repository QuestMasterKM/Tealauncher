using System.IO.Compression;
using System.Text.Json.Nodes;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Content;

public enum ModpackFormat
{
    Modrinth,
    CurseForge,
    Tealauncher
}

public sealed record ModpackInfo(ModpackFormat Format, string Name, string MinecraftVersion, LoaderType Loader, string? LoaderVersion);

public sealed record BlockedFile(string Title, string FileName, string PageUrl);

public static class ModpackInstaller
{
    public static ModpackInfo ReadInfo(string archivePath)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        if (zip.GetEntry("modrinth.index.json") is { } mr)
        {
            var json = ReadJson(mr);
            var deps = json.Obj("dependencies") ?? new JsonObject();
            var mc = deps.Str("minecraft") ?? throw new InvalidDataException("minecraft version");
            var (loader, version) = deps.Str("neoforge") is { } neo ? (LoaderType.NeoForge, neo)
                : deps.Str("forge") is { } forge ? (LoaderType.Forge, forge)
                : deps.Str("fabric-loader") is { } fabric ? (LoaderType.Fabric, fabric)
                : deps.Str("quilt-loader") is { } quilt ? (LoaderType.Quilt, quilt)
                : (LoaderType.Vanilla, (string?)null);
            return new ModpackInfo(ModpackFormat.Modrinth, json.Str("name") ?? Path.GetFileNameWithoutExtension(archivePath), mc, loader, NormalizeLoaderVersion(loader, mc, version));
        }
        if (zip.GetEntry("manifest.json") is { } cf)
        {
            var json = ReadJson(cf);
            var mcNode = json.Obj("minecraft") ?? throw new InvalidDataException("minecraft");
            var mc = mcNode.Str("version") ?? throw new InvalidDataException("minecraft version");
            var loaders = (mcNode.Arr("modLoaders") ?? []).OfType<JsonObject>().ToList();
            var primary = (loaders.FirstOrDefault(l => l.Bool("primary") == true) ?? loaders.FirstOrDefault()).Str("id") ?? "";
            var dash = primary.IndexOf('-');
            var name = dash > 0 ? primary[..dash] : primary;
            var version = dash > 0 ? primary[(dash + 1)..] : null;
            var loader = name switch
            {
                "neoforge" => LoaderType.NeoForge,
                "forge" => LoaderType.Forge,
                "fabric" => LoaderType.Fabric,
                "quilt" => LoaderType.Quilt,
                _ => LoaderType.Vanilla
            };
            return new ModpackInfo(ModpackFormat.CurseForge, json.Str("name") ?? Path.GetFileNameWithoutExtension(archivePath), mc, loader, NormalizeLoaderVersion(loader, mc, version));
        }
        if (zip.GetEntry("instance.json") is { } own)
        {
            using var stream = own.Open();
            var config = System.Text.Json.JsonSerializer.Deserialize<InstanceConfig>(stream, JsonUtil.Options) ?? throw new InvalidDataException("instance.json");
            return new ModpackInfo(ModpackFormat.Tealauncher, config.Name, config.MinecraftVersion, config.Loader, config.LoaderVersion);
        }
        throw new InvalidDataException(Loc.T("modpack_unknownFormat"));
    }

    static string? NormalizeLoaderVersion(LoaderType loader, string mc, string? version)
    {
        if (version == null) return null;
        if (loader == LoaderType.Forge && !version.StartsWith(mc + "-", StringComparison.Ordinal)) return mc + "-" + version;
        if (loader == LoaderType.NeoForge && mc == "1.20.1" && !version.StartsWith("1.20.1-", StringComparison.Ordinal)) return "1.20.1-" + version;
        return version;
    }

    public static async Task<List<BlockedFile>> InstallAsync(string archivePath, Instance instance, IProgressSink sink, CancellationToken ct)
    {
        var info = ReadInfo(archivePath);
        Directory.CreateDirectory(instance.GameDir);
        var blocked = new List<BlockedFile>();
        switch (info.Format)
        {
            case ModpackFormat.Modrinth:
                await InstallModrinthAsync(archivePath, instance, sink, ct);
                break;
            case ModpackFormat.CurseForge:
                blocked = await InstallCurseForgeAsync(archivePath, instance, sink, ct);
                break;
            case ModpackFormat.Tealauncher:
                ExtractPrefix(archivePath, "minecraft/", instance.GameDir);
                ExtractSingle(archivePath, "content.json", Path.Combine(instance.Dir, "content.json"));
                break;
        }
        return blocked;
    }

    static async Task InstallModrinthAsync(string archivePath, Instance instance, IProgressSink sink, CancellationToken ct)
    {
        JsonNode index;
        using (var zip = ZipFile.OpenRead(archivePath)) index = ReadJson(zip.GetEntry("modrinth.index.json")!);

        var items = new List<DownloadItem>();
        foreach (var file in (index.Arr("files") ?? []).OfType<JsonObject>())
        {
            if (file.Obj("env").Str("client") == "unsupported") continue;
            var rel = file.Str("path");
            var urls = (file.Arr("downloads") ?? []).Select(u => u?.GetValue<string>()).OfType<string>()
                .Where(u => SafePaths.IsHttps(u, "modrinth.com", "github.com", "githubusercontent.com", "gitlab.com")).ToList();
            var sha1 = file.Obj("hashes").Str("sha1");
            if (rel == null || urls.Count == 0 || sha1 == null)
            {
                sink.Log(Loc.T("security_skippedFile", rel ?? "?"));
                continue;
            }
            var target = SafeCombine(instance.GameDir, rel);
            if (target == null)
            {
                sink.Log(Loc.T("security_skippedFile", rel));
                continue;
            }
            items.Add(new DownloadItem(urls[0], target, sha1, file.Long("fileSize"), urls.Skip(1).ToList()));
        }
        await Net.DownloadAllAsync(items, sink, Loc.T("status.modpackFiles"), ct);

        sink.Status(Loc.T("status.modpackOverrides"));
        ExtractPrefix(archivePath, "overrides/", instance.GameDir);
        ExtractPrefix(archivePath, "client-overrides/", instance.GameDir);
    }

    static async Task<List<BlockedFile>> InstallCurseForgeAsync(string archivePath, Instance instance, IProgressSink sink, CancellationToken ct)
    {
        JsonNode manifest;
        using (var zip = ZipFile.OpenRead(archivePath)) manifest = ReadJson(zip.GetEntry("manifest.json")!);

        var entries = (manifest.Arr("files") ?? []).OfType<JsonObject>()
            .Where(f => f.Bool("required") != false)
            .Select(f => (project: f.Long("projectID"), file: f.Long("fileID")))
            .Where(e => e.project > 0 && e.file > 0)
            .ToList();

        sink.Status(Loc.T("status.modpackResolve"));
        var cf = CurseForgeSource.Instance;
        var files = new List<ContentFile>();
        var projects = new Dictionary<string, (ContentProject Project, ContentKind Kind)>();
        foreach (var chunk in entries.Chunk(100))
        {
            files.AddRange(await cf.GetFilesByIdAsync(chunk.Select(c => c.file), ct));
            foreach (var (k, v) in await cf.GetProjectsAsync(chunk.Select(c => c.project), ct)) projects[k] = v;
        }

        var blocked = new List<BlockedFile>();
        var items = new List<DownloadItem>();
        var contentIndex = ContentInstaller.LoadIndex(instance);
        foreach (var file in files)
        {
            var (project, kind) = projects.TryGetValue(file.ProjectId, out var p)
                ? p
                : (new ContentProject(ContentSourceType.CurseForge, file.ProjectId, file.ProjectId, file.DisplayName, "", "", 0, null, ""), ContentKind.Mod);
            var folder = Path.Combine(instance.GameDir, ContentFolders.For(kind));
            if (!SafePaths.IsPlainFileName(file.FileName)) continue;
            if (!file.IsDownloadable)
            {
                blocked.Add(new BlockedFile(project.Title, file.FileName, project.PageUrl.TrimEnd('/') + "/files/" + file.FileId));
                continue;
            }
            items.Add(new DownloadItem(file.Url!, Path.Combine(folder, file.FileName), file.Sha1, file.Size));
            contentIndex.Items.Add(new InstalledContent
            {
                Source = ContentSourceType.CurseForge,
                Kind = kind,
                ProjectId = file.ProjectId,
                FileId = file.FileId,
                FileName = file.FileName,
                Title = project.Title
            });
        }
        await Net.DownloadAllAsync(items, sink, Loc.T("status.modpackFiles"), ct);
        ContentInstaller.SaveIndex(instance, contentIndex);

        sink.Status(Loc.T("status.modpackOverrides"));
        var overrides = (manifest.Str("overrides") ?? "overrides").TrimEnd('/') + "/";
        ExtractPrefix(archivePath, overrides, instance.GameDir);
        return blocked;
    }

    public static void ExtractPrefix(string archivePath, string prefix, string targetDir)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.EndsWith('/')) continue;
            var target = SafeCombine(targetDir, name[prefix.Length..]);
            if (target == null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, true);
        }
    }

    static void ExtractSingle(string archivePath, string entryName, string target)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        if (zip.GetEntry(entryName) is { } entry && entry.Length < 16 * 1024 * 1024) entry.ExtractToFile(target, true);
    }

    static string? SafeCombine(string root, string relative) => SafePaths.Combine(root, relative);

    static JsonNode ReadJson(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return JsonNode.Parse(stream) ?? new JsonObject();
    }

    public static void Export(Instance instance, string targetZip)
    {
        if (File.Exists(targetZip)) File.Delete(targetZip);
        using var zip = ZipFile.Open(targetZip, ZipArchiveMode.Create);
        zip.CreateEntryFromFile(instance.ConfigPath, "instance.json");
        var contentIndex = Path.Combine(instance.Dir, "content.json");
        if (File.Exists(contentIndex)) zip.CreateEntryFromFile(contentIndex, "content.json");
        if (!Directory.Exists(instance.GameDir)) return;
        foreach (var file in Directory.EnumerateFiles(instance.GameDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(instance.GameDir, file).Replace('\\', '/');
            if (rel.StartsWith("logs/") || rel.StartsWith("crash-reports/") || rel.EndsWith(".part")) continue;
            try
            {
                zip.CreateEntryFromFile(file, "minecraft/" + rel, CompressionLevel.Optimal);
            }
            catch (IOException)
            {
            }
        }
    }
}
