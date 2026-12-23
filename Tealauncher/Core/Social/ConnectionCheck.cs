using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Tealauncher.Core.Social;

public enum CheckState
{
    Ok,
    Warn,
    Fail,
    Info
}

public sealed record CheckStep(string Title, CheckState State, string Detail);

public enum CheckVerdict
{
    AllGood,
    NoInternet,
    AddressBlocked,
    SecureBroken,
    CertReplaced,
    ServerDown
}

public sealed record CheckReport(IReadOnlyList<CheckStep> Steps, CheckVerdict Verdict, IReadOnlyList<string> Tools, string? ZapretExcludeFile)
{
    public bool ZapretRunning => Tools.Contains("zapret");
}

public static class ConnectionCheck
{
    static readonly (string Name, string[] Processes)[] KnownTools =
    [
        ("zapret", ["winws"]),
        ("GoodbyeDPI", ["goodbyedpi"]),
        ("ByeDPI", ["ciadpi", "byedpi", "byedpiexe"]),
        ("Cloudflare WARP", ["warp-svc", "cloudflare warp"]),
        ("AmneziaVPN", ["amneziavpn", "amneziavpn-service"]),
        ("Outline", ["outline", "outlineservice"]),
        ("Hiddify", ["hiddify", "hiddifycli"]),
        ("v2rayN", ["v2rayn", "xray", "v2ray"]),
        ("NekoRay", ["nekoray", "nekobox"]),
        ("sing-box", ["sing-box"]),
        ("Clash", ["clash", "clash-verge", "mihomo"]),
        ("OpenVPN", ["openvpn", "openvpn-gui"]),
        ("WireGuard", ["wireguard"]),
        ("Kaspersky", ["avp", "avpui"]),
        ("ESET", ["ekrn", "egui"]),
        ("Dr.Web", ["dwengine", "spideragent"]),
        ("Avast/AVG", ["avastsvc", "avgsvc"])
    ];

    public static async Task<CheckReport> RunAsync(IProgress<CheckStep>? progress, CancellationToken ct)
    {
        var steps = new List<CheckStep>();
        void Add(CheckStep s)
        {
            steps.Add(s);
            progress?.Report(s);
        }

        var tools = DetectTools();
        Add(new CheckStep(Loc.T("check_tools"), tools.Count == 0 ? CheckState.Info : CheckState.Warn, tools.Count == 0 ? Loc.T("check_toolsNone") : string.Join(", ", tools)));

        var internet = await InternetAsync(ct);
        Add(new CheckStep(Loc.T("check_internet"), internet ? CheckState.Ok : CheckState.Fail, internet ? Loc.T("check_internetOk") : Loc.T("check_internetFail")));

        await SocialApi.SelectServerAsync();
        var uri = new Uri(SocialApi.ServerUrl);
        var host = uri.Host;
        var port = uri.Port;

        var proxy = SystemProxy(uri);
        if (proxy != null) Add(new CheckStep(Loc.T("check_proxy"), CheckState.Warn, proxy));

        var (tcpOk, tcpMs, tcpError) = await TcpAsync(host, port, ct);
        Add(new CheckStep(Loc.T("check_tcp", host, port), tcpOk ? CheckState.Ok : CheckState.Fail, tcpOk ? Loc.T("check_ms", tcpMs) : tcpError));

        var plainOk = false;
        var tlsOk = false;
        var certReplaced = false;
        if (tcpOk)
        {
            var (ok, detail) = await PlainAsync(host, port, ct);
            plainOk = ok;
            Add(new CheckStep(Loc.T("check_plain"), ok ? CheckState.Ok : CheckState.Fail, detail));
            var tls = await TlsAsync(host, port, ct);
            tlsOk = tls.Ok;
            certReplaced = tls.CertReplaced;
            Add(new CheckStep(Loc.T("check_tls"), tls.Ok ? CheckState.Ok : CheckState.Fail, tls.Detail));
        }

        var verdict = !internet && !tcpOk ? CheckVerdict.NoInternet
            : !tcpOk ? CheckVerdict.AddressBlocked
            : certReplaced ? CheckVerdict.CertReplaced
            : !tlsOk && plainOk ? CheckVerdict.SecureBroken
            : !tlsOk ? CheckVerdict.ServerDown
            : CheckVerdict.AllGood;
        return new CheckReport(steps, verdict, tools, FindZapretExcludeFile());
    }

    static List<string> DetectTools()
    {
        var found = new List<string>();
        try
        {
            var names = Process.GetProcesses().Select(p =>
            {
                try
                {
                    return p.ProcessName.ToLowerInvariant();
                }
                catch (Exception)
                {
                    return "";
                }
            }).ToHashSet();
            foreach (var (name, processes) in KnownTools)
                if (processes.Any(names.Contains)) found.Add(name);
        }
        catch (Exception)
        {
        }
        return found;
    }

    static async Task<bool> InternetAsync(CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        foreach (var url in new[] { "https://ya.ru/", "https://www.google.com/generate_204", "https://api.modrinth.com/" })
        {
            try
            {
                using var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                return true;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
            }
        }
        return false;
    }

    static string? SystemProxy(Uri uri)
    {
        try
        {
            var proxy = HttpClient.DefaultProxy.GetProxy(uri);
            return proxy == null || proxy == uri ? null : proxy.ToString();
        }
        catch (Exception)
        {
            return null;
        }
    }

    static async Task<(bool Ok, long Ms, string Error)> TcpAsync(string host, int port, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            await client.ConnectAsync(host, port, cts.Token);
            return (true, sw.ElapsedMilliseconds, "");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, 0, Loc.T("check_timeout"));
        }
        catch (SocketException e)
        {
            return (false, 0, e.SocketErrorCode == SocketError.ConnectionRefused ? Loc.T("check_refused") : Loc.T("check_socket", e.SocketErrorCode));
        }
    }

    static async Task<(bool Ok, string Detail)> PlainAsync(string host, int port, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            await client.ConnectAsync(host, port, cts.Token);
            var stream = client.GetStream();
            var request = Encoding.ASCII.GetBytes($"GET /api/health HTTP/1.1\r\nHost: {host}:{port}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(request, cts.Token);
            var text = await ReadSome(stream, cts.Token);
            return text.Contains("\"ok\"") ? (true, Loc.T("check_answered")) : (false, Loc.T("check_badAnswer"));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, Loc.T("check_timeout"));
        }
        catch (Exception e) when (e is IOException or SocketException)
        {
            return (false, Loc.T("check_reset"));
        }
    }

    static async Task<(bool Ok, bool CertReplaced, string Detail)> TlsAsync(string host, int port, CancellationToken ct)
    {
        string? seenHash = null;
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(12));
            await client.ConnectAsync(host, port, cts.Token);
            await using var ssl = new SslStream(client.GetStream(), false, (_, cert, _, _) =>
            {
                if (cert == null) return false;
                using var c = new X509Certificate2(cert);
                seenHash = c.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
                return SocialPin.Hashes.Any(h => string.Equals(h, seenHash, StringComparison.OrdinalIgnoreCase));
            });
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token);
            var request = Encoding.ASCII.GetBytes($"GET /api/health HTTP/1.1\r\nHost: {host}:{port}\r\nConnection: close\r\n\r\n");
            await ssl.WriteAsync(request, cts.Token);
            var text = await ReadSome(ssl, cts.Token);
            return text.Contains("\"ok\"") ? (true, false, Loc.T("check_answered")) : (false, false, Loc.T("check_badAnswer"));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, false, Loc.T("check_timeout"));
        }
        catch (Exception e) when (e is IOException or SocketException or System.Security.Authentication.AuthenticationException)
        {
            if (seenHash != null && !SocialPin.Hashes.Any(h => string.Equals(h, seenHash, StringComparison.OrdinalIgnoreCase)))
                return (false, true, Loc.T("check_certReplaced"));
            return (false, false, Loc.T("check_reset"));
        }
    }

    static async Task<string> ReadSome(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var sb = new StringBuilder();
        int read;
        while (sb.Length < 16384 && (read = await stream.ReadAsync(buffer, ct)) > 0) sb.Append(Encoding.ASCII.GetString(buffer, 0, read));
        return sb.ToString();
    }

    public static string? FindZapretExcludeFile()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("winws"))
            {
                var path = ImagePath(p.Id);
                if (path == null) continue;
                var dir = new DirectoryInfo(Path.GetDirectoryName(path)!);
                for (var d = dir; d != null && d.FullName.Length > 3; d = d.Parent)
                {
                    var candidate = Path.Combine(d.FullName, "lists", "ipset-exclude.txt");
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }
        catch (Exception)
        {
        }
        return null;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    static string? ImagePath(int pid)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var handle = OpenProcess(0x1000, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public static bool IsExcluded(string file, string ip) =>
        File.ReadAllLines(file).Any(l => l.Trim() == ip || l.Trim() == ip + "/32");

    public static void AddExclusion(string file, string ip)
    {
        if (IsExcluded(file, ip)) return;
        var text = File.ReadAllText(file);
        var prefix = text.Length > 0 && !text.EndsWith('\n') ? Environment.NewLine : "";
        File.AppendAllText(file, prefix + ip + Environment.NewLine);
    }

    public static string ServerIp => new Uri(SocialApi.ServerUrl).Host;

    public static string Text(CheckReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Tealauncher {AppInfo.Version} - {Loc.T("check_title")} - {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Windows {Environment.OSVersion.Version}");
        foreach (var s in report.Steps)
            sb.AppendLine($"[{s.State switch { CheckState.Ok => "OK", CheckState.Fail => "FAIL", CheckState.Warn => "WARN", _ => "INFO" }}] {s.Title}: {s.Detail}");
        sb.AppendLine(Loc.T("check_verdict_" + report.Verdict.ToString().ToLowerInvariant(), ServerIp));
        return sb.ToString();
    }
}
