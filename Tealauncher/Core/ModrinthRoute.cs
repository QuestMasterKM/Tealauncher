using System.Net;
using System.Net.Security;
using Tealauncher.Core.Social;

namespace Tealauncher.Core;

public sealed class ModrinthRoute : DelegatingHandler
{
    static readonly string[] Hosts = ["api.modrinth.com", "cdn.modrinth.com"];

    static volatile bool _useProxy;

    static readonly HttpMessageInvoker Direct = new(new SocketsHttpHandler
    {
        MaxConnectionsPerServer = 16,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(8),
        Proxy = AppProxy.Downloads,
        UseProxy = true
    });

    static readonly HttpMessageInvoker Mirror = new(new SocketsHttpHandler
    {
        MaxConnectionsPerServer = 12,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(10),
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = SocialApi.Validate },
        Proxy = AppProxy.Social,
        UseProxy = true
    });

    public static bool UsingProxy => _useProxy;

    public ModrinthRoute(HttpMessageHandler inner) : base(inner)
    {
    }

    public static bool IsModrinth(Uri? uri) => uri != null && uri.Scheme == Uri.UriSchemeHttps && Hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (!IsModrinth(request.RequestUri)) return await base.SendAsync(request, ct);
        var body = request.Content == null ? null : await request.Content.ReadAsByteArrayAsync(ct);
        if (!_useProxy)
        {
            try
            {
                var response = await Direct.SendAsync(Copy(request, request.RequestUri!, body), ct);
                if ((int)response.StatusCode is not (403 or 451)) return response;
                response.Dispose();
            }
            catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
            }
            _useProxy = true;
        }
        try
        {
            return await Mirror.SendAsync(Copy(request, MirrorUri(request.RequestUri!), body), ct);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new HttpRequestException(Loc.T("proxy_failed"), e);
        }
    }

    static Uri MirrorUri(Uri uri)
    {
        var site = uri.Host.StartsWith("cdn.", StringComparison.OrdinalIgnoreCase) ? "cdn" : "api";
        return new Uri(SocialApi.ServerUrl.TrimEnd('/') + "/mr/" + site + uri.PathAndQuery);
    }

    static HttpRequestMessage Copy(HttpRequestMessage source, Uri uri, byte[]? body)
    {
        var copy = new HttpRequestMessage(source.Method, uri) { Version = source.Version, VersionPolicy = source.VersionPolicy };
        foreach (var header in source.Headers) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
        if (body != null)
        {
            copy.Content = new ByteArrayContent(body);
            foreach (var header in source.Content!.Headers) copy.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        return copy;
    }
}
