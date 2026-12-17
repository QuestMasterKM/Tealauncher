using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Content;

public enum ContentKind
{
    Mod,
    ResourcePack,
    ShaderPack,
    Modpack
}

public enum ContentSourceType
{
    Modrinth,
    CurseForge
}

public sealed record ContentProject(
    ContentSourceType Source,
    string Id,
    string Slug,
    string Title,
    string Description,
    string Author,
    long Downloads,
    string? IconUrl,
    string PageUrl);

public sealed record ContentDependency(string ProjectId, string? FileId, bool Required);

public sealed record ContentFile(
    ContentSourceType Source,
    string ProjectId,
    string FileId,
    string DisplayName,
    string FileName,
    string? Url,
    string? Sha1,
    long Size,
    IReadOnlyList<string> GameVersions,
    IReadOnlyList<string> Loaders,
    string ReleaseType,
    DateTimeOffset Published,
    IReadOnlyList<ContentDependency> Dependencies)
{
    public bool IsDownloadable => !string.IsNullOrEmpty(Url);

    public string Label
    {
        get
        {
            var type = ReleaseType switch { "beta" => " (beta)", "alpha" => " (alpha)", _ => "" };
            return $"{DisplayName}{type}  •  {string.Join(", ", GameVersions.Take(4))}";
        }
    }
}

public sealed record ContentQuery(ContentKind Kind, string Text, string? GameVersion, LoaderType Loader, int Offset, int Limit = 30);

public interface IContentSource
{
    ContentSourceType Type { get; }
    bool IsAvailable { get; }
    Task<IReadOnlyList<ContentProject>> SearchAsync(ContentQuery query, CancellationToken ct);
    Task<IReadOnlyList<ContentFile>> GetFilesAsync(string projectId, ContentKind kind, string? gameVersion, LoaderType loader, CancellationToken ct);
    Task<ContentProject?> GetProjectAsync(string projectId, CancellationToken ct);
}

public static class ContentFolders
{
    public static string For(ContentKind kind) => kind switch
    {
        ContentKind.ResourcePack => "resourcepacks",
        ContentKind.ShaderPack => "shaderpacks",
        _ => "mods"
    };

    public static IReadOnlyList<string> CompatibleLoaders(LoaderType loader, string mc) => loader switch
    {
        LoaderType.Fabric => ["fabric"],
        LoaderType.Quilt => ["quilt", "fabric"],
        LoaderType.Forge => ["forge"],
        LoaderType.NeoForge when mc == "1.20.1" => ["neoforge", "forge"],
        LoaderType.NeoForge => ["neoforge"],
        _ => []
    };
}
