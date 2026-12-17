using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Tealauncher.Core.Social;

public static class SkinApi
{
    static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        SslOptions = new System.Net.Security.SslClientAuthenticationOptions { RemoteCertificateValidationCallback = SocialApi.Validate },
        Proxy = AppProxy.Social,
        UseProxy = true
    })
    { Timeout = TimeSpan.FromSeconds(30) };

    static async Task<JsonObject> Send(HttpMethod method, string path, string token, JsonObject? body)
    {
        using var request = new HttpRequestMessage(method, SocialApi.ServerUrl.TrimEnd('/') + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request);
        }
        catch (Exception)
        {
            throw new SocialException("offline");
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            JsonObject? json = null;
            try
            {
                json = JsonNode.Parse(text) as JsonObject;
            }
            catch (Exception)
            {
            }
            if (!response.IsSuccessStatusCode) throw new SocialException(json.Str("error") ?? (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests ? "too_many" : "server"));
            return json ?? new JsonObject();
        }
    }

    public static Task<JsonObject> GetAsync(string token) => Send(HttpMethod.Get, "/api/skin", token, null);

    public static Task<JsonObject> UploadSkinAsync(string token, byte[] png, string model) =>
        Send(HttpMethod.Post, "/api/skin", token, new JsonObject { ["png"] = Convert.ToBase64String(png), ["model"] = model });

    public static Task<JsonObject> ImportAsync(string token, string source, string name) =>
        Send(HttpMethod.Post, "/api/skin/import", token, new JsonObject { ["source"] = source, ["name"] = name });

    public static Task<JsonObject> ResetAsync(string token) => Send(HttpMethod.Post, "/api/skin/reset", token, new JsonObject());

    public static Task<JsonObject> SetCapeAsync(string token, string cape, byte[]? png) =>
        Send(HttpMethod.Post, "/api/cape", token, png == null ? new JsonObject { ["cape"] = cape } : new JsonObject { ["cape"] = cape, ["png"] = Convert.ToBase64String(png) });
}
