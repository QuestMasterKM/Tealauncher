using System.Text.Json.Nodes;

namespace Tealauncher.Core.Minecraft;

public sealed record LibraryFile(string Name, string Path, string? Url, string? Sha1, long Size, bool IsNative, IReadOnlyList<string> ExtractExclude, IReadOnlyList<string> Mirrors)
{
    public DownloadItem? ToDownload() =>
        string.IsNullOrEmpty(Url) && Mirrors.Count == 0 ? null : new DownloadItem(Url ?? "", Path, Sha1, Size, Mirrors);
}

public static class LibraryResolver
{
    const string MojangLibraries = "https://libraries.minecraft.net/";
    static readonly string[] FallbackRepos =
    [
        "https://maven.minecraftforge.net/",
        "https://libraries.minecraft.net/",
        "https://maven.fabricmc.net/",
        "https://repo1.maven.org/maven2/"
    ];

    public static bool IsApplicable(JsonObject lib)
    {
        if (lib.Bool("clientreq") == false) return false;
        return Platform.RulesAllow(lib.Arr("rules"));
    }

    public static IEnumerable<LibraryFile> Resolve(JsonObject lib)
    {
        var name = lib.Str("name");
        if (name == null) yield break;
        var downloads = lib.Obj("downloads");
        var exclude = (lib.Obj("extract")?.Arr("exclude") ?? []).Select(e => e?.GetValue<string>() ?? "").Where(e => e != "").ToList();

        if (lib.Obj("natives") is { } natives)
        {
            var classifier = natives.Str(Platform.OsName)?.Replace("${arch}", Environment.Is64BitOperatingSystem ? "64" : "32");
            if (classifier != null)
            {
                if (downloads?.Obj("classifiers")?.Obj(classifier) is { } c)
                    yield return FromArtifact(name + ":" + classifier, c, true, exclude);
                else
                    yield return FromMaven(name + ":" + classifier, lib, true, exclude);
            }
            if (downloads?.Obj("artifact") is { } nativeArtifact)
                yield return FromArtifact(name, nativeArtifact, false, []);
            yield break;
        }

        if (downloads?.Obj("artifact") is { } artifact)
            yield return FromArtifact(name, artifact, false, []);
        else if (downloads == null)
            yield return FromMaven(name, lib, false, []);
    }

    static LibraryFile FromArtifact(string name, JsonObject artifact, bool native, IReadOnlyList<string> exclude)
    {
        var rel = artifact.Str("path") ?? Maven.ToPath(name);
        var url = artifact.Str("url");
        return new LibraryFile(name, AppPaths.Library(rel), url, artifact.Str("sha1"), artifact.Long("size"), native, exclude, []);
    }

    static LibraryFile FromMaven(string name, JsonObject lib, bool native, IReadOnlyList<string> exclude)
    {
        var rel = Maven.ToPath(name);
        var baseUrl = lib.Str("url");
        var mirrors = new List<string>();
        string url;
        if (string.IsNullOrEmpty(baseUrl))
        {
            url = MojangLibraries + rel;
        }
        else
        {
            url = baseUrl.TrimEnd('/') + "/" + rel;
            mirrors.AddRange(FallbackRepos.Select(r => r + rel).Where(u => u != url));
        }
        return new LibraryFile(name, AppPaths.Library(rel), url, lib.Str("sha1"), lib.Long("size"), native, exclude, mirrors);
    }
}
