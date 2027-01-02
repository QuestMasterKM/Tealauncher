using System.IO.Compression;
using System.Text.RegularExpressions;
using Tealauncher.Core.Instances;

namespace Tealauncher.Core.Launch;

public sealed record CrashReason(string Text, string? ModFile = null, string? MissingMod = null);

public static partial class CrashReport
{
    const int MaxReport = 512 * 1024;

    [GeneratedRegex(@"Mod '(?<name>[^']+)' \((?<id>[a-z0-9_\-]+)\) \S+ requires (?<need>.+?), which is missing")]
    private static partial Regex FabricMissing();

    [GeneratedRegex(@"Mod '(?<name>[^']+)' \((?<id>[a-z0-9_\-]+)\) \S+ requires (?<need>.+?), but only the wrong version is present")]
    private static partial Regex FabricWrong();

    [GeneratedRegex(@"Mod '(?<name>[^']+)' \((?<id>[a-z0-9_\-]+)\) \S+ is incompatible with (?<need>.+?)(?:, but|!|$)")]
    private static partial Regex FabricConflict();

    [GeneratedRegex(@"Mod ID: '(?<need>[^']+)', Requested by: '(?<id>[^']+)', Expected range: '(?<range>[^']*)', Actual version: '(?<actual>[^']*)'")]
    private static partial Regex ForgeMissing();

    [GeneratedRegex(@"Mod (?<id>[a-z0-9_\-]+) requires (?<need>[a-z0-9_\-]+) (?<range>.+)")]
    private static partial Regex NeoMissing();

    [GeneratedRegex(@"[Mm]ixins?\S* from mod (?<id>[a-z0-9_\-]+)")]
    private static partial Regex Mixin();

    [GeneratedRegex(@"Suspected Mods?: (?<name>[^(\r\n]+?) \((?<id>[a-z0-9_\-]+)\)")]
    private static partial Regex Suspected();

    [GeneratedRegex(@"Unrecognized (?:VM )?option:? '?(?<need>[^'\s]+)")]
    private static partial Regex BadOption();

    [GeneratedRegex(@"[Dd]uplicate mods? (?:found )?.*?(?<id>[a-z0-9_\-]{3,})")]
    private static partial Regex Duplicate();

    [GeneratedRegex(@"^(?<version>.*?version.*?) of (?:mod )?'?(?<name>[^']+?)'?(?: \((?<id>[a-z0-9_\-]+)\))?$")]
    private static partial Regex Wanted();

    [GeneratedRegex(@"^[a-z0-9_\-]{2,64}$")]
    private static partial Regex Id();

    [GeneratedRegex(@"version (\S+) or later")]
    private static partial Regex Later();

    [GeneratedRegex(@"between (\S+).*? and (\S+)")]
    private static partial Regex Between();

    [GeneratedRegex(@"\u00a7.")]
    private static partial Regex Colors();

    public static CrashReason? Explain(string log, string gameDir, DateTimeOffset started)
    {
        var text = Colors().Replace(log + "\n" + LatestReport(gameDir, started), "");
        bool Has(params string[] parts) => parts.Any(p => text.Contains(p, StringComparison.OrdinalIgnoreCase));

        if (Has("Could not reserve enough space", "Invalid maximum heap size", "insufficient memory for the Java Runtime", "errno=1455"))
            return new CrashReason(Loc.T("crash_tooMuchMemory"));
        if (Has("java.lang.OutOfMemoryError")) return new CrashReason(Loc.T("crash_lowMemory"));
        if (BadOption().Match(text) is { Success: true } option) return new CrashReason(Loc.T("crash_badOption", option.Groups["need"].Value));
        if (Has("UnsupportedClassVersionError")) return new CrashReason(Loc.T("crash_java"));
        if (Has("No space left on device", "There is not enough space on the disk")) return new CrashReason(Loc.T("crash_disk"));

        if (FabricMissing().Match(text) is { Success: true } missing)
            return Mod("crash_missing", missing, gameDir, Need(missing)) with { MissingMod = NeedId(missing) };
        if (FabricWrong().Match(text) is { Success: true } wrong)
            return Mod("crash_wrongVersion", wrong, gameDir, Need(wrong));
        if (FabricConflict().Match(text) is { Success: true } conflict)
            return Mod("crash_conflict", conflict, gameDir, Need(conflict));
        if (ForgeMissing().Match(text) is { Success: true } forge)
            return forge.Groups["actual"].Value == "[MISSING]"
                ? Mod("crash_missing", forge, gameDir, Need(forge)) with { MissingMod = NeedId(forge) }
                : Mod("crash_wrongVersion", forge, gameDir, Need(forge));
        if (Has("Missing or unsupported mandatory dependencies", "ModLoadingException", "Mod loading has failed") && NeoMissing().Match(text) is { Success: true } neo)
            return Mod("crash_missing", neo, gameDir, Need(neo)) with { MissingMod = NeedId(neo) };
        if (Has("DuplicateModsFoundException", "Duplicate mod") && Duplicate().Match(text) is { Success: true } twice)
            return new CrashReason(Loc.T("crash_duplicate", twice.Groups["id"].Value));

        if (Has("Pixel format not accelerated", "GLFW error 65542", "GLFW error 65543", "driver does not appear to support OpenGL", "OpenGL 3.2", "nvoglv64", "atio6axx", "ig9icd", "ig7icd", "igxelp"))
            if (Has("GLFW error", "Pixel format", "does not appear to support", "EXCEPTION_ACCESS_VIOLATION")) return new CrashReason(Loc.T("crash_graphics"));

        if (Suspected().Match(text) is { Success: true } suspect) return Mod("crash_mod", suspect, gameDir);
        if (Has("MixinApplyError", "Mixin apply", "InjectionError", "InvalidInjectionException", "MixinTransformerError") && Mixin().Match(text) is { Success: true } mixin)
            return Mod("crash_mod", mixin, gameDir);
        return null;
    }

    static string Need(Match match)
    {
        var need = match.Groups["need"].Value.Trim();
        if (Wanted().Match(need) is not { Success: true } wanted) return need;
        var name = wanted.Groups["name"].Value;
        var version = wanted.Groups["version"].Value;
        if (Later().Match(version) is { Success: true } later) return $"{name} {later.Groups[1].Value}+";
        if (Between().Match(version) is { Success: true } between) return $"{name} {between.Groups[1].Value} - {between.Groups[2].Value}";
        return name;
    }

    static string? NeedId(Match match)
    {
        var need = match.Groups["need"].Value.Trim();
        var wanted = Wanted().Match(need);
        var id = !wanted.Success ? need : wanted.Groups["id"].Success ? wanted.Groups["id"].Value : wanted.Groups["name"].Value;
        return Id().IsMatch(id) && id is not ("minecraft" or "java" or "fabricloader" or "forge" or "neoforge") ? id : null;
    }

    static CrashReason Mod(string key, Match match, string gameDir, string need = "")
    {
        var id = match.Groups["id"].Value;
        var name = match.Groups["name"].Success ? match.Groups["name"].Value : id;
        return new CrashReason(Loc.T(key, name, need), FindMod(gameDir, id));
    }

    static string LatestReport(string gameDir, DateTimeOffset started)
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(gameDir, "crash-reports"));
            if (!dir.Exists) return "";
            var file = dir.GetFiles("*.txt").Where(f => f.LastWriteTimeUtc >= started.UtcDateTime).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            return file is { Length: < MaxReport } ? File.ReadAllText(file.FullName) : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    public static string? FindMod(string gameDir, string id)
    {
        var dir = Path.Combine(gameDir, "mods");
        if (id is "minecraft" or "java" or "fabricloader" or "forge" or "neoforge" || !Directory.Exists(dir)) return null;
        var quoted = new Regex($"(?:\"id\"\\s*:|modId\\s*=)\\s*[\"']{Regex.Escape(id)}[\"']");
        foreach (var jar in Directory.GetFiles(dir, "*.jar"))
        {
            if (Bridge.TealMod.IsManaged(jar)) continue;
            try
            {
                using var zip = ZipFile.OpenRead(jar);
                foreach (var name in new[] { "fabric.mod.json", "quilt.mod.json", "META-INF/neoforge.mods.toml", "META-INF/mods.toml" })
                {
                    if (zip.GetEntry(name) is not { Length: < MaxReport } entry) continue;
                    using var reader = new StreamReader(entry.Open());
                    if (quoted.IsMatch(reader.ReadToEnd().Split("[[dependencies")[0])) return jar;
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }
}
