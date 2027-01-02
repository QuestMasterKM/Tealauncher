namespace Tealauncher.Core.Instances;

public static class InstanceStore
{
    public static List<Instance> LoadAll()
    {
        var result = new List<Instance>();
        if (!Directory.Exists(AppPaths.Instances)) return result;
        foreach (var dir in Directory.GetDirectories(AppPaths.Instances))
        {
            var config = JsonUtil.Load<InstanceConfig>(Path.Combine(dir, "instance.json"));
            if (config == null) continue;
            if (string.IsNullOrWhiteSpace(config.Name)) config.Name = Path.GetFileName(dir);
            result.Add(new Instance(dir, config));
        }
        return result;
    }

    public static Instance Create(InstanceConfig config)
    {
        var dir = Path.Combine(AppPaths.Instances, UniqueFolderName(config.Name));
        Directory.CreateDirectory(Path.Combine(dir, "minecraft"));
        var instance = new Instance(dir, config);
        instance.Save();
        return instance;
    }

    public static Instance Copy(Instance source, string newName)
    {
        var dir = Path.Combine(AppPaths.Instances, UniqueFolderName(newName));
        CopyDirectory(source.Dir, dir);
        var config = JsonUtil.Load<InstanceConfig>(source.ConfigPath) ?? new InstanceConfig();
        config.Name = newName;
        config.Created = DateTimeOffset.Now;
        config.LastPlayed = null;
        config.TotalPlaySeconds = 0;
        config.LastSessionSeconds = 0;
        config.SyncedFrom = null;
        config.SharedBy = null;
        config.SharedName = null;
        var copy = new Instance(dir, config);
        copy.Save();
        return copy;
    }

    public static void Delete(Instance instance)
    {
        if (OperatingSystem.IsWindows())
        {
            RecycleBin.Send(instance.Dir);
        }
        else
        {
            Directory.Delete(instance.Dir, true);
        }
    }

    public static string UniqueFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (string.IsNullOrEmpty(clean)) clean = "instance";
        var candidate = clean;
        var n = 1;
        while (Directory.Exists(Path.Combine(AppPaths.Instances, candidate)))
            candidate = $"{clean} ({n++})";
        return candidate;
    }

    static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        foreach (var dir in Directory.GetDirectories(source))
        {
            if (Path.GetFileName(dir) == "natives") continue;
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }
}
