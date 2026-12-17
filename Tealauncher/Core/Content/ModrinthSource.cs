using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Content;

public sealed class ModrinthSource : IContentSource
{
    const string Api = "https://api.modrinth.com/v2/";
    public static readonly ModrinthSource Instance = new();

    public ContentSourceType Type => ContentSourceType.Modrinth;
    public bool IsAvailable => true;

    static string ProjectType(ContentKind kind) => kind switch
    {
        ContentKind.ResourcePack => "resourcepack",
        ContentKind.ShaderPack => "shader",
        ContentKind.Modpack => "modpack",
        _ => "mod"
    };

    public async Task<IReadOnlyList<ContentProject>> SearchAsync(ContentQuery query, CancellationToken ct)
    {
        var facets = new List<List<string>> { new() { "project_type:" + ProjectType(query.Kind) } };
        if (!string.IsNullOrEmpty(query.GameVersion)) facets.Add(["versions:" + query.GameVersion]);
        if (query.Kind == ContentKind.Mod)
        {
            var loaders = ContentFolders.CompatibleLoaders(query.Loader, query.GameVersion ?? "");
            if (loaders.Count > 0) facets.Add(loaders.Select(l => "categories:" + l).ToList());
        }
        var index = string.IsNullOrWhiteSpace(query.Text) ? "downloads" : "relevance";
        var url = $"{Api}search?query={Uri.EscapeDataString(query.Text)}&limit={query.Limit}&offset={query.Offset}&index={index}&facets={Uri.EscapeDataString(JsonSerializer.Serialize(facets))}";
        var json = await Net.GetJsonAsync(url, ct);
        var result = new List<ContentProject>();
        foreach (var hit in json.Arr("hits") ?? [])
        {
            var id = hit.Str("project_id");
            if (id == null) continue;
            var slug = hit.Str("slug") ?? id;
            result.Add(new ContentProject(ContentSourceType.Modrinth, id, slug, hit.Str("title") ?? slug, hit.Str("description") ?? "",
                hit.Str("author") ?? "", hit.Long("downloads"), NullIfEmpty(hit.Str("icon_url")),
                $"https://modrinth.com/{hit.Str("project_type") ?? "mod"}/{slug}"));
        }
        return result;
    }

    public async Task<ContentProject?> GetProjectAsync(string projectId, CancellationToken ct)
    {
        try
        {
            var p = await Net.GetJsonAsync(Api + "project/" + Uri.EscapeDataString(projectId), ct);
            var id = p.Str("id") ?? projectId;
            var slug = p.Str("slug") ?? id;
            return new ContentProject(ContentSourceType.Modrinth, id, slug, p.Str("title") ?? slug, p.Str("description") ?? "",
                "", p.Long("downloads"), NullIfEmpty(p.Str("icon_url")), $"https://modrinth.com/{p.Str("project_type") ?? "mod"}/{slug}");
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<ContentFile>> GetFilesAsync(string projectId, ContentKind kind, string? gameVersion, LoaderType loader, CancellationToken ct)
    {
        var url = new StringBuilder(Api + "project/" + Uri.EscapeDataString(projectId) + "/version?");
        if (kind == ContentKind.Mod)
        {
            var loaders = ContentFolders.CompatibleLoaders(loader, gameVersion ?? "");
            if (loaders.Count > 0) url.Append("loaders=").Append(Uri.EscapeDataString(JsonSerializer.Serialize(loaders))).Append('&');
        }
        if (!string.IsNullOrEmpty(gameVersion))
            url.Append("game_versions=").Append(Uri.EscapeDataString(JsonSerializer.Serialize(new[] { gameVersion })));
        var json = await Net.GetJsonAsync(url.ToString(), ct);
        return (json as JsonArray ?? []).Select(ParseVersion).OfType<ContentFile>().ToList();
    }

    public async Task<ContentFile?> GetVersionAsync(string versionId, CancellationToken ct)
    {
        var json = await Net.GetJsonAsync(Api + "version/" + Uri.EscapeDataString(versionId), ct);
        return ParseVersion(json);
    }

    public async Task<Dictionary<string, ContentFile>> LookupBySha1Async(IReadOnlyCollection<string> hashes, CancellationToken ct)
    {
        var result = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
        if (hashes.Count == 0) return result;
        var body = new JsonObject { ["hashes"] = new JsonArray(hashes.Select(h => (JsonNode)JsonValue.Create(h)!).ToArray()), ["algorithm"] = "sha1" };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await Net.Client.PostAsync(Api + "version_files", content, ct);
        if (!response.IsSuccessStatusCode) return result;
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
        foreach (var (hash, value) in json ?? new JsonObject())
        {
            if (value != null && ParseVersion(value) is { } file) result[hash] = file;
        }
        return result;
    }

    public async Task<Dictionary<string, ContentFile>> LatestBySha1Async(IReadOnlyCollection<string> hashes, string loader, string gameVersion, CancellationToken ct)
    {
        var result = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
        if (hashes.Count == 0) return result;
        var body = new JsonObject
        {
            ["hashes"] = new JsonArray(hashes.Select(h => (JsonNode)JsonValue.Create(h)!).ToArray()),
            ["algorithm"] = "sha1",
            ["loaders"] = new JsonArray(JsonValue.Create(loader)),
            ["game_versions"] = new JsonArray(JsonValue.Create(gameVersion))
        };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await Net.Client.PostAsync(Api + "version_files/update", content, ct);
        if (!response.IsSuccessStatusCode) return result;
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
        foreach (var (hash, value) in json ?? new JsonObject())
        {
            if (value != null && ParseVersion(value) is { } file) result[hash] = file;
        }
        return result;
    }

    public async Task<Dictionary<string, (string Title, string? IconUrl)>> ProjectsAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        var result = new Dictionary<string, (string, string?)>();
        if (ids.Count == 0) return result;
        var query = Uri.EscapeDataString(new JsonArray(ids.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()).ToJsonString());
        if (await Net.GetJsonAsync(Api + "projects?ids=" + query, ct) is not JsonArray arr) return result;
        foreach (var p in arr.OfType<JsonObject>())
            if (p.Str("id") is { } id) result[id] = (p.Str("title") ?? id, p.Str("icon_url"));
        return result;
    }

    static ContentFile? ParseVersion(JsonNode? v)
    {
        var id = v.Str("id");
        var projectId = v.Str("project_id");
        if (id == null || projectId == null) return null;
        var files = (v.Arr("files") ?? []).OfType<JsonObject>().ToList();
        var file = files.FirstOrDefault(f => f.Bool("primary") == true) ?? files.FirstOrDefault();
        if (file == null) return null;
        var deps = (v.Arr("dependencies") ?? []).OfType<JsonObject>()
            .Where(d => d.Str("project_id") != null && d.Str("dependency_type") is "required" or "optional")
            .Select(d => new ContentDependency(d.Str("project_id")!, d.Str("version_id"), d.Str("dependency_type") == "required"))
            .ToList();
        DateTimeOffset.TryParse(v.Str("date_published"), out var published);
        return new ContentFile(ContentSourceType.Modrinth, projectId, id,
            v.Str("version_number") ?? v.Str("name") ?? id,
            file.Str("filename") ?? id + ".jar",
            file.Str("url"),
            file.Obj("hashes").Str("sha1"),
            file.Long("size"),
            Strings(v.Arr("game_versions")),
            Strings(v.Arr("loaders")),
            v.Str("version_type") ?? "release",
            published,
            deps);
    }

    static List<string> Strings(JsonArray? arr) => (arr ?? []).Select(x => x?.GetValue<string>()).OfType<string>().ToList();

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
