using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Tealauncher.Core.Social;

public static class SkinService
{
    static readonly SemaphoreSlim Lock = new(1, 1);
    static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        SslOptions = new System.Net.Security.SslClientAuthenticationOptions { RemoteCertificateValidationCallback = SocialApi.Validate },
        Proxy = AppProxy.Social,
        UseProxy = true
    })
    { Timeout = TimeSpan.FromSeconds(15) };
    static readonly HttpClient Public = new(new SocketsHttpHandler { Proxy = AppProxy.Downloads, UseProxy = true }) { Timeout = TimeSpan.FromSeconds(60) };

#if DEBUG
    public static string PlainUrl { get; } = (Environment.GetEnvironmentVariable("TEALAUNCHER_SOCIAL_PLAIN_URL") ?? SocialApi.ServerUrl.Replace("https://", "http://")).TrimEnd('/');
#else
    public static string PlainUrl => SocialApi.ServerUrl.Replace("https://", "http://").TrimEnd('/');
#endif
    public static string YggdrasilUrl => PlainUrl + "/yggdrasil";

    static string Dir => Path.Combine(AppPaths.Libraries, "moe", "yushi", "authlib-injector");

    const string InjectorVersion = "1.2.8";
    const string InjectorUrl = "https://authlib-injector.yushi.moe/artifact/56/authlib-injector-1.2.8.jar";
    const string InjectorSha256 = "9c7f4343e6c82034958ffb48c14a2cb0c85928be7283103ce17da00c6d5a7b10";

    public static async Task<string?> EnsureInjectorAsync(IProgressSink sink, CancellationToken ct)
    {
        await Lock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(Dir);
            var path = Path.Combine(Dir, $"authlib-injector-{InjectorVersion}.jar");
            if (File.Exists(path) && Sha256(path) == InjectorSha256) return path;
            sink.Status(Loc.T("status.skins"));
            var tmp = path + ".part";
            try
            {
                await File.WriteAllBytesAsync(tmp, await Public.GetByteArrayAsync(InjectorUrl, ct), ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return null;
            }
            if (Sha256(tmp) != InjectorSha256)
            {
                File.Delete(tmp);
                sink.Log("authlib-injector: SHA-256 mismatch, skins disabled for this launch");
                return null;
            }
            File.Move(tmp, path, true);
            return path;
        }
        finally
        {
            Lock.Release();
        }
    }

    static string Sha256(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }

    public static async Task<bool> ReachableAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));
        var ok = await SocialApi.PingAsync(cts.Token);
        ct.ThrowIfCancellationRequested();
        return ok;
    }

    public static bool SecureSkinsAvailable => SocialApi.LastHash is SocialPin.SkinsHash or SocialPin.RussianHash;

    public static string SecureYggdrasilUrl => SocialApi.ServerUrl.TrimEnd('/') + "/yggdrasil";

    public static string? EnsureTrustStore(string javaExe, IProgressSink sink)
    {
        try
        {
            var bin = Path.GetDirectoryName(javaExe)!;
            var keytool = Path.Combine(bin, OperatingSystem.IsWindows() ? "keytool.exe" : "keytool");
            var home = Path.GetDirectoryName(bin)!;
            var cacerts = Path.Combine(home, "lib", "security", "cacerts");
            if (!File.Exists(keytool) || !File.Exists(cacerts)) return null;
            var info = new FileInfo(cacerts);
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(cacerts + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks + "|" + SocialPin.SkinsHash + SocialPin.RussianHash)))[..16];
            var dir = Path.Combine(AppPaths.Cache, "truststores");
            var store = Path.Combine(dir, id + ".p12");
            if (File.Exists(store)) return store;
            Directory.CreateDirectory(dir);
            var tmpStore = store + ".tmp";
            var cer = Path.Combine(dir, id + ".cer");
            if (File.Exists(tmpStore)) File.Delete(tmpStore);
            try
            {
                if (!Keytool(keytool, ["-importkeystore", "-noprompt", "-srckeystore", cacerts, "-srcstorepass", "changeit", "-destkeystore", tmpStore, "-deststoretype", "PKCS12", "-deststorepass", "changeit"])) return null;
                foreach (var (alias, der) in new[] { ("tealauncher", SocialPin.SkinsCertDer), ("tealauncher-ru", SocialPin.RussianCertDer) })
                {
                    File.WriteAllBytes(cer, Convert.FromBase64String(der));
                    if (!Keytool(keytool, ["-importcert", "-noprompt", "-alias", alias, "-file", cer, "-keystore", tmpStore, "-storetype", "PKCS12", "-storepass", "changeit"])) return null;
                }
                File.Move(tmpStore, store, true);
                return store;
            }
            finally
            {
                if (File.Exists(cer)) File.Delete(cer);
                if (File.Exists(tmpStore)) File.Delete(tmpStore);
            }
        }
        catch (Exception e)
        {
            sink.Log("Skins truststore: " + e.Message);
            return null;
        }
    }

    static bool Keytool(string exe, IEnumerable<string> args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi);
        if (p == null) return false;
        p.StandardInput.Close();
        p.OutputDataReceived += (_, _) => { };
        p.ErrorDataReceived += (_, _) => { };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(120000))
        {
            p.Kill(true);
            return false;
        }
        return p.ExitCode == 0;
    }

    public static async Task<string?> PrefetchMetadataAsync(string url, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            var text = await Http.GetStringAsync(url, cts.Token);
            return JsonNode.Parse(text) is JsonObject ? Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static async Task<byte[]?> SkinPngAsync(string name, CancellationToken ct)
    {
        try
        {
            var info = JsonNode.Parse(await Http.GetStringAsync(PlainUrl + "/api/skin/of/" + Uri.EscapeDataString(name), ct));
            if (info.Str("skinUrl") is not { } url) return null;
            if (!url.StartsWith(PlainUrl, StringComparison.OrdinalIgnoreCase) && !url.StartsWith(SocialApi.ServerUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) return null;
            return await Http.GetByteArrayAsync(url, ct);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static async Task ReportNamesAsync(IEnumerable<string> names)
    {
        var list = names.Where(n => n.Length is >= 1 and <= 16).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToList();
        if (list.Count == 0) return;
        try
        {
            var body = new JsonObject { ["names"] = new JsonArray(list.Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()) };
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var _ = await Http.PostAsync(PlainUrl + "/api/names/seen", content);
        }
        catch (Exception)
        {
        }
    }
}
