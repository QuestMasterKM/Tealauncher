using System.IO.Compression;
using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Instances;

public sealed class ArchivedInfo
{
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public string MinecraftVersion { get; set; } = "";
    public LoaderType Loader { get; set; } = LoaderType.Vanilla;
    public string Icon { get; set; } = "grass";
    public DateTimeOffset Archived { get; set; } = DateTimeOffset.Now;
    public long Size { get; set; }
}

public sealed record ArchivedInstance(string ZipPath, ArchivedInfo Info)
{
    public string InfoPath => Path.ChangeExtension(ZipPath, ".json");
    public string IconPath => Path.ChangeExtension(ZipPath, ".png");
}

public static class InstanceArchive
{
    public static string Dir => Path.Combine(AppPaths.Root, "archive");

    public static List<ArchivedInstance> LoadAll()
    {
        var result = new List<ArchivedInstance>();
        if (!Directory.Exists(Dir)) return result;
        foreach (var zip in Directory.GetFiles(Dir, "*.zip"))
        {
            var info = JsonUtil.Load<ArchivedInfo>(Path.ChangeExtension(zip, ".json"));
            if (info == null) continue;
            result.Add(new ArchivedInstance(zip, info));
        }
        return result;
    }

    public static ArchivedInstance Archive(Instance instance, IProgress<double>? progress = null)
    {
        Directory.CreateDirectory(Dir);
        var baseName = instance.FolderName;
        var zipPath = Path.Combine(Dir, baseName + ".zip");
        var n = 1;
        while (File.Exists(zipPath)) zipPath = Path.Combine(Dir, $"{baseName} ({n++}).zip");
        var tmp = zipPath + ".part";
        var files = Directory.GetFiles(instance.Dir, "*", SearchOption.AllDirectories)
            .Where(f => !IsNatives(instance.Dir, f)).ToList();
        try
        {
            using (var stream = File.Create(tmp))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                for (var i = 0; i < files.Count; i++)
                {
                    var rel = Path.GetRelativePath(instance.Dir, files[i]).Replace('\\', '/');
                    zip.CreateEntryFromFile(files[i], rel, CompressionLevel.Optimal);
                    progress?.Report((double)(i + 1) / Math.Max(1, files.Count));
                }
            }
            using (var check = ZipFile.OpenRead(tmp))
                if (check.Entries.Count != files.Count) throw new IOException("archive check failed");
            File.Move(tmp, zipPath);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
        var info = new ArchivedInfo
        {
            Name = instance.Config.Name,
            Group = instance.Config.Group,
            MinecraftVersion = instance.Config.MinecraftVersion,
            Loader = instance.Config.Loader,
            Icon = instance.Config.Icon,
            Size = new FileInfo(zipPath).Length
        };
        var archived = new ArchivedInstance(zipPath, info);
        JsonUtil.Save(archived.InfoPath, info);
        if (File.Exists(instance.IconPath)) File.Copy(instance.IconPath, archived.IconPath, true);
        Directory.Delete(instance.Dir, true);
        return archived;
    }

    public static Instance Restore(ArchivedInstance archived, IProgress<double>? progress = null)
    {
        var dir = Path.Combine(AppPaths.Instances, InstanceStore.UniqueFolderName(archived.Info.Name));
        var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        try
        {
            using (var zip = ZipFile.OpenRead(archived.ZipPath))
            {
                var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
                for (var i = 0; i < entries.Count; i++)
                {
                    var target = Path.GetFullPath(Path.Combine(dir, entries[i].FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(entries[i].FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entries[i].ExtractToFile(target, true);
                    progress?.Report((double)(i + 1) / Math.Max(1, entries.Count));
                }
            }
            var config = JsonUtil.Load<InstanceConfig>(Path.Combine(dir, "instance.json")) ?? throw new InvalidDataException("instance.json");
            Directory.CreateDirectory(Path.Combine(dir, "minecraft"));
            var instance = new Instance(dir, config);
            TryDelete(archived.ZipPath);
            TryDelete(archived.InfoPath);
            TryDelete(archived.IconPath);
            return instance;
        }
        catch
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
            throw;
        }
    }

    public static void Delete(ArchivedInstance archived)
    {
        if (OperatingSystem.IsWindows()) RecycleBin.Send(archived.ZipPath);
        else File.Delete(archived.ZipPath);
        TryDelete(archived.InfoPath);
        TryDelete(archived.IconPath);
    }

    static bool IsNatives(string root, string file)
    {
        var rel = Path.GetRelativePath(root, file);
        return rel.StartsWith("natives" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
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
