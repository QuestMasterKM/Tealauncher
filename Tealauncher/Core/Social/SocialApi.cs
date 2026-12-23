using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;

namespace Tealauncher.Core.Social;

public sealed class SocialException(string code, long retryAfter = 0) : Exception(
    code == "daily_limit" ? Loc.T("social_err_daily_limit", Math.Max(1, (int)Math.Ceiling(retryAfter / 3600.0))) : Loc.T("social_err_" + code))
{
    public string Code { get; } = code;
}

public static class SocialApi
{
#if DEBUG
    static readonly string[] Servers = Environment.GetEnvironmentVariable("TEALAUNCHER_SOCIAL_URL") is { } testUrl ? [testUrl] : SocialPin.Servers;
    static readonly string[] Pins = Environment.GetEnvironmentVariable("TEALAUNCHER_SOCIAL_PIN") is { } testPin ? [testPin.Replace(":", "").ToUpperInvariant()] : SocialPin.Hashes;
#else
    static readonly string[] Servers = SocialPin.Servers;
    static readonly string[] Pins = SocialPin.Hashes;
#endif
    static volatile int _active;

    public static string? LastHash { get; private set; }

    public static async Task<bool> PingAsync(CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(ServerUrl.TrimEnd('/') + "/api/health", ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static string ServerUrl => Servers[_active];

    public static async Task SelectServerAsync()
    {
        if (Servers.Length < 2) return;
        for (var i = 0; i < Servers.Length; i++)
        {
            var index = (_active + i) % Servers.Length;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var response = await Http.GetAsync(Servers[index].TrimEnd('/') + "/api/health", cts.Token);
                if (!response.IsSuccessStatusCode) continue;
                _active = index;
                return;
            }
            catch (Exception)
            {
            }
        }
    }

    static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = Validate },
        Proxy = AppProxy.Social,
        UseProxy = true,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    { Timeout = TimeSpan.FromSeconds(20) };

    public static bool Validate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (certificate == null) return false;
        using var cert = new X509Certificate2(certificate);
        var hash = cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var ok = Pins.Any(p => string.Equals(hash, p, StringComparison.OrdinalIgnoreCase));
        if (ok) LastHash = hash;
        return ok;
    }

    public static Uri WsUri(string path) => new(ServerUrl.Replace("https://", "wss://").TrimEnd('/') + path);

    public static ClientWebSocket CreateSocket(string token)
    {
        var ws = new ClientWebSocket();
        ws.Options.RemoteCertificateValidationCallback = Validate;
        ws.Options.Proxy = AppProxy.Social;
        ws.Options.SetRequestHeader("Authorization", "Bearer " + token);
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        return ws;
    }

    static async Task<JsonObject> SendAsync(HttpMethod method, string path, string? token, JsonObject? body, CancellationToken ct) =>
        await SendNodeAsync(method, path, token, body, ct) as JsonObject ?? new JsonObject();

    static async Task<JsonArray> SendListAsync(HttpMethod method, string path, string? token, CancellationToken ct) =>
        await SendNodeAsync(method, path, token, null, ct) as JsonArray ?? [];

    static async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string path, string? token, TrackedContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, ServerUrl.TrimEnd('/') + path);
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = content;
        return await Http.SendAsync(request, ct);
    }

    static async Task<HttpResponseMessage> SendWithFallbackAsync(HttpMethod method, string path, string? token, JsonObject? body, CancellationToken ct)
    {
        var used = _active;
        var json = body?.ToJsonString();
        var content = json == null ? null : new TrackedContent(json);
        try
        {
            return await SendOnceAsync(method, path, token, content, ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            await SelectServerAsync();
            var notSent = content is { Started: false } || e is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError };
            if (_active == used || (method != HttpMethod.Get && !notSent)) throw;
            return await SendOnceAsync(method, path, token, json == null ? null : new TrackedContent(json), ct);
        }
    }

    static async Task<JsonNode?> SendNodeAsync(HttpMethod method, string path, string? token, JsonObject? body, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await SendWithFallbackAsync(method, path, token, body, ct);
        }
        catch (HttpRequestException)
        {
            throw new SocialException("offline");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SocialException("offline");
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new SocialException("too_many");
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonNode? json = null;
            try
            {
                json = JsonNode.Parse(text);
            }
            catch (Exception)
            {
            }
            if (!response.IsSuccessStatusCode)
            {
                var error = json as JsonObject;
                throw new SocialException(error.Str("error") ?? "server", error.Long("retryAfter"));
            }
            return json;
        }
    }

    public static async Task<string> RegisterAsync(string username, string password, string email, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "/api/register", null, new JsonObject { ["username"] = username, ["password"] = password, ["email"] = email, ["lang"] = Loc.Instance.Language }, ct);
        return r.Str("username") ?? username;
    }

    public static async Task<(string Token, string Username)> VerifyAsync(string login, string code, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "/api/verify", null, new JsonObject { ["login"] = login, ["code"] = code }, ct);
        return (r.Str("token")!, r.Str("username")!);
    }

    public static Task ResendVerifyAsync(string login, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/api/verify/resend", null, new JsonObject { ["login"] = login, ["lang"] = Loc.Instance.Language }, ct);

    public static async Task<(string Token, string Username)> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "/api/login", null, new JsonObject { ["username"] = username, ["password"] = password }, ct);
        return (r.Str("token")!, r.Str("username")!);
    }

    public static Task ForgotPasswordAsync(string login, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/api/password/forgot", null, new JsonObject { ["login"] = login, ["lang"] = Loc.Instance.Language }, ct);

    public static async Task<(string Token, string Username)> ResetPasswordAsync(string login, string code, string password, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "/api/password/reset", null, new JsonObject { ["login"] = login, ["code"] = code, ["password"] = password }, ct);
        return (r.Str("token")!, r.Str("username")!);
    }

    public static Task LogoutAsync(string token) => SendAsync(HttpMethod.Post, "/api/logout", token, new JsonObject(), default);

    public static async Task<bool?> IsNameTakenAsync(string name, CancellationToken ct = default)
    {
        try
        {
            var r = await SendAsync(HttpMethod.Get, "/api/names/" + Uri.EscapeDataString(name), null, null, ct);
            return r.Bool("taken");
        }
        catch (SocialException)
        {
            return null;
        }
    }

    public static async Task<JsonArray> ReleasesAsync(CancellationToken ct = default) =>
        JsonNode.Parse(await Http.GetStringAsync(ServerUrl.TrimEnd('/') + "/api/releases", ct)) as JsonArray ?? [];

    public static async Task<string?> UsernameAsync(string token, CancellationToken ct = default) =>
        (await SendAsync(HttpMethod.Get, "/api/me", token, null, ct)).Str("username");

    public static async Task<bool> IsAdminAsync(string token, CancellationToken ct = default) =>
        (await SendAsync(HttpMethod.Get, "/api/me", token, null, ct)).Bool("admin") == true;

    public static Task<JsonObject> FriendsAsync(string token, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/api/friends", token, null, ct);

    public static Task<JsonObject> FriendActionAsync(string token, string action, string username, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/api/friends/" + action, token, new JsonObject { ["username"] = username }, ct);

    public static Task<JsonObject> ChatHistoryAsync(string token, string username, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/api/chat/" + Uri.EscapeDataString(username), token, null, ct);

    public static Task<JsonArray> TicketsAsync(string token, bool all, CancellationToken ct = default) =>
        SendListAsync(HttpMethod.Get, all ? "/api/tickets?all=true" : "/api/tickets", token, ct);

    public static Task<JsonObject> TicketAsync(string token, long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/api/tickets/" + id, token, null, ct);

    public static Task<JsonObject> CreateTicketAsync(string token, JsonObject ticket, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/api/tickets", token, ticket, ct);

    public static Task<JsonObject> ReplyTicketAsync(string token, long id, JsonObject reply, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/api/tickets/" + id + "/reply", token, reply, ct);

    public static Task<JsonObject> CloseTicketAsync(string token, long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/api/tickets/" + id + "/close", token, new JsonObject(), ct);

    public static Task<JsonArray> NewsAsync(CancellationToken ct = default) =>
        SendListAsync(HttpMethod.Get, "/api/news", null, ct);

    public static Task<JsonObject> SaveNewsAsync(string token, long? id, JsonObject news, CancellationToken ct = default) =>
        SendAsync(id == null ? HttpMethod.Post : HttpMethod.Put, id == null ? "/api/news" : "/api/news/" + id, token, news, ct);

    public static Task<JsonObject> DeleteNewsAsync(string token, long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, "/api/news/" + id, token, null, ct);

    public static async Task<byte[]?> FileAsync(string path, string? token, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ServerUrl.TrimEnd('/') + path);
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await Http.SendAsync(request, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }
}
