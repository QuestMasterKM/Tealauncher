using System.Net;

namespace Tealauncher.Core;

public enum ProxyUse
{
    Downloads,
    Social
}

public sealed class AppProxy : IWebProxy
{
    public static readonly AppProxy Downloads = new(ProxyUse.Downloads);
    public static readonly AppProxy Social = new(ProxyUse.Social);

    readonly ProxyUse _use;
    static string? _cachedAddress;
    static Uri? _cachedUri;
    static NetworkCredential? _cachedCredentials;
    static readonly object Lock = new();

    AppProxy(ProxyUse use) => _use = use;

    public static bool IsValid(string? text) =>
        string.IsNullOrWhiteSpace(text) ||
        (Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "socks5" or "socks4" or "socks4a" && !string.IsNullOrEmpty(uri.Host) && uri.Port > 0);

    public static (Uri Uri, NetworkCredential? Credentials)? Parsed()
    {
        var address = LauncherSettings.Current.Proxy?.Trim();
        if (string.IsNullOrEmpty(address) || !IsValid(address)) return null;
        lock (Lock)
        {
            if (address != _cachedAddress)
            {
                var uri = new Uri(address);
                _cachedUri = new UriBuilder(uri) { UserName = "", Password = "", Path = "" }.Uri;
                _cachedCredentials = null;
                if (!string.IsNullOrEmpty(uri.UserInfo))
                {
                    var parts = uri.UserInfo.Split(':', 2);
                    _cachedCredentials = new NetworkCredential(Uri.UnescapeDataString(parts[0]), parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "");
                }
                _cachedAddress = address;
            }
            return (_cachedUri!, _cachedCredentials);
        }
    }

    public static bool EnabledFor(ProxyUse use)
    {
        var s = LauncherSettings.Current;
        var on = use == ProxyUse.Downloads ? s.ProxyDownloads : s.ProxySocial;
        return on && Parsed() != null;
    }

    bool Active => EnabledFor(_use);

    public ICredentials? Credentials
    {
        get => Active ? Parsed()?.Credentials : HttpClient.DefaultProxy.Credentials;
        set { }
    }

    public Uri? GetProxy(Uri destination) => Active ? Parsed()?.Uri : HttpClient.DefaultProxy.GetProxy(destination);

    public bool IsBypassed(Uri host)
    {
        if (host.IsLoopback) return true;
        return Active ? false : HttpClient.DefaultProxy.IsBypassed(host);
    }

    public static IEnumerable<string> JvmArgs()
    {
        if (!LauncherSettings.Current.ProxyGame || Parsed() is not { } p) yield break;
        var host = p.Uri.Host;
        var port = p.Uri.Port.ToString();
        if (p.Uri.Scheme.StartsWith("socks", StringComparison.Ordinal))
        {
            yield return "-DsocksProxyHost=" + host;
            yield return "-DsocksProxyPort=" + port;
            if (p.Uri.Scheme == "socks4" || p.Uri.Scheme == "socks4a") yield return "-DsocksProxyVersion=4";
            if (p.Credentials != null)
            {
                yield return "-Djava.net.socks.username=" + p.Credentials.UserName;
                yield return "-Djava.net.socks.password=" + p.Credentials.Password;
            }
        }
        else
        {
            yield return "-Dhttp.proxyHost=" + host;
            yield return "-Dhttp.proxyPort=" + port;
            yield return "-Dhttps.proxyHost=" + host;
            yield return "-Dhttps.proxyPort=" + port;
            yield return "-Dhttp.nonProxyHosts=localhost|127.*|[::1]";
        }
    }

    public static IEnumerable<string> GameArgs()
    {
        if (!LauncherSettings.Current.ProxyGame || Parsed() is not { } p || !p.Uri.Scheme.StartsWith("socks", StringComparison.Ordinal)) yield break;
        yield return "--proxyHost";
        yield return p.Uri.Host;
        yield return "--proxyPort";
        yield return p.Uri.Port.ToString();
        if (p.Credentials != null)
        {
            yield return "--proxyUser";
            yield return p.Credentials.UserName;
            yield return "--proxyPass";
            yield return p.Credentials.Password;
        }
    }
}
