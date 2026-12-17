using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Tealauncher.Core.Security;

public enum ScanVerdict
{
    Clean,
    Suspicious,
    Dangerous
}

public sealed record ScanFinding(string Rule, string Where, int Weight);

public sealed record ScanResult(string Path, string Sha256, ScanVerdict Verdict, IReadOnlyList<ScanFinding> Findings)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

public static class ModScanner
{
    public const int Version = 2;
    const int DangerScore = 10;
    const int SuspiciousScore = 6;
    const long MaxEntryBytes = 16L * 1024 * 1024;
    const long MaxTotalBytes = 512L * 1024 * 1024;
    const int MaxNestedDepth = 3;

    static readonly string[] StealTargets =
    [
        "local storage\\leveldb", "local storage/leveldb", "discordcanary", "discordptb", "\\discord\\", "/discord/",
        "login data", "local state", "encrypted_key", "\\google\\chrome\\user data", "/google/chrome/", "\\microsoft\\edge\\user data",
        "\\opera software\\", "\\yandex\\yandexbrowser\\", "\\bravesoftware\\", "cookies.sqlite", "logins.json", "key4.db",
        "launcher_accounts.json", "launcher_accounts_microsoft_store.json", "launcher_msa_credentials", "microsoft_accounts.json",
        "\\.feather\\", "feather/accounts", "essential/microsoft_accounts", "prismlauncher/accounts.json", "lunarclient/settings/game/accounts.json",
        "polymc/accounts.json", "multimc/accounts.json", "atlauncher/configs", "technic/oauth", "\\exodus\\", "wallet.dat",
        "\\telegram desktop\\tdata", "steam\\config\\loginusers.vdf", "ssfn"
    ];

    static readonly string[] ExfilTargets =
    [
        "discord.com/api/webhooks", "discordapp.com/api/webhooks", "canary.discord.com/api/webhooks", "ptb.discord.com/api/webhooks",
        "api.telegram.org/bot", "pastebin.com/raw", "hastebin", "ngrok.io", "ngrok-free.app", "trycloudflare.com", "webhook.site",
        "requestbin", "pipedream.net", "transfer.sh", "anonfiles", "gofile.io", "file.io", "temp.sh", "ipinfo.io", "ip-api.com", "api.ipify.org"
    ];

    static readonly string[] ShellTargets =
    [
        "powershell", "cmd.exe", "cmd /c", "/bin/sh", "/bin/bash", "-windowstyle hidden", "-encodedcommand", "-enc ", "schtasks",
        "reg add", "\\currentversion\\run", "start menu\\programs\\startup", "\\startup\\", "wscript", "cscript", "mshta",
        "regsvr32", "bitsadmin", "certutil", "attrib +h", "vssadmin", "crontab", "launchctl", "systemctl --user", ".bashrc", "autostart"
    ];

    static readonly string[] LauncherNames = ["tlauncher", "lunarclient", "feather", "badlion", "prismlauncher", "multimc", "atlauncher", "technic"];

    static readonly string[] DropTargets = [".exe", ".scr", ".vbs", ".bat", ".cmd", ".ps1", ".hta", ".lnk", ".msi"];

    static readonly string[] TokenTargets = ["accesstoken", "getaccesstoken", "field_148258_c", "func_148254_d", "session_id", "sessionid"];

    static readonly string[] FractureiserMarks =
    [
        "85.217.144.130", "107.189.3.101", "files-8ie.pages.dev", "libwebgl64.jar", "microsoft-vista-update",
        "dev/neko/nekoclient", "dev/neko/nekoinjector", "dev.neko.nekoclient", "dev.neko.nekoinjector", "skyrage.de"
    ];

    sealed class ClassInfo
    {
        public HashSet<string> Strings { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Refs { get; } = new(StringComparer.Ordinal);
    }

    public static ScanResult Scan(string path)
    {
        var sha = Sha256(path);
        var findings = new List<ScanFinding>();
        long total = 0;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            ScanArchive(file, Path.GetFileName(path), 0, findings, ref total);
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            findings.Add(new ScanFinding("broken", Path.GetFileName(path), 2));
        }
        return new ScanResult(path, sha, Verdict(findings), Dedupe(findings));
    }

    static List<ScanFinding> Dedupe(List<ScanFinding> findings) =>
        findings.GroupBy(f => f.Rule).Select(g => g.OrderByDescending(f => f.Weight).First() with { Where = string.Join(", ", g.Select(f => f.Where).Distinct().Take(3)) }).OrderByDescending(f => f.Weight).ToList();

    static ScanVerdict Verdict(List<ScanFinding> findings)
    {
        var perRule = findings.GroupBy(f => f.Rule).Sum(g => g.Max(f => f.Weight));
        if (findings.Any(f => f.Weight >= DangerScore) || perRule >= DangerScore + 4) return ScanVerdict.Dangerous;
        return perRule >= SuspiciousScore ? ScanVerdict.Suspicious : ScanVerdict.Clean;
    }

    static void ScanArchive(Stream stream, string name, int depth, List<ScanFinding> findings, ref long total)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        foreach (var entry in zip.Entries)
        {
            var n = entry.FullName.Replace('\\', '/');
            var lower = n.ToLowerInvariant();
            if (entry.Length > MaxEntryBytes) continue;
            total += entry.Length;
            if (total > MaxTotalBytes)
            {
                findings.Add(new ScanFinding("tooBig", name, 3));
                return;
            }
            if (DropTargets.Any(lower.EndsWith))
                findings.Add(new ScanFinding("bundledProgram", $"{name}!{n}", 7));
            if (lower.EndsWith(".class"))
            {
                using var s = entry.Open();
                var info = ReadClass(ReadAll(s, entry.Length));
                if (info != null) Judge(info, $"{name}!{n}", findings);
            }
            else if (lower.EndsWith(".jar") && depth < MaxNestedDepth)
            {
                using var s = entry.Open();
                using var ms = new MemoryStream(ReadAll(s, entry.Length));
                try
                {
                    ScanArchive(ms, $"{name}!{n}", depth + 1, findings, ref total);
                }
                catch (InvalidDataException)
                {
                }
            }
        }
    }

    static byte[] ReadAll(Stream s, long length)
    {
        var ms = new MemoryStream((int)Math.Min(length, MaxEntryBytes));
        s.CopyTo(ms);
        return ms.ToArray();
    }

    static void Judge(ClassInfo c, string where, List<ScanFinding> findings)
    {
        var strings = c.Strings.Select(s => s.ToLowerInvariant()).ToList();
        bool Has(IEnumerable<string> targets) => strings.Any(s => targets.Any(s.Contains));
        bool Ref(string owner) => c.Refs.Contains(owner);
        bool RefMember(string owner, string member) => c.Refs.Contains(owner + "." + member);

        var network = Ref("java/net/URL") || Ref("java/net/HttpURLConnection") || Ref("java/net/http/HttpClient") || Ref("java/net/Socket") || Ref("javax/net/ssl/HttpsURLConnection") || Ref("okhttp3/OkHttpClient") || Ref("org/apache/http/client/HttpClient");
        var exec = RefMember("java/lang/Runtime", "exec") || Ref("java/lang/ProcessBuilder");
        var classLoading = Ref("java/net/URLClassLoader") || RefMember("java/lang/ClassLoader", "defineClass") || RefMember("java/lang/invoke/MethodHandles$Lookup", "defineClass") || Ref("sun/misc/Unsafe") && strings.Contains("defineclass");
        var reflectionCall = RefMember("java/lang/reflect/Method", "invoke") || RefMember("java/lang/Class", "forName");
        var base64 = Ref("java/util/Base64") || Ref("java/util/Base64$Decoder");
        var urlLiteral = strings.Any(s => s.StartsWith("http://") || s.StartsWith("https://")) || strings.Any(LooksLikeIpPort);
        var fileWrite = Ref("java/io/FileOutputStream") || RefMember("java/nio/file/Files", "write") || RefMember("java/nio/file/Files", "copy");

        if (Has(FractureiserMarks)) findings.Add(new ScanFinding("fractureiser", where, 12));

        var steals = Has(StealTargets);
        var exfil = Has(ExfilTargets);
        if (steals && (network || exfil)) findings.Add(new ScanFinding("stealer", where, 12));
        else if (steals) findings.Add(new ScanFinding("readsSecrets", where, 6));
        else if (Has(LauncherNames) && exfil) findings.Add(new ScanFinding("readsSecrets", where, 6));
        if (exfil && !steals) findings.Add(new ScanFinding("exfilHost", where, strings.Any(s => s.Contains("webhook") || s.Contains("api.telegram.org")) ? 8 : 3));

        var tokenRef = Has(TokenTargets) || c.Refs.Any(r => TokenTargets.Any(t => r.EndsWith("." + t, StringComparison.OrdinalIgnoreCase)));
        if (tokenRef && (exfil || network && urlLiteral && base64)) findings.Add(new ScanFinding("tokenTheft", where, 10));

        if (exec && Has(ShellTargets)) findings.Add(new ScanFinding("shellCommand", where, strings.Any(s => s.Contains("-windowstyle hidden") || s.Contains("-encodedcommand") || s.Contains("schtasks") || s.Contains("currentversion\\run") || s.Contains("startup")) ? 12 : 4));
        else if (exec) findings.Add(new ScanFinding("runsPrograms", where, 2));

        if (classLoading && network && urlLiteral) findings.Add(new ScanFinding("remoteCode", where, reflectionCall ? 12 : 8));
        else if (classLoading && base64 && reflectionCall) findings.Add(new ScanFinding("hiddenCode", where, 5));

        if (exec && fileWrite && network && strings.Any(s => DropTargets.Any(s.EndsWith))) findings.Add(new ScanFinding("dropper", where, 12));
    }

    static bool LooksLikeIpPort(string s)
    {
        var parts = s.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out _)) return false;
        var ip = parts[0].Split('.');
        return ip.Length == 4 && ip.All(p => byte.TryParse(p, out _));
    }

    static ClassInfo? ReadClass(byte[] b)
    {
        try
        {
            if (b.Length < 10 || b[0] != 0xCA || b[1] != 0xFE || b[2] != 0xBA || b[3] != 0xBE) return null;
            var count = b[8] << 8 | b[9];
            var pos = 10;
            var utf8 = new string?[count];
            var classIdx = new int[count];
            var nat = new (int Name, int Type)[count];
            var members = new List<(int Class, int Nat)>();
            var stringIdx = new List<int>();
            for (var i = 1; i < count; i++)
            {
                var tag = b[pos++];
                switch (tag)
                {
                    case 1:
                    {
                        var len = b[pos] << 8 | b[pos + 1];
                        utf8[i] = DecodeModifiedUtf8(b, pos + 2, len);
                        pos += 2 + len;
                        break;
                    }
                    case 7:
                        classIdx[i] = b[pos] << 8 | b[pos + 1];
                        pos += 2;
                        break;
                    case 8:
                        stringIdx.Add(b[pos] << 8 | b[pos + 1]);
                        pos += 2;
                        break;
                    case 9 or 10 or 11:
                        members.Add((b[pos] << 8 | b[pos + 1], b[pos + 2] << 8 | b[pos + 3]));
                        pos += 4;
                        break;
                    case 12:
                        nat[i] = (b[pos] << 8 | b[pos + 1], b[pos + 2] << 8 | b[pos + 3]);
                        pos += 4;
                        break;
                    case 3 or 4 or 17 or 18:
                        pos += 4;
                        break;
                    case 5 or 6:
                        pos += 8;
                        i++;
                        break;
                    case 15:
                        pos += 3;
                        break;
                    case 16 or 19 or 20:
                        pos += 2;
                        break;
                    default:
                        return null;
                }
            }
            var info = new ClassInfo();
            foreach (var idx in stringIdx)
                if (idx > 0 && idx < count && utf8[idx] is { } s) info.Strings.Add(s);
            for (var i = 1; i < count; i++)
                if (classIdx[i] > 0 && classIdx[i] < count && utf8[classIdx[i]] is { } cls) info.Refs.Add(cls);
            foreach (var (cIdx, nIdx) in members)
            {
                if (cIdx <= 0 || cIdx >= count || nIdx <= 0 || nIdx >= count) continue;
                var owner = classIdx[cIdx] > 0 && classIdx[cIdx] < count ? utf8[classIdx[cIdx]] : null;
                var name = nat[nIdx].Name > 0 && nat[nIdx].Name < count ? utf8[nat[nIdx].Name] : null;
                if (owner != null && name != null) info.Refs.Add(owner + "." + name);
            }
            return info;
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }
    }

    static string DecodeModifiedUtf8(byte[] b, int start, int len)
    {
        var sb = new StringBuilder(len);
        var i = start;
        var end = start + len;
        while (i < end)
        {
            int c = b[i++];
            if (c < 0x80) sb.Append((char)c);
            else if ((c & 0xE0) == 0xC0 && i < end) sb.Append((char)((c & 0x1F) << 6 | b[i++] & 0x3F));
            else if (i + 1 < end)
            {
                sb.Append((char)((c & 0x0F) << 12 | (b[i] & 0x3F) << 6 | b[i + 1] & 0x3F));
                i += 2;
            }
            else break;
        }
        return sb.ToString();
    }

    public static string Sha256(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }

    public static string Explain(string rule) => Loc.T("scan_rule_" + rule);
}

public static class ModGuard
{
    sealed class CacheEntry
    {
        public int Version { get; set; }
        public ScanVerdict Verdict { get; set; }
        public List<ScanFinding> Findings { get; set; } = [];
    }

    static readonly object Gate = new();
    static Dictionary<string, CacheEntry>? _cache;
    static HashSet<string>? _trusted;

    static string CachePath => Path.Combine(AppPaths.Cache, "mod-scan.json");
    static string TrustedPath => Path.Combine(AppPaths.Root, "trusted-mods.json");
    public static string QuarantineDir => Path.Combine(AppPaths.Root, "quarantine");

    static Dictionary<string, CacheEntry> Cache
    {
        get
        {
            if (_cache != null) return _cache;
            try
            {
                _cache = File.Exists(CachePath) ? JsonSerializer.Deserialize<Dictionary<string, CacheEntry>>(File.ReadAllText(CachePath)) : null;
            }
            catch (Exception)
            {
                _cache = null;
            }
            return _cache ??= [];
        }
    }

    static HashSet<string> Trusted
    {
        get
        {
            if (_trusted != null) return _trusted;
            try
            {
                _trusted = File.Exists(TrustedPath) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(TrustedPath)) : null;
            }
            catch (Exception)
            {
                _trusted = null;
            }
            return _trusted ??= [];
        }
    }

    public static List<ScanResult> ScanFolders(IEnumerable<string> folders, IProgressSink? sink = null)
    {
        var jars = folders.Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*.jar"))
            .ToList();
        var flagged = new List<ScanResult>();
        var changed = false;
        foreach (var jar in jars)
        {
            string sha;
            try
            {
                sha = ModScanner.Sha256(jar);
            }
            catch (IOException)
            {
                continue;
            }
            CacheEntry? entry;
            lock (Gate)
            {
                if (Trusted.Contains(sha)) continue;
                Cache.TryGetValue(sha, out entry);
            }
            if (entry == null || entry.Version != ModScanner.Version)
            {
                sink?.Status(Loc.T("scan_status", Path.GetFileName(jar)));
                var r = ModScanner.Scan(jar);
                entry = new CacheEntry { Version = ModScanner.Version, Verdict = r.Verdict, Findings = r.Findings.ToList() };
                lock (Gate) Cache[sha] = entry;
                changed = true;
            }
            if (entry.Verdict != ScanVerdict.Clean) flagged.Add(new ScanResult(jar, sha, entry.Verdict, entry.Findings));
        }
        if (changed) SaveCache();
        return flagged;
    }

    static void SaveCache()
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Cache);
                File.WriteAllText(CachePath, JsonSerializer.Serialize(Cache));
            }
            catch (IOException)
            {
            }
        }
    }

    public static string Quarantine(ScanResult result, string owner)
    {
        var safeOwner = new string(owner.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
        var dir = Path.Combine(QuarantineDir, safeOwner);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, result.FileName + ".quarantine");
        File.Move(result.Path, target, true);
        File.WriteAllText(target + ".json", JsonSerializer.Serialize(new { from = result.Path, result.Sha256, result.Verdict, result.Findings, date = DateTimeOffset.Now }, new JsonSerializerOptions { WriteIndented = true }));
        return target;
    }

    public static void Trust(ScanResult result)
    {
        lock (Gate)
        {
            Trusted.Add(result.Sha256);
            try
            {
                File.WriteAllText(TrustedPath, JsonSerializer.Serialize(Trusted));
            }
            catch (IOException)
            {
            }
        }
    }

    public static void Restore(string quarantined, ScanResult result)
    {
        if (File.Exists(quarantined)) File.Move(quarantined, result.Path, true);
        if (File.Exists(quarantined + ".json")) File.Delete(quarantined + ".json");
    }
}
