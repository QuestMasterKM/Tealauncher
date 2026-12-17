using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Tealauncher.Core.Social;

namespace Tealauncher.Core.Update;

public static class Publisher
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Tealauncher.UpdateKey.v1");

    static string KeyPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TealauncherRelease", "update-key.bin");

    static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = SocialApi.Validate },
        Proxy = AppProxy.Social,
        UseProxy = true
    })
    { Timeout = TimeSpan.FromMinutes(10) };

    public static bool HasKey => OperatingSystem.IsWindows() && File.Exists(KeyPath);

    public static string? ReadVersion(string exe)
    {
        var v = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
        if (string.IsNullOrWhiteSpace(v)) return null;
        var plus = v.IndexOf('+');
        if (plus > 0) v = v[..plus];
        return Version.TryParse(v, out _) ? v : null;
    }

    static ECDsa LoadKey()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), Entropy, DataProtectionScope.CurrentUser), out _);
        if (Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()) != Updater.PublicKey)
            throw new CryptographicException(Loc.T("admin_wrongKey"));
        return key;
    }

    public static async Task PublishAsync(string token, string exe, string notes, bool mandatory, CancellationToken ct)
    {
        var version = ReadVersion(exe) ?? throw new InvalidDataException(Loc.T("admin_noVersion"));
        var bytes = await File.ReadAllBytesAsync(exe, ct);
        if (bytes.Length < 2 || bytes[0] != (byte)'M' || bytes[1] != (byte)'Z') throw new InvalidDataException(Loc.T("admin_notExe"));
        using var key = LoadKey();
        var manifest = new JsonObject
        {
            ["version"] = version,
            ["size"] = bytes.Length,
            ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            ["notes"] = notes.Trim(),
            ["mandatory"] = mandatory,
            ["published"] = DateTimeOffset.UtcNow.ToString("O")
        };
        var manifestBytes = Encoding.UTF8.GetBytes(manifest.ToJsonString());
        var signature = key.SignData(manifestBytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        using var request = new HttpRequestMessage(HttpMethod.Post, SocialApi.ServerUrl.TrimEnd('/') + "/api/admin/release")
        {
            Content = new StreamContent(File.OpenRead(exe))
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Add("X-Manifest", Convert.ToBase64String(manifestBytes));
        request.Headers.Add("X-Signature", Convert.ToBase64String(signature));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(Loc.T("admin_uploadFailed", (int)response.StatusCode, await response.Content.ReadAsStringAsync(ct)));
    }
}
