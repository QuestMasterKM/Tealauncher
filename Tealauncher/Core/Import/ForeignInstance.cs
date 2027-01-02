using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Import;

public sealed class ForeignInstance
{
    public required string Launcher { get; init; }
    public required string Dir { get; init; }
    public required string Name { get; init; }
    public string Group { get; init; } = "";
    public string? MinecraftVersion { get; init; }
    public LoaderType Loader { get; init; }
    public string? LoaderVersion { get; init; }
    public string? GameDir { get; init; }
    public string? IconFile { get; init; }
    public string IconKind { get; init; } = "grass";
    public bool Suggested { get; init; } = true;
    public Func<string, bool, bool>? Skip { get; init; }
    public required InstanceConfig Template { get; init; }
    public List<string> Problems { get; } = [];
}

public static class ForeignImport
{
    public static async Task ResolveLoaderVersionAsync(ForeignInstance p, InstanceConfig config, CancellationToken ct)
    {
        if (p.Loader != LoaderType.Forge || p.MinecraftVersion == null || p.LoaderVersion == null) return;
        try
        {
            var versions = await LoaderCatalog.GetVersionsAsync(LoaderType.Forge, p.MinecraftVersion, ct);
            if (versions.Any(v => v.Id == p.LoaderVersion)) return;
            var match = versions.FirstOrDefault(v => v.Id.StartsWith(p.LoaderVersion + "-", StringComparison.Ordinal));
            if (match != null) config.LoaderVersion = match.Id;
        }
        catch (Exception)
        {
        }
    }

    public static async Task<Instance> ImportAsync(ForeignInstance p, IProgressSink sink, CancellationToken ct)
    {
        var config = Clone(p.Template);
        await ResolveLoaderVersionAsync(p, config, ct);
        var instance = InstanceStore.Create(config);
        try
        {
            if (p.GameDir != null) await CopyTreeAsync(p, p.GameDir, instance.GameDir, sink, ct);
            if (p.IconFile != null) File.Copy(p.IconFile, instance.IconPath, true);
            instance.Save();
            return instance;
        }
        catch
        {
            try
            {
                Directory.Delete(instance.Dir, true);
            }
            catch (IOException)
            {
            }
            throw;
        }
    }

    static async Task CopyTreeAsync(ForeignInstance p, string source, string target, IProgressSink sink, CancellationToken ct)
    {
        var files = Files(p).Select(f => f.FullName).ToList();
        long total = 0;
        foreach (var f in files)
        {
            try { total += new FileInfo(f).Length; } catch (IOException) { }
        }
        long done = 0;
        var buffer = new byte[1 << 20];
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(source, file);
            var dst = Path.Combine(target, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            try
            {
                await using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                await using (var output = File.Create(dst))
                {
                    int read;
                    while ((read = await input.ReadAsync(buffer, ct)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), ct);
                        done += read;
                        if (total > 0) sink.Progress((double)done / total);
                    }
                }
                File.SetLastWriteTimeUtc(dst, File.GetLastWriteTimeUtc(file));
            }
            catch (IOException e)
            {
                sink.Log(rel + ": " + e.Message);
            }
            catch (UnauthorizedAccessException e)
            {
                sink.Log(rel + ": " + e.Message);
            }
        }
    }

    static IEnumerable<FileInfo> Files(ForeignInstance p)
    {
        if (p.GameDir == null || !Directory.Exists(p.GameDir)) yield break;
        var deep = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var entry in new DirectoryInfo(p.GameDir).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
        {
            if (p.Skip?.Invoke(entry.Name, entry is DirectoryInfo) == true) continue;
            if (entry is FileInfo file) yield return file;
            else if (entry is DirectoryInfo dir)
                foreach (var inner in dir.EnumerateFiles("*", deep)) yield return inner;
        }
    }

    public static long Size(ForeignInstance p, CancellationToken ct)
    {
        long size = 0;
        try
        {
            foreach (var file in Files(p))
            {
                ct.ThrowIfCancellationRequested();
                size += file.Length;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return size;
    }

    static InstanceConfig Clone(InstanceConfig c) =>
        System.Text.Json.JsonSerializer.Deserialize<InstanceConfig>(System.Text.Json.JsonSerializer.Serialize(c, JsonUtil.Options), JsonUtil.Options)!;
}
