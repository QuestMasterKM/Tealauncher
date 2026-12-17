using System.Xml.Linq;

namespace Tealauncher.Core.Loaders;

public static class LoaderCatalog
{
    public const string ForgeMaven = "https://maven.minecraftforge.net/net/minecraftforge/forge/";
    public const string NeoForgeMaven = "https://maven.neoforged.net/releases/net/neoforged/neoforge/";
    public const string NeoForgeLegacyMaven = "https://maven.neoforged.net/releases/net/neoforged/forge/";

    public static async Task<IReadOnlyList<LoaderVersion>> GetVersionsAsync(LoaderType type, string mc, CancellationToken ct)
    {
        return type switch
        {
            LoaderType.Fabric => await FabricLikeAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}", "fabric_" + mc, ct),
            LoaderType.Quilt => await FabricLikeAsync($"https://meta.quiltmc.org/v3/versions/loader/{mc}", "quilt_" + mc, ct),
            LoaderType.Forge => await ForgeAsync(mc, ct),
            LoaderType.NeoForge => await NeoForgeAsync(mc, ct),
            _ => []
        };
    }

    static async Task<IReadOnlyList<LoaderVersion>> FabricLikeAsync(string url, string cacheName, CancellationToken ct)
    {
        System.Text.Json.Nodes.JsonNode json;
        try
        {
            json = await Net.GetJsonCachedAsync(url, Sanitize(cacheName) + ".json", ct);
        }
        catch (HttpRequestException)
        {
            return [];
        }
        if (json is not System.Text.Json.Nodes.JsonArray arr) return [];
        var list = new List<LoaderVersion>();
        foreach (var item in arr)
        {
            var loader = item.Obj("loader");
            var version = loader.Str("version");
            if (version == null) continue;
            var stable = !version.Contains('-');
            list.Add(new LoaderVersion(version, version, stable, false));
        }
        list.Sort((a, b) => VersionComparer.Instance.Compare(b.Id, a.Id));
        var firstStable = list.FirstOrDefault(v => v.Stable);
        if (firstStable != null) list[list.IndexOf(firstStable)] = firstStable with { Recommended = true };
        return list;
    }

    static async Task<IReadOnlyList<LoaderVersion>> ForgeAsync(string mc, CancellationToken ct)
    {
        var xmlFile = Path.Combine(AppPaths.Cache, "forge_maven_metadata.xml");
        string xml;
        try
        {
            xml = await Net.GetStringAsync(ForgeMaven + "maven-metadata.xml", ct);
            await File.WriteAllTextAsync(xmlFile, xml, ct);
        }
        catch (HttpRequestException) when (File.Exists(xmlFile))
        {
            xml = await File.ReadAllTextAsync(xmlFile, ct);
        }

        string? recommended = null, latest = null;
        try
        {
            var promos = await Net.GetJsonCachedAsync("https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json", "forge_promotions.json", ct);
            recommended = promos.Obj("promos").Str(mc + "-recommended");
            latest = promos.Obj("promos").Str(mc + "-latest");
        }
        catch (HttpRequestException)
        {
        }

        var prefix = mc + "-";
        var list = XDocument.Parse(xml).Descendants("version")
            .Select(e => e.Value.Trim())
            .Where(v => v.StartsWith(prefix, StringComparison.Ordinal))
            .Select(v =>
            {
                var display = v[prefix.Length..];
                var shortVer = display.Split('-')[0];
                return new LoaderVersion(v, display, true, shortVer == recommended || (recommended == null && shortVer == latest));
            })
            .ToList();
        list.Sort((a, b) => VersionComparer.Instance.Compare(b.Display, a.Display));
        return list;
    }

    static async Task<IReadOnlyList<LoaderVersion>> NeoForgeAsync(string mc, CancellationToken ct)
    {
        var list = new List<LoaderVersion>();
        if (mc == "1.20.1")
        {
            var legacy = await Net.GetJsonCachedAsync("https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/forge", "neoforge_legacy.json", ct);
            foreach (var v in legacy.Arr("versions") ?? [])
            {
                var id = v?.GetValue<string>();
                if (id == null || !id.StartsWith("1.20.1-", StringComparison.Ordinal)) continue;
                list.Add(new LoaderVersion(id, id["1.20.1-".Length..], true, false));
            }
        }
        else
        {
            var json = await Net.GetJsonCachedAsync("https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge", "neoforge.json", ct);
            foreach (var v in json.Arr("versions") ?? [])
            {
                var id = v?.GetValue<string>();
                if (id == null || NeoForgeMinecraftVersion(id) != mc) continue;
                list.Add(new LoaderVersion(id, id, !id.Contains("beta") && !id.Contains("alpha"), false));
            }
        }
        list.Sort((a, b) => VersionComparer.Instance.Compare(b.Id, a.Id));
        var firstStable = list.FirstOrDefault(v => v.Stable);
        if (firstStable != null) list[list.IndexOf(firstStable)] = firstStable with { Recommended = true };
        return list;
    }

    public static string? NeoForgeMinecraftVersion(string neoVersion)
    {
        var parts = neoVersion.Split('-')[0].Split('.');
        if (parts.Length < 3 || !int.TryParse(parts[0], out var major)) return null;
        if (major >= 25)
        {
            if (parts.Length < 4) return null;
            return parts[2] == "0" ? $"{parts[0]}.{parts[1]}" : $"{parts[0]}.{parts[1]}.{parts[2]}";
        }
        return parts[1] == "0" ? $"1.{major}" : $"1.{major}.{parts[1]}";
    }

    public static string InstallerUrl(LoaderType type, string id) => type switch
    {
        LoaderType.Forge => $"{ForgeMaven}{id}/forge-{id}-installer.jar",
        LoaderType.NeoForge when id.StartsWith("1.20.1-", StringComparison.Ordinal) => $"{NeoForgeLegacyMaven}{id}/forge-{id}-installer.jar",
        LoaderType.NeoForge => $"{NeoForgeMaven}{id}/neoforge-{id}-installer.jar",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    static string Sanitize(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_'));
}
