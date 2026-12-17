using System.Diagnostics;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Tealauncher.Core.Social;

namespace Tealauncher.Core.Update;

public sealed record UpdateInfo(string Version, long Size, string Sha256, string Notes, bool Mandatory);

public static class Updater
{
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAETJlMgaW+hBh8RZnyMvc+pl1TTtSX7HZTpS6G7j3hu4GXcP932xq9WdMTxX48MvDZ0IWf8QFHokk5LQhRaVRIwA==";
    const string OldSuffix = ".old.exe";

    static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = SocialApi.Validate },
        Proxy = AppProxy.Social,
        UseProxy = true,
        ConnectTimeout = TimeSpan.FromSeconds(10)
    })
    { Timeout = TimeSpan.FromMinutes(10) };

    static string? ExePath => Environment.ProcessPath is { } p && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && !Path.GetFileNameWithoutExtension(p).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? p : null;

    public static void CleanupOld()
    {
        if (ExePath is not { } exe) return;
        try
        {
            var old = Path.ChangeExtension(exe, null) + OldSuffix;
            if (File.Exists(old)) File.Delete(old);
        }
        catch (Exception)
        {
        }
    }

    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct)
    {
        if (ExePath == null) return null;
        var text = await Http.GetStringAsync(SocialApi.ServerUrl.TrimEnd('/') + "/api/update", ct);
        if (JsonNode.Parse(text) is not JsonObject envelope) return null;
        var manifestBytes = Convert.FromBase64String(envelope.Str("manifest") ?? "");
        var signature = Convert.FromBase64String(envelope.Str("signature") ?? "");
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        if (!key.VerifyData(manifestBytes, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            throw new CryptographicException("Update signature is invalid");
        if (JsonNode.Parse(Encoding.UTF8.GetString(manifestBytes)) is not JsonObject m) return null;
        var version = m.Str("version");
        var sha = m.Str("sha256");
        var size = m.Long("size");
        if (version == null || sha == null || size <= 0 || size > 512L * 1024 * 1024) return null;
        if (!Version.TryParse(version, out var remote) || !Version.TryParse(AppInfo.Version, out var local) || remote <= local) return null;
        return new UpdateInfo(version, size, sha.ToLowerInvariant(), m.Str("notes") ?? "", m.Bool("mandatory") == true);
    }

    public static async Task InstallAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct)
    {
        var exe = ExePath ?? throw new InvalidOperationException("Not running from an exe");
        var dir = Path.GetDirectoryName(exe)!;
        var download = Path.Combine(dir, "Tealauncher.update.tmp");
        try
        {
            using (var response = await Http.GetAsync(SocialApi.ServerUrl.TrimEnd('/') + "/api/update/Tealauncher.exe", HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync(ct);
                await using var output = File.Create(download);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    total += read;
                    if (total > info.Size) throw new InvalidDataException("Update is larger than announced");
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    progress.Report((double)total / info.Size);
                }
            }
            if (new FileInfo(download).Length != info.Size) throw new InvalidDataException("Update size mismatch");
            await using (var check = File.OpenRead(download))
            {
                if (!Convert.ToHexStringLower(await SHA256.HashDataAsync(check, ct)).Equals(info.Sha256, StringComparison.Ordinal))
                    throw new InvalidDataException("Update checksum mismatch");
            }
            var old = Path.ChangeExtension(exe, null) + OldSuffix;
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try
            {
                File.Move(download, exe);
            }
            catch
            {
                File.Move(old, exe);
                throw;
            }
        }
        finally
        {
            if (File.Exists(download)) File.Delete(download);
        }
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = dir });
    }
}
