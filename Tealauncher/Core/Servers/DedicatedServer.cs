using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Tealauncher.Core.Content;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;
using Tealauncher.Core.Minecraft;

namespace Tealauncher.Core.Servers;

public sealed class ServerConfig
{
    public string Name { get; set; } = "";
    public string MinecraftVersion { get; set; } = "";
    public LoaderType Loader { get; set; }
    public string? LoaderVersion { get; set; }
    public string? SourceInstance { get; set; }
    public int MaxMemory { get; set; } = 3072;
    public int Port { get; set; } = 25565;
    public string Motd { get; set; } = "Tealauncher server";
    public int MaxPlayers { get; set; } = 10;
    public string Difficulty { get; set; } = "normal";
    public string GameMode { get; set; } = "survival";
    public bool Pvp { get; set; } = true;
    public bool EulaAccepted { get; set; }
    public bool Installed { get; set; }
    public bool ShareWithFriends { get; set; } = true;
    public bool AllowLan { get; set; }
    public string? Platform { get; set; }
    public bool OnlineMode { get; set; }
    public bool Whitelist { get; set; }
    public int WorldBorder { get; set; }
    public bool SkinsMod { get; set; } = true;

    public bool IsPluginServer => Platform is "paper" or "purpur";
    public bool IsModServer => Platform == null && Loader != LoaderType.Vanilla;
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
}

public sealed class ServerInstance(string dir, ServerConfig config)
{
    public string Dir { get; } = dir;
    public ServerConfig Config { get; } = config;
    public string GameDir => Path.Combine(Dir, "server");
    public string ConfigPath => Path.Combine(Dir, "tealserver.json");
    public void Save() => JsonUtil.Save(ConfigPath, Config);
}

public static class ServerStore
{
    public static string Root => Path.Combine(AppPaths.Root, "servers");

    public static List<ServerInstance> LoadAll()
    {
        Directory.CreateDirectory(Root);
        var list = new List<ServerInstance>();
        foreach (var dir in Directory.GetDirectories(Root))
        {
            var config = JsonUtil.Load<ServerConfig>(Path.Combine(dir, "tealserver.json"));
            if (config != null) list.Add(new ServerInstance(dir, config));
        }
        return list.OrderBy(s => s.Config.Name).ToList();
    }

    public static int FreePort(IEnumerable<int> taken)
    {
        var used = taken.ToHashSet();
        for (var port = 25565; port < 25665; port++)
        {
            if (used.Contains(port)) continue;
            try
            {
                var l = new TcpListener(IPAddress.Loopback, port);
                l.Start();
                l.Stop();
                return port;
            }
            catch (SocketException)
            {
            }
        }
        return 25565;
    }

    public static ServerInstance CreateNew(string name, string mc, LoaderType loader, string? loaderVersion, string? platform, int port)
    {
        var dir = NewDir(name);
        var server = new ServerInstance(dir, new ServerConfig
        {
            Name = name,
            MinecraftVersion = mc,
            Loader = platform == null ? loader : LoaderType.Vanilla,
            LoaderVersion = platform == null ? loaderVersion : null,
            Platform = platform,
            Port = port,
            Motd = name
        });
        server.Save();
        return server;
    }

    static string NewDir(string name)
    {
        Directory.CreateDirectory(Root);
        var invalid = Path.GetInvalidFileNameChars();
        var folder = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (folder.Length == 0) folder = "server";
        var dir = Path.Combine(Root, folder);
        var n = 1;
        while (Directory.Exists(dir)) dir = Path.Combine(Root, $"{folder} ({n++})");
        Directory.CreateDirectory(Path.Combine(dir, "server"));
        return dir;
    }

    public static ServerInstance Create(Instance source, string name, int port)
    {
        Directory.CreateDirectory(Root);
        var invalid = Path.GetInvalidFileNameChars();
        var folder = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        if (folder.Length == 0) folder = "server";
        var dir = Path.Combine(Root, folder);
        var n = 1;
        while (Directory.Exists(dir)) dir = Path.Combine(Root, $"{folder} ({n++})");
        Directory.CreateDirectory(Path.Combine(dir, "server"));
        var server = new ServerInstance(dir, new ServerConfig
        {
            Name = name,
            MinecraftVersion = source.Config.MinecraftVersion,
            Loader = source.Config.Loader,
            LoaderVersion = source.Config.LoaderVersion,
            SourceInstance = source.Dir,
            Port = port,
            Motd = name
        });
        server.Save();
        return server;
    }
}

public static class ServerInstaller
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public static async Task<string> EnsureJavaAsync(ServerInstance server, IProgressSink sink, CancellationToken ct)
    {
        await VersionManifest.EnsureVersionJsonAsync(server.Config.MinecraftVersion, ct);
        var profile = VersionProfile.Load(server.Config.MinecraftVersion);
        return JavaRuntimes.ToConsoleJava(await JavaRuntimes.EnsureAsync(JavaRuntimes.ComponentFor(profile), sink, ct));
    }

    public static async Task InstallAsync(ServerInstance server, IProgressSink sink, CancellationToken ct)
    {
        var c = server.Config;
        var dir = server.GameDir;
        Directory.CreateDirectory(dir);
        var java = await EnsureJavaAsync(server, sink, ct);
        sink.Status(Loc.T("server_installing", ServerCores.Display(c)));
        if (c.Platform != null)
        {
            await ServerCores.DownloadPlatformAsync(c.Platform, c.MinecraftVersion, Path.Combine(dir, "server.jar"), ct);
        }
        else switch (c.Loader)
        {
            case LoaderType.Vanilla:
            {
                var json = JsonUtil.ReadObject(VersionProfile.JsonPath(c.MinecraftVersion));
                var server_ = json.Obj("downloads").Obj("server") ?? throw new InvalidOperationException(Loc.T("server_noServerJar", c.MinecraftVersion));
                await Net.DownloadFileAsync(new DownloadItem(server_.Str("url")!, Path.Combine(dir, "server.jar"), server_.Str("sha1"), server_.Long("size")), ct);
                break;
            }
            case LoaderType.Fabric:
            {
                var installers = await Net.GetJsonAsync("https://meta.fabricmc.net/v2/versions/installer", ct) as JsonArray;
                var installer = installers?.FirstOrDefault(i => i.Bool("stable") == true).Str("version") ?? installers?.FirstOrDefault().Str("version") ?? "1.0.1";
                await Net.DownloadFileAsync(new DownloadItem($"https://meta.fabricmc.net/v2/versions/loader/{c.MinecraftVersion}/{c.LoaderVersion}/{installer}/server/jar", Path.Combine(dir, "fabric-server-launch.jar")), ct);
                break;
            }
            case LoaderType.Quilt:
            {
                var installerPath = Path.Combine(AppPaths.Cache, "installers", "quilt-installer.jar");
                await Net.DownloadFileAsync(new DownloadItem("https://quiltmc.org/api/v1/download-latest-installer/java-universal", installerPath), ct);
                await RunAsync(java, ["-jar", installerPath, "install", "server", c.MinecraftVersion, c.LoaderVersion ?? "", "--download-server", "--install-dir=."], dir, sink, ct);
                if (!File.Exists(Path.Combine(dir, "quilt-server-launch.jar"))) throw new InvalidOperationException(Loc.T("server_installFailed", -1));
                break;
            }
            case LoaderType.Forge or LoaderType.NeoForge:
            {
                var installerPath = Path.Combine(AppPaths.Cache, "installers", $"{c.Loader.ToString().ToLowerInvariant()}-{c.LoaderVersion}-installer.jar");
                if (!File.Exists(installerPath))
                    await Net.DownloadFileAsync(new DownloadItem(LoaderCatalog.InstallerUrl(c.Loader, c.LoaderVersion!), installerPath), ct);
                await RunAsync(java, ["-jar", installerPath, "--installServer", dir], dir, sink, ct);
                break;
            }
        }
        await CopyContentAsync(server, sink, ct);
        if (c.SkinsMod) await ServerContent.EnsureSkinsModAsync(server, sink, ct);
        WriteProperties(server);
        c.Installed = true;
        server.Save();
    }

    static async Task RunAsync(string java, IEnumerable<string> args, string workDir, IProgressSink sink, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(java) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = workDir };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) sink.Log(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) sink.Log(e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException(Loc.T("server_installFailed", p.ExitCode));
    }

    static async Task CopyContentAsync(ServerInstance server, IProgressSink sink, CancellationToken ct)
    {
        if (server.Config.SourceInstance is not { } src) return;
        var sourceGame = Path.Combine(src, "minecraft");
        var modsDir = Path.Combine(sourceGame, "mods");
        if (Directory.Exists(modsDir))
        {
            var jars = Directory.GetFiles(modsDir, "*.jar");
            var clientOnly = await ClientOnlyAsync(jars, ct);
            var target = Path.Combine(server.GameDir, "mods");
            Directory.CreateDirectory(target);
            foreach (var jar in jars)
            {
                if (clientOnly.Contains(jar))
                {
                    sink.Log(Loc.T("server_skipClientMod", Path.GetFileName(jar)));
                    continue;
                }
                File.Copy(jar, Path.Combine(target, Path.GetFileName(jar)), true);
            }
        }
        foreach (var folder in new[] { "config", "defaultconfigs", "kubejs", "global_packs" })
        {
            var from = Path.Combine(sourceGame, folder);
            if (Directory.Exists(from)) CopyDir(from, Path.Combine(server.GameDir, folder));
        }
    }

    static async Task<HashSet<string>> ClientOnlyAsync(string[] jars, CancellationToken ct)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var byHash = jars.GroupBy(Net.Sha1Of, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var found = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var chunk in byHash.Keys.Chunk(200))
                foreach (var (h, f) in await ModrinthSource.Instance.LookupBySha1Async(chunk, ct)) found[h] = f;
            var ids = found.Values.Select(f => f.ProjectId).Distinct().ToList();
            var sides = new Dictionary<string, string>();
            foreach (var chunk in ids.Chunk(100))
            {
                var url = "https://api.modrinth.com/v2/projects?ids=" + Uri.EscapeDataString(System.Text.Json.JsonSerializer.Serialize(chunk));
                foreach (var p in (await Net.GetJsonAsync(url, ct) as JsonArray) ?? [])
                    if (p.Str("id") is { } id) sides[id] = p.Str("server_side") ?? "";
            }
            foreach (var (hash, file) in found)
                if (sides.GetValueOrDefault(file.ProjectId) == "unsupported") result.UnionWith(byHash[hash]);
        }
        catch (Exception)
        {
        }
        return result;
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    public static void WriteProperties(ServerInstance server)
    {
        var c = server.Config;
        var path = Path.Combine(server.GameDir, "server.properties");
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
        void Set(string key, string value)
        {
            var i = lines.FindIndex(l => l.StartsWith(key + "=", StringComparison.Ordinal));
            if (i >= 0) lines[i] = key + "=" + value;
            else lines.Add(key + "=" + value);
        }
        Set("server-port", c.Port.ToString());
        Set("online-mode", c.OnlineMode ? "true" : "false");
        Set("white-list", c.Whitelist ? "true" : "false");
        Set("enforce-whitelist", c.Whitelist ? "true" : "false");
        Set("motd", c.Motd.Replace("\n", " "));
        Set("max-players", c.MaxPlayers.ToString());
        Set("difficulty", c.Difficulty);
        Set("gamemode", c.GameMode);
        Set("pvp", c.Pvp ? "true" : "false");
        Set("enforce-secure-profile", "false");
        if (!c.AllowLan) Set("server-ip", "127.0.0.1");
        else lines.RemoveAll(l => l.StartsWith("server-ip=", StringComparison.Ordinal));
        File.WriteAllLines(path, lines);
        File.WriteAllText(Path.Combine(server.GameDir, "eula.txt"), "eula=" + (c.EulaAccepted ? "true" : "false") + "\n");
    }

    static (string? Url, string? Sha1, string? File, bool Flag) Log4jFix(string mc)
    {
        var parts = mc.Split('.');
        if (parts.Length < 2 || parts[0] != "1" || !int.TryParse(parts[1], out var minor)) return (null, null, null, false);
        var patch = parts.Length > 2 && int.TryParse(parts[2], out var p) ? p : 0;
        return minor switch
        {
            >= 7 and <= 11 => ("https://launcher.mojang.com/v1/objects/4bb89a97a66f350bc9f73b3ca8509632682aea2e/log4j2_17-111.xml", "4bb89a97a66f350bc9f73b3ca8509632682aea2e", "log4j2_17-111.xml", false),
            >= 12 and <= 16 => ("https://launcher.mojang.com/v1/objects/02937d122c86ce73319ef9975b58896fc1b491d1/log4j2_112-116.xml", "02937d122c86ce73319ef9975b58896fc1b491d1", "log4j2_112-116.xml", false),
            17 => (null, null, null, true),
            18 when patch == 0 => (null, null, null, true),
            _ => (null, null, null, false)
        };
    }

    public static async Task EnsureLog4jPatchAsync(ServerInstance server, CancellationToken ct)
    {
        var fix = Log4jFix(server.Config.MinecraftVersion);
        if (fix.Url == null) return;
        var path = Path.Combine(server.GameDir, fix.File!);
        if (File.Exists(path) && string.Equals(Net.Sha1Of(path), fix.Sha1, StringComparison.OrdinalIgnoreCase)) return;
        await Net.DownloadFileAsync(new DownloadItem(fix.Url, path, fix.Sha1), ct);
    }

    public static List<string> LaunchArgs(ServerInstance server)
    {
        var c = server.Config;
        var dir = server.GameDir;
        var args = new List<string> { $"-Xmx{c.MaxMemory}M", $"-Xms{Math.Min(1024, c.MaxMemory)}M", "-Dlog4j2.formatMsgNoLookups=true" };
        var log4j = Log4jFix(c.MinecraftVersion);
        if (log4j.File != null)
        {
            if (!File.Exists(Path.Combine(dir, log4j.File))) throw new InvalidOperationException(Loc.T("security_log4jMissing"));
            args.Add("-Dlog4j.configurationFile=" + log4j.File);
        }
        string? Find(string pattern) => Directory.GetFiles(dir, pattern).FirstOrDefault(f => !f.Contains("installer", StringComparison.OrdinalIgnoreCase));
        switch (c.Platform != null ? LoaderType.Vanilla : c.Loader)
        {
            case LoaderType.Fabric:
                args.AddRange(["-jar", "fabric-server-launch.jar"]);
                break;
            case LoaderType.Quilt:
                args.AddRange(["-jar", Find("quilt-server-launch*.jar") ?? "quilt-server-launch.jar"]);
                break;
            case LoaderType.Forge or LoaderType.NeoForge:
            {
                var argsFile = Directory.Exists(Path.Combine(dir, "libraries"))
                    ? Directory.GetFiles(Path.Combine(dir, "libraries"), OperatingSystem.IsWindows() ? "win_args.txt" : "unix_args.txt", SearchOption.AllDirectories).FirstOrDefault()
                    : null;
                if (argsFile != null) args.Add("@" + Path.GetRelativePath(dir, argsFile));
                else args.AddRange(["-jar", Find("forge-*.jar") ?? Find("neoforge-*.jar") ?? Find("*universal*.jar") ?? "server.jar"]);
                break;
            }
            default:
                args.AddRange(["-jar", "server.jar"]);
                break;
        }
        args.Add("nogui");
        return args;
    }
}

public sealed class ServerProcess
{
    readonly Process _process;

    ServerProcess(Process process)
    {
        _process = process;
    }

    public event Action<string>? Output;
    public event Action? Ready;

    public int ProcessId => _process.Id;

    public long MemoryBytes
    {
        get
        {
            try
            {
                _process.Refresh();
                return _process.HasExited ? 0 : _process.WorkingSet64;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    public static string Message(string line)
    {
        var i = line.IndexOf("]: ", StringComparison.Ordinal);
        return i >= 0 ? line[(i + 3)..].TrimEnd() : line.TrimEnd();
    }

    public async Task<string?> RequestAsync(string command, Func<string, bool> match, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(string line)
        {
            var m = Message(line);
            if (match(m)) tcs.TrySetResult(m);
        }
        Output += Handler;
        try
        {
            SendCommand(command);
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
            return done == tcs.Task ? tcs.Task.Result : null;
        }
        finally
        {
            Output -= Handler;
        }
    }
    public event Action<int>? Exited;
    public bool IsRunning => !_process.HasExited;
    public DateTimeOffset Started { get; } = DateTimeOffset.Now;

    public static ServerProcess Start(ServerInstance server, string java)
    {
        ServerInstaller.WriteProperties(server);
        var psi = new ProcessStartInfo(java)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            WorkingDirectory = server.GameDir
        };
        foreach (var a in ServerInstaller.LaunchArgs(server)) psi.ArgumentList.Add(a);
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var sp = new ServerProcess(process);
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            sp.Output?.Invoke(e.Data);
            if (e.Data.Contains("Done (") && e.Data.Contains("For help")) sp.Ready?.Invoke();
        };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) sp.Output?.Invoke(e.Data); };
        process.Exited += (_, _) =>
        {
            process.WaitForExit();
            sp.Exited?.Invoke(process.ExitCode);
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return sp;
    }

    public void SendCommand(string command)
    {
        try
        {
            if (!_process.HasExited) _process.StandardInput.WriteLine(command.TrimStart('/'));
        }
        catch (Exception)
        {
        }
    }

    public async Task StopAsync()
    {
        SendCommand("stop");
        var exited = _process.WaitForExitAsync();
        if (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(40))) != exited)
        {
            try
            {
                _process.Kill(true);
            }
            catch (Exception)
            {
            }
        }
    }
}
