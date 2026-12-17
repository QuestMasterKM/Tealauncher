using System.Text.Json.Nodes;
using Tealauncher.Core.Loaders;
using Tealauncher.Core.Minecraft;

namespace Tealauncher.Core.Servers;

public sealed record ServerCore(string Id, string Title, string Description, LoaderType Loader, string? Platform)
{
    public bool NeedsLoaderVersion => Platform == null && Loader != LoaderType.Vanilla;
    public override string ToString() => Title;
}

public static class ServerCores
{
    public static IReadOnlyList<ServerCore> All { get; } =
    [
        new("paper", "Paper", "server_core_paper", LoaderType.Vanilla, "paper"),
        new("purpur", "Purpur", "server_core_purpur", LoaderType.Vanilla, "purpur"),
        new("vanilla", "Vanilla", "server_core_vanilla", LoaderType.Vanilla, null),
        new("fabric", "Fabric", "server_core_fabric", LoaderType.Fabric, null),
        new("neoforge", "NeoForge", "server_core_neoforge", LoaderType.NeoForge, null),
        new("forge", "Forge", "server_core_forge", LoaderType.Forge, null),
        new("quilt", "Quilt", "server_core_quilt", LoaderType.Quilt, null)
    ];

    public static string Display(ServerConfig c) => c.Platform switch
    {
        "paper" => "Paper",
        "purpur" => "Purpur",
        _ => c.Loader == LoaderType.Vanilla ? "Vanilla" : LoaderNames.Display(c.Loader)
    };

    public static async Task<IReadOnlyList<string>> VersionsAsync(ServerCore core, CancellationToken ct)
    {
        switch (core.Platform)
        {
            case "paper":
            {
                var json = await Net.GetJsonAsync("https://fill.papermc.io/v3/projects/paper", ct);
                var result = new List<string>();
                if (json["versions"] is JsonObject groups)
                    foreach (var (_, list) in groups)
                        foreach (var v in list as JsonArray ?? [])
                            if (v?.ToString() is { } id && !id.Contains('-')) result.Add(id);
                return result.OrderByDescending(v => v, VersionComparer.Instance).ToList();
            }
            case "purpur":
            {
                var json = await Net.GetJsonAsync("https://api.purpurmc.org/v2/purpur", ct);
                return (json["versions"] as JsonArray ?? []).Select(v => v?.ToString() ?? "").Where(v => v.Length > 0)
                    .OrderByDescending(v => v, VersionComparer.Instance).ToList();
            }
            default:
                return (await VersionManifest.GetAsync(false, ct)).Where(v => v.IsRelease).Select(v => v.Id).ToList();
        }
    }

    public static async Task DownloadPlatformAsync(string platform, string mc, string path, CancellationToken ct)
    {
        if (platform == "paper")
        {
            var build = await Net.GetJsonAsync($"https://fill.papermc.io/v3/projects/paper/versions/{Uri.EscapeDataString(mc)}/builds/latest", ct);
            var file = build["downloads"]?["server:default"] ?? throw new InvalidOperationException(Loc.T("server_noServerJar", mc));
            var url = file.Str("url") ?? throw new InvalidOperationException(Loc.T("server_noServerJar", mc));
            if (!url.StartsWith("https://", StringComparison.Ordinal)) throw new InvalidOperationException(Loc.T("server_noServerJar", mc));
            var sha256 = file["checksums"]?.Str("sha256");
            var tmp = path + ".part";
            await Net.DownloadFileAsync(new DownloadItem(url, tmp), ct);
            if (sha256 != null && !string.Equals(Sha256(tmp), sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(tmp);
                throw new InvalidOperationException(Loc.T("server_badChecksum"));
            }
            File.Move(tmp, path, true);
            return;
        }
        if (platform == "purpur")
        {
            var info = await Net.GetJsonAsync($"https://api.purpurmc.org/v2/purpur/{Uri.EscapeDataString(mc)}/latest", ct);
            var md5 = info.Str("md5");
            var tmp = path + ".part";
            await Net.DownloadFileAsync(new DownloadItem($"https://api.purpurmc.org/v2/purpur/{Uri.EscapeDataString(mc)}/latest/download", tmp), ct);
            if (md5 != null)
            {
                using var s = File.OpenRead(tmp);
                var actual = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(s));
                s.Close();
                if (!string.Equals(actual, md5, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(tmp);
                    throw new InvalidOperationException(Loc.T("server_badChecksum"));
                }
            }
            File.Move(tmp, path, true);
            return;
        }
        throw new InvalidOperationException(platform);
    }

    static string Sha256(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(s));
    }
}
