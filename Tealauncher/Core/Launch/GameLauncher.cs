using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Tealauncher.Core.Accounts;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Loaders;
using Tealauncher.Core.Minecraft;

namespace Tealauncher.Core.Launch;

public sealed class GameSession
{
    public required Process Process { get; init; }
    public DateTimeOffset Started { get; } = DateTimeOffset.Now;
    public event Action<string, bool>? Output;
    public event Action<int>? Exited;
    public event Action<int?>? LanChanged;
    public int? LanPort { get; private set; }

    static readonly System.Text.RegularExpressions.Regex LanOpened = new(@"(?:Started (?:serving )?on|Published LAN server on port) (\d{2,5})\b");
    static readonly System.Text.RegularExpressions.Regex ServerStopped = new(@"Stopping server|Stopping singleplayer server|Unpublishing integrated server|Saving and pausing game");

    static readonly System.Text.RegularExpressions.Regex Joined = new(@"\[CHAT\] ([A-Za-z0-9_]{3,16}) (?:joined the game|присоедин)");

    void Inspect(string line)
    {
        var joined = Joined.Match(line);
        if (joined.Success) _ = Social.SkinService.ReportNamesAsync([joined.Groups[1].Value]);
        if (line.Contains("[CHAT]")) return;
        var m = LanOpened.Match(line);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var port))
        {
            LanPort = port;
            LanChanged?.Invoke(port);
        }
        else if (LanPort != null && ServerStopped.IsMatch(line) && !line.Contains("Saving and pausing"))
        {
            LanPort = null;
            LanChanged?.Invoke(null);
        }
    }

    public void Begin()
    {
        var outParser = new Log4jParser();
        var errParser = new Log4jParser();
        Process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            foreach (var line in outParser.Feed(e.Data))
            {
                Inspect(line);
                Output?.Invoke(line, false);
            }
        };
        Process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            foreach (var line in errParser.Feed(e.Data)) Output?.Invoke(line, true);
        };
        Process.EnableRaisingEvents = true;
        Process.Exited += (_, _) =>
        {
            Process.WaitForExit();
            Exited?.Invoke(Process.ExitCode);
        };
        Process.BeginOutputReadLine();
        Process.BeginErrorReadLine();
    }

    public void Kill()
    {
        try
        {
            if (!Process.HasExited) Process.Kill(true);
        }
        catch (InvalidOperationException)
        {
        }
    }
}

public static partial class GameLauncher
{
    public static async Task<(VersionProfile Profile, PreparedFiles Files, string Java)> PrepareAsync(Instance instance, IProgressSink sink, CancellationToken ct)
    {
        var config = instance.Config;
        sink.Status(Loc.T("status.checkingVersion"));
        var profileId = config.ProfileId;
        if (string.IsNullOrEmpty(profileId) || !File.Exists(VersionProfile.JsonPath(profileId)) || !ParentsPresent(profileId))
        {
            profileId = await LoaderInstaller.InstallAsync(config.Loader, config.MinecraftVersion, config.LoaderVersion, sink, ct);
            config.ProfileId = profileId;
            instance.Save();
        }
        var profile = VersionProfile.Load(profileId);
        var files = await GameFiles.EnsureAsync(profile, instance.GameDir, sink, ct);
        var java = !string.IsNullOrWhiteSpace(config.JavaPath) && File.Exists(config.JavaPath)
            ? config.JavaPath
            : await JavaRuntimes.EnsureAsync(JavaRuntimes.ComponentFor(profile), sink, ct);
        return (profile, files, java);
    }

    public static async Task<GameSession> LaunchAsync(Instance instance, Account account, IProgressSink sink, CancellationToken ct, string? joinServer = null, string? joinWorld = null, IEnumerable<string>? extraJvmArgs = null)
    {
        var config = instance.Config;
        Directory.CreateDirectory(instance.GameDir);
        if (account.Type == AccountType.Offline)
        {
            using var nameCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            nameCts.CancelAfter(TimeSpan.FromSeconds(6));
            bool? taken = null;
            try
            {
                taken = await Social.SocialApi.IsNameTakenAsync(account.Name, nameCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
            }
            if (taken == true) throw new InvalidOperationException(Loc.T("social_nickReserved", account.Name));
        }

        var (profile, files, java) = await PrepareAsync(instance, sink, ct);

        sink.Status(Loc.T("status.launching"));
        sink.Progress(-1);
        GameFiles.ExtractNatives(profile, instance.NativesDir);

        var settings = LauncherSettings.Current;
        var classpath = GameFiles.BuildClasspath(profile, files.ClientJar);
        var features = new Dictionary<string, bool>
        {
            ["has_custom_resolution"] = config.WindowWidth > 0 && config.WindowHeight > 0,
            ["is_quick_play_multiplayer"] = joinServer != null,
            ["is_quick_play_singleplayer"] = joinWorld != null
        };
        var vars = new Dictionary<string, string>
        {
            ["auth_player_name"] = account.Name,
            ["auth_uuid"] = account.Uuid,
            ["auth_access_token"] = account.AccessToken ?? "0",
            ["auth_session"] = account.AccessToken ?? "0",
            ["auth_xuid"] = "0",
            ["clientid"] = "0",
            ["user_type"] = account.Type == AccountType.Microsoft ? "msa" : "legacy",
            ["user_properties"] = "{}",
            ["version_name"] = profile.Id,
            ["version_type"] = AppInfo.Name,
            ["game_directory"] = instance.GameDir,
            ["assets_root"] = files.AssetsRoot,
            ["game_assets"] = files.GameAssets,
            ["assets_index_name"] = files.AssetIndexName,
            ["natives_directory"] = instance.NativesDir,
            ["launcher_name"] = AppInfo.Name,
            ["launcher_version"] = AppInfo.Version,
            ["classpath"] = string.Join(Platform.ClasspathSeparator, classpath),
            ["classpath_separator"] = Platform.ClasspathSeparator,
            ["library_directory"] = AppPaths.Libraries,
            ["resolution_width"] = (config.WindowWidth ?? 854).ToString(),
            ["resolution_height"] = (config.WindowHeight ?? 480).ToString(),
            ["quickPlayMultiplayer"] = joinServer ?? "",
            ["quickPlaySingleplayer"] = joinWorld ?? "",
            ["quickPlayPath"] = Path.Combine(instance.GameDir, "quickPlay", "log.json")
        };

        var args = new List<string>
        {
            $"-Xms{config.MinMemory ?? settings.MinMemory}M",
            $"-Xmx{config.MaxMemory ?? settings.MaxMemory}M",
            "-Dlog4j2.formatMsgNoLookups=true"
        };
        if (extraJvmArgs != null) args.AddRange(extraJvmArgs);
        args.AddRange(AppProxy.JvmArgs());
        args.AddRange(SplitArgs(string.IsNullOrWhiteSpace(config.JvmArgs) ? settings.JvmArgs : config.JvmArgs));
        if ((settings.SkinsEnabled || joinServer != null) && (account.Type != AccountType.Microsoft || IsOwnOfflineServer(joinServer)))
        {
            var injector = await Social.SkinService.EnsureInjectorAsync(sink, ct);
            if (injector != null)
            {
                var yggdrasil = Social.SkinService.YggdrasilUrl;
                string? trustStore = null;
                var reachable = await Social.SkinService.ReachableAsync(ct);
                if (reachable && Social.SkinService.SecureSkinsAvailable && (trustStore = Social.SkinService.EnsureTrustStore(java, sink)) != null)
                    yggdrasil = Social.SkinService.SecureYggdrasilUrl;
                if (reachable && await Social.SkinService.PrefetchMetadataAsync(yggdrasil, ct) is { } prefetched)
                {
                    if (trustStore != null)
                    {
                        args.Add("-Djavax.net.ssl.trustStore=" + trustStore);
                        args.Add("-Djavax.net.ssl.trustStorePassword=changeit");
                        args.Add("-Djavax.net.ssl.trustStoreType=PKCS12");
                    }
                    args.Add($"-javaagent:{injector}={yggdrasil}");
                    args.Add("-Dauthlibinjector.yggdrasil.prefetched=" + prefetched);
                    args.Add("-Dauthlibinjector.noShowServerName");
                    _ = Social.SkinService.ReportNamesAsync([account.Name]);
                    sink.Log("Skins: authlib-injector → " + yggdrasil);
                }
                else
                {
                    sink.Log(Loc.T("status_skinsOffline"));
                }
            }
        }

        var jvm = Expand(profile.JvmArguments, features);
        if (!jvm.Any(a => a.Contains("${classpath}")))
        {
            if (Platform.IsWindows) jvm.Insert(0, "-XX:HeapDumpPath=MojangTricksIntelDriversForPerformance_javaw.exe_minecraft.exe.heapdump");
            jvm.InsertRange(0, ["-Djava.library.path=${natives_directory}", "-Dminecraft.launcher.brand=${launcher_name}", "-Dminecraft.launcher.version=${launcher_version}", "-cp", "${classpath}"]);
        }
        args.AddRange(jvm.Select(a => Substitute(a, vars)));
        if (files.LoggingArgument != null) args.Add(files.LoggingArgument);
        args.Add(profile.MainClass);

        var game = profile.GameArguments.Count > 0
            ? Expand(profile.GameArguments, features)
            : SplitArgs(profile.MinecraftArguments ?? "");
        args.AddRange(game.Select(a => Substitute(a, vars)));
        args.AddRange(AppProxy.GameArgs());
        if (joinServer != null && !game.Contains("--quickPlayMultiplayer"))
        {
            var (host, port) = Content.LocalContent.SplitAddress(joinServer);
            args.AddRange(["--server", host, "--port", port.ToString()]);
        }
        if (profile.GameArguments.Count == 0 && features["has_custom_resolution"])
            args.AddRange(["--width", vars["resolution_width"], "--height", vars["resolution_height"]]);

        var psi = new ProcessStartInfo(java)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = instance.GameDir
        };
        var classpathIndex = args.IndexOf(vars["classpath"]);
        if (Platform.IsWindows && classpathIndex > 0 && args[classpathIndex - 1] is "-cp" or "-classpath" && args.Sum(a => a.Length + 3) > 30000 && vars["classpath"].Length < 32000)
        {
            args.RemoveRange(classpathIndex - 1, 2);
            psi.Environment["CLASSPATH"] = vars["classpath"];
            sink.Log("Classpath: passed through environment (long command line)");
        }
        foreach (var a in args) psi.ArgumentList.Add(a);

        sink.Log($"Java: {java}");
        sink.Log($"Profile: {profile.Id} ({profile.MainClass})");
        sink.Log("Args: " + string.Join(' ', args.Select(a => a == vars["auth_access_token"] && a != "0" ? "<token>" : a).Where(a => a != vars["classpath"])));

        var process = new Process { StartInfo = psi };
        if (!process.Start()) throw new InvalidOperationException("Failed to start java");
        var session = new GameSession { Process = process };
        sink.Status(Loc.T("status.running"));
        sink.Progress(0);
        return session;
    }

    static bool IsOwnOfflineServer(string? address)
    {
        if (string.IsNullOrEmpty(address)) return false;
        var (host, port) = Content.LocalContent.SplitAddress(address);
        if (host is not ("127.0.0.1" or "localhost" or "::1")) return false;
        try
        {
            return Servers.ServerStore.LoadAll().Any(s => s.Config.Port == port && !s.Config.OnlineMode);
        }
        catch (Exception)
        {
            return false;
        }
    }

    static bool ParentsPresent(string id)
    {
        string? current = id;
        for (var i = 0; i < 8 && current != null; i++)
        {
            var path = VersionProfile.JsonPath(current);
            if (!File.Exists(path)) return false;
            current = JsonUtil.ReadObject(path).Str("inheritsFrom");
        }
        return true;
    }

    static List<string> Expand(IEnumerable<JsonNode> arguments, IReadOnlyDictionary<string, bool> features)
    {
        var result = new List<string>();
        foreach (var arg in arguments)
        {
            if (arg is JsonValue v && v.TryGetValue(out string? s))
            {
                result.Add(s);
                continue;
            }
            if (arg is not JsonObject o || !Platform.RulesAllow(o.Arr("rules"), features)) continue;
            switch (o["value"])
            {
                case JsonValue single when single.TryGetValue(out string? one):
                    result.Add(one);
                    break;
                case JsonArray many:
                    result.AddRange(many.Select(m => m?.GetValue<string>()).OfType<string>());
                    break;
            }
        }
        return result;
    }

    static string Substitute(string value, Dictionary<string, string> vars) =>
        VarPattern().Replace(value, m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    public static List<string> SplitArgs(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
                continue;
            }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (current.Length > 0) result.Add(current.ToString());
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }

    [GeneratedRegex(@"\$\{(\w+)\}")]
    private static partial Regex VarPattern();
}
