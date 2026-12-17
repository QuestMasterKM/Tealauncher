using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Content;

public sealed class CurseForgeSource : IContentSource
{
    const string Api = "https://api.curseforge.com/v1/";
    const int MinecraftGameId = 432;
    public static readonly CurseForgeSource Instance = new();

    public ContentSourceType Type => ContentSourceType.CurseForge;
    public bool IsAvailable => !string.IsNullOrWhiteSpace(LauncherSettings.Current.CurseForgeApiKey);

    public static int ClassId(ContentKind kind) => kind switch
    {
        ContentKind.ResourcePack => 12,
        ContentKind.ShaderPack => 6552,
        ContentKind.Modpack => 4471,
        _ => 6
    };

    public static ContentKind KindOfClass(long classId) => classId switch
    {
        12 => ContentKind.ResourcePack,
        6552 => ContentKind.ShaderPack,
        4471 => ContentKind.Modpack,
        _ => ContentKind.Mod
    };

    static int LoaderId(LoaderType loader) => loader switch
    {
        LoaderType.Forge => 1,
        LoaderType.Fabric => 4,
        LoaderType.Quilt => 5,
        LoaderType.NeoForge => 6,
        _ => 0
    };

    async Task<JsonNode> GetAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Api + path);
        return await SendAsync(request, ct);
    }

    async Task<JsonNode> PostAsync(string path, JsonObject body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Api + path)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        return await SendAsync(request, ct);
    }

    async Task<JsonNode> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (!IsAvailable) throw new InvalidOperationException(Loc.T("cf_noKey"));
        request.Headers.Add("x-api-key", LauncherSettings.Current.CurseForgeApiKey!.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await Net.Client.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            throw new InvalidOperationException(Loc.T("cf_badKey"));
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) ?? new JsonObject();
    }

    public async Task<IReadOnlyList<ContentProject>> SearchAsync(ContentQuery query, CancellationToken ct)
    {
        var url = new StringBuilder($"mods/search?gameId={MinecraftGameId}&classId={ClassId(query.Kind)}&index={query.Offset}&pageSize={query.Limit}&sortField=2&sortOrder=desc");
        if (!string.IsNullOrWhiteSpace(query.Text)) url.Append("&searchFilter=").Append(Uri.EscapeDataString(query.Text));
        if (!string.IsNullOrEmpty(query.GameVersion)) url.Append("&gameVersion=").Append(Uri.EscapeDataString(query.GameVersion));
        if (query.Kind == ContentKind.Mod && LoaderId(query.Loader) is var lid and > 0) url.Append("&modLoaderType=").Append(lid);
        var json = await GetAsync(url.ToString(), ct);
        return (json.Arr("data") ?? []).Select(ParseProject).OfType<ContentProject>().ToList();
    }

    public async Task<ContentProject?> GetProjectAsync(string projectId, CancellationToken ct)
    {
        var json = await GetAsync("mods/" + Uri.EscapeDataString(projectId), ct);
        return ParseProject(json.Obj("data"));
    }

    public async Task<IReadOnlyList<ContentFile>> GetFilesAsync(string projectId, ContentKind kind, string? gameVersion, LoaderType loader, CancellationToken ct)
    {
        var url = new StringBuilder($"mods/{Uri.EscapeDataString(projectId)}/files?pageSize=50");
        if (!string.IsNullOrEmpty(gameVersion)) url.Append("&gameVersion=").Append(Uri.EscapeDataString(gameVersion));
        if (kind == ContentKind.Mod && LoaderId(loader) is var lid and > 0) url.Append("&modLoaderType=").Append(lid);
        var json = await GetAsync(url.ToString(), ct);
        return (json.Arr("data") ?? []).Select(ParseFile).OfType<ContentFile>()
            .OrderByDescending(f => f.Published).ToList();
    }

    public async Task<IReadOnlyList<ContentFile>> GetFilesByIdAsync(IEnumerable<long> fileIds, CancellationToken ct)
    {
        var body = new JsonObject { ["fileIds"] = new JsonArray(fileIds.Select(id => (JsonNode)JsonValue.Create(id)).ToArray()) };
        var json = await PostAsync("mods/files", body, ct);
        return (json.Arr("data") ?? []).Select(ParseFile).OfType<ContentFile>().ToList();
    }

    public async Task<Dictionary<string, (ContentProject Project, ContentKind Kind)>> GetProjectsAsync(IEnumerable<long> modIds, CancellationToken ct)
    {
        var body = new JsonObject { ["modIds"] = new JsonArray(modIds.Select(id => (JsonNode)JsonValue.Create(id)).ToArray()) };
        var json = await PostAsync("mods", body, ct);
        var result = new Dictionary<string, (ContentProject, ContentKind)>();
        foreach (var node in json.Arr("data") ?? [])
        {
            if (ParseProject(node) is { } p) result[p.Id] = (p, KindOfClass(node.Long("classId")));
        }
        return result;
    }

    static ContentProject? ParseProject(JsonNode? m)
    {
        var id = m.Long("id");
        if (id == 0) return null;
        var slug = m.Str("slug") ?? id.ToString();
        var author = (m.Arr("authors") ?? []).Select(a => a.Str("name")).FirstOrDefault(n => n != null) ?? "";
        var page = m.Obj("links").Str("websiteUrl") ?? $"https://www.curseforge.com/minecraft/mc-mods/{slug}";
        return new ContentProject(ContentSourceType.CurseForge, id.ToString(), slug, m.Str("name") ?? slug, m.Str("summary") ?? "",
            author, m.Long("downloadCount"), m.Obj("logo").Str("thumbnailUrl"), page);
    }

    static readonly HashSet<string> LoaderNames = new(StringComparer.OrdinalIgnoreCase) { "Forge", "Fabric", "Quilt", "NeoForge" };

    static ContentFile? ParseFile(JsonNode? f)
    {
        var id = f.Long("id");
        if (id == 0) return null;
        var versions = (f.Arr("gameVersions") ?? []).Select(v => v?.GetValue<string>()).OfType<string>().ToList();
        var sha1 = (f.Arr("hashes") ?? []).FirstOrDefault(h => h.Long("algo") == 1).Str("value");
        var deps = (f.Arr("dependencies") ?? [])
            .Where(d => d.Long("relationType") is 2 or 3)
            .Select(d => new ContentDependency(d.Long("modId").ToString(), null, d.Long("relationType") == 3))
            .ToList();
        DateTimeOffset.TryParse(f.Str("fileDate"), out var published);
        var release = f.Long("releaseType") switch { 2 => "beta", 3 => "alpha", _ => "release" };
        return new ContentFile(ContentSourceType.CurseForge, f.Long("modId").ToString(), id.ToString(),
            f.Str("displayName") ?? f.Str("fileName") ?? id.ToString(),
            f.Str("fileName") ?? id + ".jar",
            f.Str("downloadUrl"),
            sha1,
            f.Long("fileLength"),
            versions.Where(v => char.IsDigit(v[0])).ToList(),
            versions.Where(LoaderNames.Contains).Select(v => v.ToLowerInvariant()).ToList(),
            release,
            published,
            deps);
    }
}
