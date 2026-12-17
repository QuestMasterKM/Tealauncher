using Tealauncher.Core.Instances;

namespace Tealauncher.Core.Content;

public sealed class InstalledContent
{
    public ContentSourceType Source { get; set; }
    public ContentKind Kind { get; set; }
    public string ProjectId { get; set; } = "";
    public string FileId { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Title { get; set; } = "";
}

public sealed class ContentIndex
{
    public List<InstalledContent> Items { get; set; } = [];
}

public sealed record PlannedInstall(ContentProject Project, ContentFile File);

public static class ContentInstaller
{
    static string IndexPath(Instance instance) => Path.Combine(instance.Dir, "content.json");

    public static ContentIndex LoadIndex(Instance instance) => JsonUtil.Load<ContentIndex>(IndexPath(instance)) ?? new ContentIndex();

    public static void SaveIndex(Instance instance, ContentIndex index) => JsonUtil.Save(IndexPath(instance), index);

    static bool FileStillThere(Instance instance, InstalledContent item)
    {
        if (!SafePaths.IsPlainFileName(item.FileName)) return false;
        var path = Path.Combine(instance.GameDir, ContentFolders.For(item.Kind), item.FileName);
        return File.Exists(path) || File.Exists(path + ".disabled");
    }

    public static async Task<HashSet<string>> InstalledProjectIdsAsync(Instance instance, ContentSourceType source, ContentKind kind, CancellationToken ct)
    {
        var index = LoadIndex(instance);
        var ids = index.Items.Where(i => i.Source == source && FileStillThere(instance, i)).Select(i => i.ProjectId).ToHashSet();
        if (source != ContentSourceType.Modrinth) return ids;

        var dir = Path.Combine(instance.GameDir, ContentFolders.For(kind));
        if (!Directory.Exists(dir)) return ids;
        var tracked = index.Items.Select(i => i.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var untracked = Directory.GetFiles(dir)
            .Where(f => !tracked.Contains(Path.GetFileName(f)) && !tracked.Contains(Path.GetFileName(f).Replace(".disabled", "")))
            .Where(f => f.EndsWith(".jar") || f.EndsWith(".zip") || f.EndsWith(".disabled"))
            .ToList();
        if (untracked.Count == 0) return ids;
        try
        {
            var hashes = untracked.Select(Net.Sha1Of).ToList();
            var found = await ModrinthSource.Instance.LookupBySha1Async(hashes, ct);
            foreach (var file in found.Values) ids.Add(file.ProjectId);
        }
        catch (HttpRequestException)
        {
        }
        return ids;
    }

    public static async Task<List<PlannedInstall>> ResolveMissingDependenciesAsync(IContentSource source, Instance instance, ContentKind kind, ContentFile root, CancellationToken ct)
    {
        var installed = await InstalledProjectIdsAsync(instance, source.Type, kind, ct);
        var planned = new List<PlannedInstall>();
        var seen = new HashSet<string>(installed) { root.ProjectId };
        var queue = new Queue<(ContentFile file, int depth)>();
        queue.Enqueue((root, 0));
        var config = instance.Config;
        while (queue.Count > 0)
        {
            var (file, depth) = queue.Dequeue();
            if (depth > 6) continue;
            foreach (var dep in file.Dependencies.Where(d => d.Required))
            {
                if (!seen.Add(dep.ProjectId)) continue;
                ContentFile? depFile = null;
                if (dep.FileId != null && source is ModrinthSource modrinth)
                {
                    try
                    {
                        depFile = await modrinth.GetVersionAsync(dep.FileId, ct);
                    }
                    catch (HttpRequestException)
                    {
                    }
                }
                if (depFile == null)
                {
                    var files = await source.GetFilesAsync(dep.ProjectId, kind, config.MinecraftVersion, config.Loader, ct);
                    depFile = files.FirstOrDefault(f => f.ReleaseType == "release") ?? files.FirstOrDefault();
                }
                if (depFile == null) continue;
                var project = await source.GetProjectAsync(dep.ProjectId, ct)
                    ?? new ContentProject(source.Type, dep.ProjectId, dep.ProjectId, dep.ProjectId, "", "", 0, null, "");
                planned.Add(new PlannedInstall(project, depFile));
                queue.Enqueue((depFile, depth + 1));
            }
        }
        return planned;
    }

    public static async Task InstallAsync(Instance instance, ContentKind kind, ContentProject project, ContentFile file, CancellationToken ct)
    {
        if (!file.IsDownloadable) throw new InvalidOperationException(Loc.T("content_notDownloadable", project.Title));
        if (!SafePaths.IsPlainFileName(file.FileName)) throw new InvalidDataException(Loc.T("security_badFileName", file.FileName));
        var dir = instance.Subfolder(ContentFolders.For(kind));
        var target = Path.Combine(dir, file.FileName);
        await Net.DownloadFileAsync(new DownloadItem(file.Url!, target, file.Sha1, file.Size), ct);

        var index = LoadIndex(instance);
        foreach (var old in index.Items.Where(i => i.Source == file.Source && i.ProjectId == file.ProjectId).ToList())
        {
            if (SafePaths.IsPlainFileName(old.FileName) && !string.Equals(old.FileName, file.FileName, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(Path.Combine(dir, old.FileName));
                TryDelete(Path.Combine(dir, old.FileName + ".disabled"));
            }
            index.Items.Remove(old);
        }
        index.Items.Add(new InstalledContent
        {
            Source = file.Source,
            Kind = kind,
            ProjectId = file.ProjectId,
            FileId = file.FileId,
            FileName = file.FileName,
            Title = project.Title
        });
        SaveIndex(instance, index);
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
