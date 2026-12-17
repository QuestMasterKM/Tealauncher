using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Tealauncher.Core.Minecraft;

namespace Tealauncher.Core.Loaders;

public static partial class ForgeInstaller
{
    const string Marker = ".tealauncher-installed";

    public static async Task<string> InstallAsync(LoaderType type, string mc, string loaderId, IProgressSink sink, CancellationToken ct)
    {
        var installersDir = Path.Combine(AppPaths.Cache, "installers");
        var installerPath = Path.Combine(installersDir, $"{type.ToString().ToLowerInvariant()}-{loaderId}-installer.jar");
        if (!File.Exists(installerPath))
        {
            sink.Status(Loc.T("status.downloadingInstaller", LoaderNames.Display(type)));
            await Net.DownloadFileAsync(new DownloadItem(LoaderCatalog.InstallerUrl(type, loaderId), installerPath), ct);
        }

        using var zip = ZipFile.OpenRead(installerPath);
        var installProfile = ReadJson(zip, "install_profile.json") as JsonObject
            ?? throw new InvalidDataException("install_profile.json");

        if (installProfile["versionInfo"] is JsonObject)
            return await InstallLegacyAsync(zip, installProfile, mc, sink, ct);

        var versionJson = ReadJson(zip, (installProfile.Str("json") ?? "/version.json").TrimStart('/')) as JsonObject
            ?? throw new InvalidDataException("version.json");
        var versionId = versionJson.Str("id") ?? throw new InvalidDataException("version id");
        var targetJson = VersionProfile.JsonPath(versionId);
        var markerPath = Path.Combine(Path.GetDirectoryName(targetJson)!, Marker);
        if (File.Exists(targetJson) && File.Exists(markerPath)) return versionId;

        var vanilla = VersionProfile.Load(mc);
        var vanillaJar = VersionProfile.JarPath(mc);
        if (vanilla.ClientDownload is { } client && client.Str("url") is { } clientUrl)
        {
            var item = new DownloadItem(clientUrl, vanillaJar, client.Str("sha1"), client.Long("size"));
            if (!Net.IsPresent(item)) await Net.DownloadFileAsync(item, ct);
        }

        ExtractMavenFolder(zip);

        var libs = new List<JsonObject>();
        libs.AddRange((installProfile.Arr("libraries") ?? []).OfType<JsonObject>());
        libs.AddRange((versionJson.Arr("libraries") ?? []).OfType<JsonObject>());
        var downloads = libs.Where(LibraryResolver.IsApplicable)
            .SelectMany(LibraryResolver.Resolve)
            .Select(f => f.ToDownload())
            .OfType<DownloadItem>()
            .ToList();
        await Net.DownloadAllAsync(downloads, sink, Loc.T("status.libraries"), ct);

        var processors = (installProfile.Arr("processors") ?? []).OfType<JsonObject>()
            .Where(p => p.Arr("sides") is not { } sides || sides.Any(s => s?.GetValue<string>() == "client"))
            .ToList();
        if (processors.Count > 0)
        {
            var java = JavaRuntimes.ToConsoleJava(await JavaRuntimes.EnsureAsync(JavaRuntimes.ComponentFor(vanilla), sink, ct));
            var tempDir = Path.Combine(AppPaths.Cache, "installer-temp", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var vars = BuildVariables(zip, installProfile, mc, vanillaJar, installerPath, tempDir);
                var index = 0;
                foreach (var processor in processors)
                {
                    index++;
                    sink.Status(Loc.T("status.processor", index, processors.Count));
                    sink.Progress((double)index / processors.Count);
                    await RunProcessorAsync(processor, vars, java, sink, ct);
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException)
                {
                }
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetJson)!);
        await File.WriteAllTextAsync(targetJson, versionJson.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), ct);
        await File.WriteAllTextAsync(markerPath, loaderId, ct);
        return versionId;
    }

    static async Task<string> InstallLegacyAsync(ZipArchive zip, JsonObject installProfile, string mc, IProgressSink sink, CancellationToken ct)
    {
        var info = (JsonObject)installProfile["versionInfo"]!.DeepClone();
        var install = installProfile.Obj("install") ?? new JsonObject();
        var versionId = info.Str("id") ?? throw new InvalidDataException("version id");
        if (info.Str("inheritsFrom") == null) info["inheritsFrom"] = mc;
        info.Remove("jar");

        if (install.Str("filePath") is { } filePath && install.Str("path") is { } coord)
        {
            var entry = zip.GetEntry(filePath) ?? throw new InvalidDataException(filePath);
            var dst = SafePaths.Combine(AppPaths.Libraries, Maven.ToPath(coord)) ?? throw new InvalidDataException(coord);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            entry.ExtractToFile(dst, true);
        }

        var target = VersionProfile.JsonPath(versionId);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllTextAsync(target, info.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), ct);
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(target)!, Marker), versionId, ct);
        sink.Log("Legacy Forge installed: " + versionId);
        return versionId;
    }

    static JsonNode? ReadJson(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException(name);
        using var stream = entry.Open();
        return JsonNode.Parse(stream);
    }

    static void ExtractMavenFolder(ZipArchive zip)
    {
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith("maven/", StringComparison.Ordinal) || entry.FullName.EndsWith('/')) continue;
            var dst = SafePaths.Combine(AppPaths.Libraries, entry.FullName["maven/".Length..]);
            if (dst == null) continue;
            var info = new FileInfo(dst);
            if (info.Exists && info.Length == entry.Length) continue;
            Directory.CreateDirectory(info.DirectoryName!);
            entry.ExtractToFile(dst, true);
        }
    }

    static Dictionary<string, string> BuildVariables(ZipArchive zip, JsonObject installProfile, string mc, string vanillaJar, string installerPath, string tempDir)
    {
        var vars = new Dictionary<string, string>
        {
            ["SIDE"] = "client",
            ["MINECRAFT_JAR"] = vanillaJar,
            ["MINECRAFT_VERSION"] = mc,
            ["ROOT"] = AppPaths.Root,
            ["INSTALLER"] = installerPath,
            ["LIBRARY_DIR"] = AppPaths.Libraries
        };
        foreach (var (key, value) in installProfile.Obj("data") ?? new JsonObject())
        {
            var client = value.Str("client");
            if (client == null) continue;
            if (client.StartsWith('[') && client.EndsWith(']'))
            {
                vars[key] = AppPaths.Library(Maven.ToPath(client[1..^1]));
            }
            else if (client.StartsWith('\'') && client.EndsWith('\''))
            {
                vars[key] = client[1..^1];
            }
            else if (client.StartsWith('/'))
            {
                var entry = zip.GetEntry(client.TrimStart('/'));
                if (entry == null) continue;
                var dst = SafePaths.Combine(tempDir, client.TrimStart('/'));
                if (dst == null) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                entry.ExtractToFile(dst, true);
                vars[key] = dst;
            }
            else
            {
                vars[key] = client;
            }
        }
        return vars;
    }

    static string Substitute(string value, Dictionary<string, string> vars)
    {
        if (value.StartsWith('[') && value.EndsWith(']'))
            return AppPaths.Library(Maven.ToPath(value[1..^1]));
        return VarPattern().Replace(value, m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
    }

    static async Task RunProcessorAsync(JsonObject processor, Dictionary<string, string> vars, string java, IProgressSink sink, CancellationToken ct)
    {
        var jarCoord = processor.Str("jar") ?? throw new InvalidDataException("processor jar");
        var jar = AppPaths.Library(Maven.ToPath(jarCoord));

        if (processor.Obj("outputs") is { Count: > 0 } outputs)
        {
            var allValid = true;
            foreach (var (key, value) in outputs)
            {
                var file = Substitute(key, vars);
                var expected = Substitute(value?.GetValue<string>() ?? "", vars).Trim('\'');
                if (!File.Exists(file) || !string.Equals(Net.Sha1Of(file), expected, StringComparison.OrdinalIgnoreCase))
                {
                    allValid = false;
                    break;
                }
            }
            if (allValid)
            {
                sink.Log("Skip processor (up to date): " + jarCoord);
                return;
            }
        }

        var mainClass = MainClassOf(jar) ?? throw new InvalidDataException("Main-Class: " + jarCoord);
        var classpath = new List<string> { jar };
        classpath.AddRange((processor.Arr("classpath") ?? []).Select(c => AppPaths.Library(Maven.ToPath(c!.GetValue<string>()))));

        var psi = new ProcessStartInfo(java)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppPaths.Root
        };
        psi.ArgumentList.Add("-cp");
        psi.ArgumentList.Add(string.Join(Platform.ClasspathSeparator, classpath.Distinct()));
        psi.ArgumentList.Add(mainClass);
        foreach (var arg in processor.Arr("args") ?? [])
            psi.ArgumentList.Add(Substitute(arg!.GetValue<string>(), vars));

        sink.Log($"> {mainClass} {string.Join(' ', psi.ArgumentList.Skip(3))}");
        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) sink.Log(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) sink.Log(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
            }
            throw;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException(Loc.T("error.processorFailed", jarCoord, process.ExitCode));
    }

    static string? MainClassOf(string jar)
    {
        using var zip = ZipFile.OpenRead(jar);
        var entry = zip.GetEntry("META-INF/MANIFEST.MF");
        if (entry == null) return null;
        using var reader = new StreamReader(entry.Open());
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith(' ') && lines.Count > 0) lines[^1] += line[1..];
            else lines.Add(line);
        }
        return lines.FirstOrDefault(l => l.StartsWith("Main-Class:", StringComparison.OrdinalIgnoreCase))?["Main-Class:".Length..].Trim();
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex VarPattern();
}
