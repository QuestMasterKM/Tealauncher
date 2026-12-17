using System.Text.Json;
using System.Text.Json.Nodes;
using Tealauncher.Core.Content;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Servers;

public sealed record ServerProject(string Id, string Slug, string Title, string Description, string Author, long Downloads, string? IconUrl, string PageUrl);

public sealed record ServerFile(string Name, string Path, long Size, bool Enabled);

public static class ServerContent
{
    const string Api = "https://api.modrinth.com/v2/";

    public static bool Supported(ServerConfig c) => c.IsPluginServer || c.IsModServer;

    public static string Folder(ServerInstance server) =>
        Path.Combine(server.GameDir, server.Config.IsPluginServer ? "plugins" : "mods");

    public static IReadOnlyList<string> Loaders(ServerConfig c) => c.Platform switch
    {
        "paper" => ["paper", "spigot", "bukkit"],
        "purpur" => ["purpur", "paper", "spigot", "bukkit"],
        _ => c.Loader switch
        {
            LoaderType.Fabric => ["fabric"],
            LoaderType.Quilt => ["quilt", "fabric"],
            LoaderType.Forge => ["forge"],
            LoaderType.NeoForge => ["neoforge"],
            _ => []
        }
    };

    public static List<ServerFile> Installed(ServerInstance server)
    {
        var dir = Folder(server);
        if (!Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir)
            .Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
            .Select(f => new ServerFile(Path.GetFileName(f), f, new FileInfo(f).Length, f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static void SetEnabled(ServerFile file, bool enabled)
    {
        if (file.Enabled == enabled) return;
        var target = enabled ? file.Path[..^".disabled".Length] : file.Path + ".disabled";
        File.Move(file.Path, target, true);
    }

    public static async Task<List<ServerProject>> SearchAsync(ServerConfig c, string text, int offset, CancellationToken ct)
    {
        var loaders = Loaders(c);
        if (loaders.Count == 0) return [];
        var facets = new List<List<string>>
        {
            new() { "project_type:" + (c.IsPluginServer ? "plugin" : "mod") },
            loaders.Select(l => "categories:" + l).ToList(),
            new() { "versions:" + c.MinecraftVersion }
        };
        if (!c.IsPluginServer) facets.Add(["server_side:required", "server_side:optional"]);
        var index = string.IsNullOrWhiteSpace(text) ? "downloads" : "relevance";
        var url = $"{Api}search?query={Uri.EscapeDataString(text)}&limit=30&offset={offset}&index={index}&facets={Uri.EscapeDataString(JsonSerializer.Serialize(facets))}";
        var json = await Net.GetJsonAsync(url, ct);
        var result = new List<ServerProject>();
        foreach (var hit in json.Arr("hits") ?? [])
        {
            if (hit.Str("project_id") is not { } id) continue;
            var slug = hit.Str("slug") ?? id;
            var icon = hit.Str("icon_url");
            result.Add(new ServerProject(id, slug, hit.Str("title") ?? slug, hit.Str("description") ?? "", hit.Str("author") ?? "", hit.Long("downloads"),
                string.IsNullOrEmpty(icon) ? null : icon, $"https://modrinth.com/{hit.Str("project_type") ?? "mod"}/{slug}"));
        }
        return result;
    }

    static async Task<JsonObject?> BestVersionAsync(ServerConfig c, string projectId, CancellationToken ct)
    {
        var loaders = JsonSerializer.Serialize(Loaders(c));
        var versions = JsonSerializer.Serialize(new[] { c.MinecraftVersion });
        var url = $"{Api}project/{Uri.EscapeDataString(projectId)}/version?loaders={Uri.EscapeDataString(loaders)}&game_versions={Uri.EscapeDataString(versions)}";
        var list = (await Net.GetJsonAsync(url, ct)) as JsonArray ?? [];
        var all = list.OfType<JsonObject>().ToList();
        return all.FirstOrDefault(v => v.Str("version_type") == "release") ?? all.FirstOrDefault();
    }

    public static async Task<List<string>> InstallAsync(ServerInstance server, string projectId, IProgressSink sink, CancellationToken ct, HashSet<string>? seen = null)
    {
        seen ??= [];
        var installed = new List<string>();
        if (!seen.Add(projectId)) return installed;
        var c = server.Config;
        var version = await BestVersionAsync(c, projectId, ct) ?? throw new InvalidOperationException(Loc.T("server_content_noVersion", c.MinecraftVersion));
        var files = version.Arr("files")?.OfType<JsonObject>().ToList() ?? [];
        var file = files.FirstOrDefault(f => f.Bool("primary") == true) ?? files.FirstOrDefault() ?? throw new InvalidOperationException(Loc.T("server_content_noVersion", c.MinecraftVersion));
        var name = file.Str("filename") ?? "";
        var url = file.Str("url") ?? "";
        if (!SafePaths.IsPlainFileName(name) || !name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || !SafePaths.IsHttps(url, "modrinth.com"))
            throw new InvalidDataException(name);
        var dir = Folder(server);
        Directory.CreateDirectory(dir);
        if (!File.Exists(Path.Combine(dir, name)))
        {
            sink.Status(Loc.T("server_content_downloading", name));
            await Net.DownloadFileAsync(new DownloadItem(url, Path.Combine(dir, name), file["hashes"].Str("sha1"), file.Long("size")), ct);
            installed.Add(name);
        }
        foreach (var dep in version.Arr("dependencies")?.OfType<JsonObject>() ?? [])
        {
            if (dep.Str("dependency_type") != "required" || dep.Str("project_id") is not { } depId) continue;
            try
            {
                installed.AddRange(await InstallAsync(server, depId, sink, ct, seen));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                sink.Log(Loc.T("server_content_depFailed", depId, e.Message));
            }
        }
        return installed;
    }

    public static string? SkinsProject(ServerConfig c) => c.IsPluginServer ? "skinsrestorer" : c.IsModServer ? "skinrestorer" : null;

    public static bool HasSkinsMod(ServerInstance server)
    {
        var dir = Folder(server);
        return Directory.Exists(dir) && Directory.GetFiles(dir, "*.jar").Any(f => Path.GetFileName(f).Contains("skinrestorer", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(f).Contains("skinsrestorer", StringComparison.OrdinalIgnoreCase));
    }

    public static async Task EnsureSkinsModAsync(ServerInstance server, IProgressSink sink, CancellationToken ct)
    {
        if (SkinsProject(server.Config) is not { } project || HasSkinsMod(server)) return;
        try
        {
            await InstallAsync(server, project, sink, ct);
            sink.Log(Loc.T("server_skinsModInstalled"));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            sink.Log(Loc.T("server_skinsModFailed", e.Message));
        }
    }
}
