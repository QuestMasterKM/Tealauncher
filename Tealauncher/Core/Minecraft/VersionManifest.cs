using System.Text.Json.Nodes;

namespace Tealauncher.Core.Minecraft;

public sealed record McVersion(string Id, string Type, string Url, string? Sha1, DateTimeOffset ReleaseTime)
{
    public bool IsRelease => Type == "release";
    public bool IsSnapshot => Type == "snapshot";
    public bool IsBeta => Type == "old_beta";
    public bool IsAlpha => Type == "old_alpha";
}

public static class VersionManifest
{
    const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    static IReadOnlyList<McVersion>? _cached;
    static readonly SemaphoreSlim Lock = new(1, 1);

    public static async Task<IReadOnlyList<McVersion>> GetAsync(bool refresh = false, CancellationToken ct = default)
    {
        await Lock.WaitAsync(ct);
        try
        {
            if (_cached != null && !refresh) return _cached;
            var json = await Net.GetJsonCachedAsync(ManifestUrl, "version_manifest_v2.json", ct);
            var list = new List<McVersion>();
            foreach (var v in json.Arr("versions") ?? [])
            {
                var id = v.Str("id");
                var url = v.Str("url");
                if (id == null || url == null) continue;
                DateTimeOffset.TryParse(v.Str("releaseTime"), out var released);
                list.Add(new McVersion(id, v.Str("type") ?? "release", url, v.Str("sha1"), released));
            }
            _cached = list;
            return list;
        }
        finally
        {
            Lock.Release();
        }
    }

    public static async Task<McVersion?> FindAsync(string id, CancellationToken ct = default)
    {
        var list = await GetAsync(false, ct);
        return list.FirstOrDefault(v => v.Id == id);
    }

    public static async Task EnsureVersionJsonAsync(string id, CancellationToken ct = default)
    {
        var path = VersionProfile.JsonPath(id);
        if (File.Exists(path)) return;
        var version = await FindAsync(id, ct) ?? throw new InvalidOperationException(Loc.T("error.versionNotFound", id));
        await Net.DownloadFileAsync(new DownloadItem(version.Url, path, version.Sha1), ct);
    }
}
