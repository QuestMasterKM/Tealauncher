using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Tealauncher.Core.Instances;

public sealed record WorldBackup(string Path, string World, DateTime Time, long Size, bool Auto);

public static partial class WorldBackups
{
    const string TimeFormat = "yyyy-MM-dd_HH-mm-ss";
    const string AutoMark = ".auto";
    const int KeepAuto = 3;
    static readonly TimeSpan AutoEvery = TimeSpan.FromHours(20);

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d)_(.+?)(\.auto)?\.zip$")]
    private static partial Regex FileName();

    static string Dir(string gameDir) => Path.Combine(gameDir, "backups");

    public static List<WorldBackup> Of(string gameDir, string world)
    {
        var dir = Dir(gameDir);
        if (!Directory.Exists(dir)) return [];
        var result = new List<WorldBackup>();
        foreach (var file in new DirectoryInfo(dir).GetFiles("*.zip"))
            if (FileName().Match(file.Name) is { Success: true } m && m.Groups[2].Value.Equals(world, StringComparison.OrdinalIgnoreCase)
                && DateTime.TryParseExact(m.Groups[1].Value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                result.Add(new WorldBackup(file.FullName, world, time, file.Length, m.Groups[3].Success));
        return result.OrderByDescending(b => b.Time).ToList();
    }

    public static string Create(string gameDir, string worldDir, bool auto = false)
    {
        var world = Path.GetFileName(worldDir);
        Directory.CreateDirectory(Dir(gameDir));
        var time = DateTime.Now;
        string path;
        while (File.Exists(path = Path.Combine(Dir(gameDir), $"{time.ToString(TimeFormat, CultureInfo.InvariantCulture)}_{world}{(auto ? AutoMark : "")}.zip"))) time = time.AddSeconds(1);
        var part = path + ".part";
        try
        {
            using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
                foreach (var file in Directory.EnumerateFiles(worldDir, "*", SearchOption.AllDirectories))
                    if (Path.GetFileName(file) != "session.lock")
                        zip.CreateEntryFromFile(file, world + "/" + Path.GetRelativePath(worldDir, file).Replace('\\', '/'), CompressionLevel.Fastest);
            File.Move(part, path);
        }
        catch
        {
            File.Delete(part);
            throw;
        }
        return path;
    }

    public static void CreateDue(string gameDir)
    {
        var saves = Path.Combine(gameDir, "saves");
        if (!Directory.Exists(saves)) return;
        foreach (var world in Directory.GetDirectories(saves))
        {
            var level = new FileInfo(Path.Combine(world, "level.dat"));
            if (!level.Exists) continue;
            var name = Path.GetFileName(world);
            var last = Of(gameDir, name).FirstOrDefault();
            if (last != null && (DateTime.Now - last.Time < AutoEvery || level.LastWriteTime <= last.Time)) continue;
            Create(gameDir, world, true);
            foreach (var old in Of(gameDir, name).Where(b => b.Auto).Skip(KeepAuto)) File.Delete(old.Path);
        }
    }

    public static void Restore(string gameDir, WorldBackup backup)
    {
        var saves = Path.Combine(gameDir, "saves");
        var target = Path.Combine(saves, backup.World);
        var fresh = Unpack(backup.Path, saves, ".restore-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (Directory.Exists(target))
            {
                Create(gameDir, target);
                Directory.Delete(target, true);
            }
            Directory.Move(fresh, target);
        }
        catch
        {
            if (Directory.Exists(target) && Directory.Exists(fresh)) Directory.Delete(fresh, true);
            throw;
        }
    }

    public static string Unpack(string zipPath, string saves, string folder)
    {
        var target = Path.Combine(saves, folder);
        using var zip = ZipFile.OpenRead(zipPath);
        var level = zip.Entries.Where(e => e.Name == "level.dat").OrderBy(e => e.FullName.Length).FirstOrDefault() ?? throw new InvalidDataException(Loc.T("world_noLevel"));
        var prefix = level.FullName[..^level.Name.Length];
        try
        {
            foreach (var entry in zip.Entries)
            {
                if (entry.Name.Length == 0 || !entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var file = SafePaths.Combine(target, entry.FullName[prefix.Length..]) ?? throw new InvalidDataException(entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                entry.ExtractToFile(file, true);
            }
        }
        catch
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            throw;
        }
        return target;
    }
}
