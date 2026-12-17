using System.Text.Json.Nodes;

namespace Tealauncher.Core.Minecraft;

public static class JavaRuntimes
{
    const string AllUrl = "https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";
    static readonly SemaphoreSlim Lock = new(1, 1);

    public static string ComponentFor(VersionProfile profile)
    {
        if (!string.IsNullOrEmpty(profile.JavaComponent)) return profile.JavaComponent;
        return profile.JavaMajor switch
        {
            >= 25 => "java-runtime-epsilon",
            >= 21 => "java-runtime-delta",
            >= 17 => "java-runtime-gamma",
            >= 16 => "java-runtime-alpha",
            _ => "jre-legacy"
        };
    }

    public static string JavaExecutable(string runtimeDir, bool console = false)
    {
        if (Platform.IsWindows) return Path.Combine(runtimeDir, "bin", console ? "java.exe" : "javaw.exe");
        if (Platform.IsMac) return Path.Combine(runtimeDir, "jre.bundle", "Contents", "Home", "bin", "java");
        return Path.Combine(runtimeDir, "bin", "java");
    }

    public static string ToConsoleJava(string java)
    {
        if (!Platform.IsWindows) return java;
        var dir = Path.GetDirectoryName(java);
        if (dir == null) return java;
        var console = Path.Combine(dir, "java.exe");
        return File.Exists(console) ? console : java;
    }

    public static async Task<string> EnsureAsync(string component, IProgressSink sink, CancellationToken ct)
    {
        var dir = Path.Combine(AppPaths.Runtimes, component);
        var marker = Path.Combine(dir, ".installed");
        var exe = JavaExecutable(dir);
        if (File.Exists(marker) && File.Exists(exe)) return exe;

        await Lock.WaitAsync(ct);
        try
        {
            if (File.Exists(marker) && File.Exists(exe)) return exe;
            sink.Status(Loc.T("status.java", component));
            var all = await Net.GetJsonCachedAsync(AllUrl, "java_runtimes.json", ct);
            var entries = all.Obj(Platform.RuntimeKey)?.Arr(component);
            if (entries == null || entries.Count == 0 || entries[0].Obj("manifest")?.Str("url") is not { } manifestUrl)
                throw new InvalidOperationException(Loc.T("error.javaUnavailable", component));

            var manifest = await Net.GetJsonAsync(manifestUrl, ct);
            var files = manifest.Obj("files") ?? new JsonObject();
            var downloads = new List<DownloadItem>();
            var executables = new List<string>();
            var links = new List<(string path, string target)>();
            foreach (var (rel, value) in files)
            {
                var path = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                switch (value.Str("type"))
                {
                    case "directory":
                        Directory.CreateDirectory(path);
                        break;
                    case "file":
                        if (value.Obj("downloads")?.Obj("raw") is { } raw && raw.Str("url") is { } url)
                        {
                            downloads.Add(new DownloadItem(url, path, raw.Str("sha1"), raw.Long("size")));
                            if (value.Bool("executable") == true) executables.Add(path);
                        }
                        break;
                    case "link":
                        if (value.Str("target") is { } target) links.Add((path, target));
                        break;
                }
            }

            await Net.DownloadAllAsync(downloads, sink, Loc.T("status.java", component), ct);

            foreach (var (path, target) in links)
            {
                if (File.Exists(path)) continue;
                var targetPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, target));
                if (!File.Exists(targetPath)) continue;
                if (Platform.IsWindows) File.Copy(targetPath, path, true);
                else File.CreateSymbolicLink(path, target);
            }

            if (!OperatingSystem.IsWindows())
            {
                foreach (var path in executables)
                    File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }

            if (!File.Exists(exe)) throw new FileNotFoundException(Loc.T("error.javaUnavailable", component), exe);
            await File.WriteAllTextAsync(marker, manifestUrl, ct);
            return exe;
        }
        finally
        {
            Lock.Release();
        }
    }
}
