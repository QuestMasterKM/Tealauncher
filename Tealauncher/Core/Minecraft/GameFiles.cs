using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Tealauncher.Core.Minecraft;

public sealed record PreparedFiles(string AssetsRoot, string GameAssets, string AssetIndexName, string? LoggingArgument, string ClientJar);

public static class GameFiles
{
    const string ResourcesUrl = "https://resources.download.minecraft.net/";

    public static async Task<PreparedFiles> EnsureAsync(VersionProfile profile, string gameDir, IProgressSink sink, CancellationToken ct)
    {
        var items = new List<DownloadItem>();
        var missing = new List<string>();

        var baseJar = VersionProfile.JarPath(profile.BaseVersionId);
        if (profile.ClientDownload is { } client && client.Str("url") is { } clientUrl)
            items.Add(new DownloadItem(clientUrl, baseJar, client.Str("sha1"), client.Long("size")));

        foreach (var lib in profile.Libraries.Where(LibraryResolver.IsApplicable))
        {
            foreach (var file in LibraryResolver.Resolve(lib))
            {
                if (file.ToDownload() is { } d) items.Add(d);
                else if (!File.Exists(file.Path)) missing.Add(file.Name);
            }
        }

        string? loggingArgument = null;
        if (profile.Logging?.Obj("file") is { } logFile && logFile.Str("url") is { } logUrl)
        {
            var logPath = Path.Combine(AppPaths.Assets, "log_configs", logFile.Str("id") ?? "client.xml");
            items.Add(new DownloadItem(logUrl, logPath, logFile.Str("sha1"), logFile.Long("size")));
            loggingArgument = profile.Logging.Str("argument")?.Replace("${path}", logPath);
        }

        sink.Status(Loc.T("status.libraries"));
        await Net.DownloadAllAsync(items, sink, Loc.T("status.libraries"), ct);

        if (missing.Count > 0)
            throw new InvalidOperationException(Loc.T("error.missingLibraries", string.Join(", ", missing.Take(5))));

        var (assetsRoot, gameAssets, indexName) = await EnsureAssetsAsync(profile, gameDir, sink, ct);

        var clientJar = baseJar;
        if (profile.Id != profile.BaseVersionId)
        {
            clientJar = VersionProfile.JarPath(profile.Id);
            var src = new FileInfo(baseJar);
            var dst = new FileInfo(clientJar);
            if (src.Exists && (!dst.Exists || dst.Length != src.Length))
            {
                Directory.CreateDirectory(dst.DirectoryName!);
                File.Copy(baseJar, clientJar, true);
            }
        }

        return new PreparedFiles(assetsRoot, gameAssets, indexName, loggingArgument, clientJar);
    }

    static async Task<(string root, string gameAssets, string indexName)> EnsureAssetsAsync(VersionProfile profile, string gameDir, IProgressSink sink, CancellationToken ct)
    {
        var index = profile.AssetIndex;
        var indexId = index?.Str("id") ?? profile.AssetsId ?? "legacy";
        if (index?.Str("url") is not { } indexUrl) return (AppPaths.Assets, AppPaths.Assets, indexId);

        var indexPath = Path.Combine(AppPaths.Assets, "indexes", indexId + ".json");
        var indexItem = new DownloadItem(indexUrl, indexPath, index.Str("sha1"), index.Long("size"));
        if (!Net.IsPresent(indexItem)) await Net.DownloadFileAsync(indexItem, ct);

        var json = JsonUtil.ReadObject(indexPath);
        var objects = json.Obj("objects") ?? new JsonObject();
        var entries = new List<(string name, string hash, long size)>();
        foreach (var (name, value) in objects)
        {
            var hash = value.Str("hash");
            if (hash == null || hash.Length < 2) continue;
            entries.Add((name, hash, value.Long("size")));
        }

        var objectsDir = Path.Combine(AppPaths.Assets, "objects");
        var items = entries.Select(e => new DownloadItem(ResourcesUrl + e.hash[..2] + "/" + e.hash, Path.Combine(objectsDir, e.hash[..2], e.hash), e.hash, e.size));
        await Net.DownloadAllAsync(items, sink, Loc.T("status.assets"), ct);

        var isVirtual = json.Bool("virtual") == true;
        var mapToResources = json.Bool("map_to_resources") == true;
        if (!isVirtual && !mapToResources) return (AppPaths.Assets, AppPaths.Assets, indexId);

        var target = mapToResources ? Path.Combine(gameDir, "resources") : Path.Combine(AppPaths.Assets, "virtual", indexId);
        foreach (var (name, hash, size) in entries)
        {
            var dst = Path.Combine(target, name.Replace('/', Path.DirectorySeparatorChar));
            var info = new FileInfo(dst);
            if (info.Exists && info.Length == size) continue;
            Directory.CreateDirectory(info.DirectoryName!);
            File.Copy(Path.Combine(objectsDir, hash[..2], hash), dst, true);
        }
        return isVirtual ? (target, target, indexId) : (AppPaths.Assets, target, indexId);
    }

    public static void ExtractNatives(VersionProfile profile, string nativesDir)
    {
        if (Directory.Exists(nativesDir))
        {
            try
            {
                Directory.Delete(nativesDir, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        Directory.CreateDirectory(nativesDir);

        foreach (var lib in profile.Libraries.Where(LibraryResolver.IsApplicable))
        {
            foreach (var file in LibraryResolver.Resolve(lib).Where(f => f.IsNative && File.Exists(f.Path)))
            {
                using var zip = ZipFile.OpenRead(file.Path);
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith('/')) continue;
                    if (file.ExtractExclude.Any(e => entry.FullName.StartsWith(e, StringComparison.Ordinal))) continue;
                    if (entry.FullName.StartsWith("META-INF/", StringComparison.Ordinal)) continue;
                    var dst = SafePaths.Combine(nativesDir, entry.FullName);
                    if (dst == null) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    try
                    {
                        entry.ExtractToFile(dst, true);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }
    }

    public static List<string> BuildClasspath(VersionProfile profile, string clientJar)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var lib in profile.Libraries.Where(LibraryResolver.IsApplicable))
        {
            foreach (var file in LibraryResolver.Resolve(lib).Where(f => !f.IsNative))
            {
                if (seen.Add(file.Path)) result.Add(file.Path);
            }
        }
        if (seen.Add(clientJar)) result.Add(clientJar);
        return result;
    }
}
