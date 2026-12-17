using System.Text.Json.Nodes;
using Tealauncher.Core.Minecraft;

namespace Tealauncher.Core.Loaders;

public static class LoaderInstaller
{
    public static async Task<string> InstallAsync(LoaderType type, string mc, string? loaderId, IProgressSink sink, CancellationToken ct)
    {
        await VersionManifest.EnsureVersionJsonAsync(mc, ct);
        if (type == LoaderType.Vanilla) return mc;
        if (string.IsNullOrEmpty(loaderId)) throw new InvalidOperationException(Loc.T("error.noLoaderVersion"));

        sink.Status(Loc.T("status.installingLoader", LoaderNames.Display(type), loaderId));
        return type switch
        {
            LoaderType.Fabric => await FabricLikeAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}/{loaderId}/profile/json", $"fabric-loader-{loaderId}-{mc}", ct),
            LoaderType.Quilt => await FabricLikeAsync($"https://meta.quiltmc.org/v3/versions/loader/{mc}/{loaderId}/profile/json", $"quilt-loader-{loaderId}-{mc}", ct),
            LoaderType.Forge or LoaderType.NeoForge => await ForgeInstaller.InstallAsync(type, mc, loaderId, sink, ct),
            _ => mc
        };
    }

    static async Task<string> FabricLikeAsync(string url, string expectedId, CancellationToken ct)
    {
        if (File.Exists(VersionProfile.JsonPath(expectedId))) return expectedId;
        var json = await Net.GetJsonAsync(url, ct) as JsonObject ?? throw new InvalidDataException(url);
        var id = json.Str("id") ?? expectedId;
        var path = VersionProfile.JsonPath(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), ct);
        return id;
    }
}
