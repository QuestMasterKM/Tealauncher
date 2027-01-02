using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tealauncher.Core.Content;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;
using Tealauncher.Core.Social;

namespace Tealauncher.Core.Sync;

public sealed class SharedFile
{
    public string Kind { get; set; } = "mods";
    public string FileName { get; set; } = "";
    public string Sha1 { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
}

public sealed class ShareManifest
{
    public string Name { get; set; } = "";
    public string Mc { get; set; } = "";
    public LoaderType Loader { get; set; }
    public string? LoaderVersion { get; set; }
    public List<SharedFile> Files { get; set; } = [];
    public List<string> Unknown { get; set; } = [];
}

public static class ShareSync
{
    public static readonly string[] Kinds = ["mods", "resourcepacks", "shaderpacks"];
    static readonly string[] ConfigFolders = ["config", "defaultconfigs", "kubejs", "global_packs"];

    static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        SslOptions = new System.Net.Security.SslClientAuthenticationOptions { RemoteCertificateValidationCallback = SocialApi.Validate },
        Proxy = AppProxy.Social,
        UseProxy = true
    })
    { Timeout = TimeSpan.FromMinutes(2) };

    static IEnumerable<string> EnabledFiles(Instance instance, string kind)
    {
        var dir = Path.Combine(instance.GameDir, kind);
        if (!Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir).Where(f => (f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) && !Bridge.TealMod.IsManaged(f));
    }

    public static async Task<ShareManifest> BuildAsync(Instance instance, CancellationToken ct)
    {
        var manifest = new ShareManifest
        {
            Name = instance.Config.Name,
            Mc = instance.Config.MinecraftVersion,
            Loader = instance.Config.Loader,
            LoaderVersion = instance.Config.LoaderVersion
        };
        var files = new List<(string Kind, string Path, string Sha1)>();
        foreach (var kind in Kinds)
            foreach (var path in EnabledFiles(instance, kind))
                files.Add((kind, path, Net.Sha1Of(path)));
        var found = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in files.Select(f => f.Sha1).Distinct().Chunk(200))
            foreach (var (hash, file) in await ModrinthSource.Instance.LookupBySha1Async(chunk, ct))
                found[hash] = file;
        foreach (var (kind, path, sha1) in files)
        {
            if (found.TryGetValue(sha1, out var file) && !string.IsNullOrEmpty(file.Url))
                manifest.Files.Add(new SharedFile { Kind = kind, FileName = Path.GetFileName(path), Sha1 = sha1, Url = file.Url!, Size = new FileInfo(path).Length });
            else
                manifest.Unknown.Add($"{kind}/{Path.GetFileName(path)}");
        }
        return manifest;
    }

    public static byte[]? ZipConfig(Instance instance)
    {
        using var ms = new MemoryStream();
        var any = false;
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var folder in ConfigFolders)
            {
                var dir = Path.Combine(instance.GameDir, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    var info = new FileInfo(file);
                    if (info.Length > 2 * 1024 * 1024 || SafePaths.IsExecutable(file) || LooksSecret(file)) continue;
                    var rel = Path.GetRelativePath(instance.GameDir, file).Replace('\\', '/');
                    try
                    {
                        zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
                        any = true;
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }
        if (!any || ms.Length > 8 * 1024 * 1024) return null;
        return ms.ToArray();
    }

    static readonly string[] SecretWords = ["token", "secret", "password", "passwd", "credential", "session", "account", "auth", "apikey", "api_key", "cookie"];

    static bool LooksSecret(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        return SecretWords.Any(name.Contains);
    }

    const long MaxConfigBytes = 64L * 1024 * 1024;
    const int MaxConfigEntries = 5000;

    static async Task<List<SharedFile>> VerifyWithModrinthAsync(IEnumerable<SharedFile> files, Action<string> log, CancellationToken ct)
    {
        var candidates = files.Where(f => ShareSync.Kinds.Contains(f.Kind) && SafePaths.IsPlainFileName(f.FileName) && !string.IsNullOrEmpty(f.Sha1) && f.Sha1.Length == 40 && f.Sha1.All(Uri.IsHexDigit)).ToList();
        foreach (var f in files.Except(candidates)) log(Loc.T("sync_rejected", f.FileName));
        var confirmed = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in candidates.Select(f => f.Sha1).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(200))
            foreach (var (hash, file) in await ModrinthSource.Instance.LookupBySha1Async(chunk, ct))
                confirmed[hash] = file;
        var result = new List<SharedFile>();
        foreach (var f in candidates)
        {
            if (!confirmed.TryGetValue(f.Sha1, out var real) || !SafePaths.IsHttps(real.Url, "modrinth.com") || !string.Equals(real.Sha1, f.Sha1, StringComparison.OrdinalIgnoreCase))
            {
                log(Loc.T("sync_rejected", f.FileName));
                continue;
            }
            var name = SafePaths.IsPlainFileName(real.FileName) ? real.FileName : f.FileName;
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (f.Kind == "mods" ? ext != ".jar" : ext != ".zip")
            {
                log(Loc.T("sync_rejected", f.FileName));
                continue;
            }
            result.Add(new SharedFile { Kind = f.Kind, FileName = name, Sha1 = real.Sha1!, Url = real.Url!, Size = real.Size });
        }
        return result;
    }

    static HttpRequestMessage Request(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, SocialApi.ServerUrl.TrimEnd('/') + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    public static JsonNode? ToJson(ShareManifest manifest) => JsonNode.Parse(JsonSerializer.Serialize(manifest, JsonUtil.Options));

    public static string HostPath(string host) => "/api/share/" + Uri.EscapeDataString(host);

    public static async Task PublishAsync(string token, ShareManifest manifest, byte[]? config, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["manifest"] = ToJson(manifest),
            ["config"] = config == null ? null : Convert.ToBase64String(config)
        };
        using var request = Request(HttpMethod.Post, "/api/share", token);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }

    public static async Task<(ShareManifest Manifest, bool HasConfig)?> FetchAsync(string token, string path, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, path, token);
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
        var manifest = json?["manifest"]?.Deserialize<ShareManifest>(JsonUtil.Options);
        if (manifest == null) return null;
        if (!SafePaths.IsVersion(manifest.Mc) || !string.IsNullOrEmpty(manifest.LoaderVersion) && !SafePaths.IsVersion(manifest.LoaderVersion))
            throw new InvalidDataException(Loc.T("sync_badManifest"));
        return (manifest, json.Bool("hasConfig") == true);
    }

    public static async Task ApplyAsync(string token, string path, ShareManifest manifest, bool hasConfig, Instance target, IProgressSink sink, CancellationToken ct, Func<IReadOnlyList<string>, Task<bool>>? confirmScripts = null)
    {
        var items = new List<DownloadItem>();
        var verified = await VerifyWithModrinthAsync(manifest.Files, sink.Log, ct);
        foreach (var kind in Kinds)
        {
            var dir = target.Subfolder(kind);
            var wanted = verified.Where(f => f.Kind == kind).ToList();
            var wantedNames = wanted.Select(f => f.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unknownNames = manifest.Unknown.Where(u => u.StartsWith(kind + "/")).Select(u => u[(kind.Length + 1)..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var existing in Directory.GetFiles(dir))
            {
                var name = Path.GetFileName(existing);
                if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) || wantedNames.Contains(name) || unknownNames.Contains(name) || Bridge.TealMod.IsManaged(name)) continue;
                File.Move(existing, existing + ".disabled", true);
                sink.Log(Loc.T("sync_disabled", name));
            }
            foreach (var f in wanted)
            {
                var file = Path.Combine(dir, f.FileName);
                if (File.Exists(file) && Net.Sha1Of(file).Equals(f.Sha1, StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(file + ".disabled")) File.Delete(file + ".disabled");
                items.Add(new DownloadItem(f.Url, file, f.Sha1, f.Size));
            }
        }
        await Net.DownloadAllAsync(items, sink, Loc.T("sync_downloading"), ct);
        if (!hasConfig) return;
        sink.Status(Loc.T("sync_config"));
        using var request = Request(HttpMethod.Get, path + "/config.zip", token);
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return;
        Directory.CreateDirectory(AppPaths.Cache);
        var tmp = Path.Combine(AppPaths.Cache, "sync-config-" + Guid.NewGuid().ToString("N") + ".zip");
        await File.WriteAllBytesAsync(tmp, await response.Content.ReadAsByteArrayAsync(ct), ct);
        try
        {
            await ExtractConfigAsync(tmp, target.GameDir, confirmScripts, sink);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    static readonly string[] ScriptExtensions = [".js", ".mjs", ".cjs", ".ts", ".zs", ".groovy", ".kts", ".lua"];

    public static bool IsScript(string name) => ScriptExtensions.Any(name.ToLowerInvariant().EndsWith);

    static async Task ExtractEntryAsync(ZipArchiveEntry entry, string path)
    {
        using var source = entry.Open();
        using var file = File.Create(path);
        var buffer = new byte[64 * 1024];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            if ((total += read) > entry.Length) throw new InvalidDataException(Loc.T("sync_configTooBig"));
            await file.WriteAsync(buffer.AsMemory(0, read));
        }
    }

    public static async Task ExtractConfigAsync(string zipPath, string gameDir, Func<IReadOnlyList<string>, Task<bool>>? confirmScripts, IProgressSink sink)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > MaxConfigEntries || zip.Entries.Sum(e => e.Length) > MaxConfigBytes) throw new InvalidDataException(Loc.T("sync_configTooBig"));
        var accepted = new List<(ZipArchiveEntry Entry, string Name)>();
        var scripts = new List<(ZipArchiveEntry Entry, string Name)>();
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith('/')) continue;
            var top = name.Split('/')[0];
            if (!ConfigFolders.Contains(top, StringComparer.OrdinalIgnoreCase) || SafePaths.IsExecutable(name) && !IsScript(name) || SafePaths.Combine(gameDir, name) == null)
            {
                sink.Log(Loc.T("sync_rejected", name));
                continue;
            }
            if (IsScript(name)) scripts.Add((entry, name));
            else accepted.Add((entry, name));
        }
        if (scripts.Count > 0)
        {
            var allow = confirmScripts != null && await confirmScripts(scripts.Select(s => s.Name).ToList());
            if (allow) accepted.AddRange(scripts);
            else foreach (var s in scripts) sink.Log(Loc.T("sync_scriptSkipped", s.Name));
        }
        foreach (var (entry, name) in accepted)
        {
            var dst = SafePaths.Combine(gameDir, name);
            if (dst == null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            await ExtractEntryAsync(entry, dst);
        }
    }
}
