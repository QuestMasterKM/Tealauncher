using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;

namespace Tealauncher.Core;

public static class Platform
{
    public static bool IsWindows => OperatingSystem.IsWindows();
    public static bool IsMac => OperatingSystem.IsMacOS();

    public static string OsName => IsWindows ? "windows" : IsMac ? "osx" : "linux";

    public static string Arch => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X86 => "x86",
        Architecture.Arm64 => "arm64",
        Architecture.Arm => "arm32",
        _ => "x64"
    };

    public static string ClasspathSeparator => IsWindows ? ";" : ":";

    public static string RuntimeKey => (OsName, Arch) switch
    {
        ("windows", "x86") => "windows-x86",
        ("windows", "arm64") => "windows-arm64",
        ("windows", _) => "windows-x64",
        ("osx", "arm64") => "mac-os-arm64",
        ("osx", _) => "mac-os",
        ("linux", "x86") => "linux-i386",
        _ => "linux"
    };

    public static bool RulesAllow(JsonArray? rules, IReadOnlyDictionary<string, bool>? features = null)
    {
        if (rules == null || rules.Count == 0) return true;
        var allowed = false;
        foreach (var rule in rules)
        {
            if (rule is not JsonObject r) continue;
            if (!RuleMatches(r, features)) continue;
            allowed = r.Str("action") != "disallow";
        }
        return allowed;
    }

    static bool RuleMatches(JsonObject rule, IReadOnlyDictionary<string, bool>? features)
    {
        if (rule["os"] is JsonObject os)
        {
            var name = os.Str("name");
            if (name != null && name != OsName) return false;
            var arch = os.Str("arch");
            if (arch != null && arch != Arch) return false;
            var version = os.Str("version");
            if (version != null)
            {
                try
                {
                    if (!Regex.IsMatch(Environment.OSVersion.Version.ToString(), version)) return false;
                }
                catch (ArgumentException)
                {
                    return false;
                }
            }
        }
        if (rule["features"] is JsonObject f)
        {
            foreach (var (key, value) in f)
            {
                var wanted = value is JsonValue v && v.TryGetValue(out bool b) && b;
                var actual = features != null && features.TryGetValue(key, out var a) && a;
                if (wanted != actual) return false;
            }
        }
        return true;
    }
}
