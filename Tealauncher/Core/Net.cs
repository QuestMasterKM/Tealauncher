using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Tealauncher.Core;

public sealed record DownloadItem(string Url, string Path, string? Sha1 = null, long Size = 0, IReadOnlyList<string>? Mirrors = null);

public static class Net
{
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(45);

    public static readonly HttpClient Client = CreateClient();

    static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            MaxConnectionsPerServer = 16,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            Proxy = AppProxy.Downloads,
            UseProxy = true
        };
        var client = new HttpClient(new ModrinthRoute(handler)) { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Tealauncher/" + AppInfo.Version);
        return client;
    }

    public static Task<string> GetStringAsync(string url, CancellationToken ct = default) =>
        Client.GetStringAsync(url, ct);

    public static async Task<JsonNode> GetJsonAsync(string url, CancellationToken ct = default) =>
        JsonNode.Parse(await Client.GetStringAsync(url, ct)) ?? throw new InvalidDataException(url);

    public static async Task<JsonNode> GetJsonCachedAsync(string url, string cacheName, CancellationToken ct = default)
    {
        var file = System.IO.Path.Combine(AppPaths.Cache, cacheName);
        try
        {
            var text = await Client.GetStringAsync(url, ct);
            var node = JsonNode.Parse(text) ?? throw new InvalidDataException(url);
            Directory.CreateDirectory(AppPaths.Cache);
            await File.WriteAllTextAsync(file, text, ct);
            return node;
        }
        catch (Exception) when (!ct.IsCancellationRequested && File.Exists(file))
        {
            return JsonNode.Parse(await File.ReadAllTextAsync(file, ct)) ?? throw new InvalidDataException(file);
        }
    }

    public static string Sha1Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA1.HashData(stream));
    }

    public static bool IsPresent(DownloadItem item)
    {
        var info = new FileInfo(item.Path);
        if (!info.Exists) return false;
        if (item.Size > 0) return info.Length == item.Size;
        return info.Length > 0 || item.Size == 0;
    }

    public static async Task DownloadFileAsync(DownloadItem item, CancellationToken ct = default, Action<long>? received = null)
    {
        var urls = new List<string>();
        foreach (var raw in new[] { item.Url }.Concat(item.Mirrors ?? []))
        {
            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) continue;
            if (uri.Scheme == Uri.UriSchemeHttp)
            {
                var secure = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri.ToString();
                if (!urls.Contains(secure)) urls.Add(secure);
                if (item.Sha1 != null && !urls.Contains(raw)) urls.Add(raw);
            }
            else if (uri.Scheme == Uri.UriSchemeHttps && !urls.Contains(raw)) urls.Add(raw);
        }
        if (urls.Count == 0) throw new InvalidOperationException($"No URL for {item.Path}");

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(item.Path)!);
        var tmp = item.Path + ".part";
        Exception? last = null;
        foreach (var url in urls)
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                long got = 0;
                try
                {
                    using (var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        if (response.StatusCode == HttpStatusCode.NotFound)
                        {
                            last = new HttpRequestException($"404: {url}");
                            break;
                        }
                        response.EnsureSuccessStatusCode();
                        await using var input = await response.Content.ReadAsStreamAsync(ct);
                        await using var output = File.Create(tmp);
                        await CopyAsync(input, output, ct, n =>
                        {
                            got += n;
                            received?.Invoke(n);
                        });
                    }
                    if (item.Sha1 != null && !string.Equals(Sha1Of(tmp), item.Sha1, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"SHA1 mismatch: {url}");
                    File.Move(tmp, item.Path, true);
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    TryDelete(tmp);
                    throw;
                }
                catch (Exception e)
                {
                    last = e;
                    received?.Invoke(-got);
                    TryDelete(tmp);
                    await Task.Delay(400 * (attempt + 1), ct);
                }
            }
        }
        throw new IOException($"Download failed: {System.IO.Path.GetFileName(item.Path)} ({last?.Message})", last);
    }

    static async Task CopyAsync(Stream input, Stream output, CancellationToken ct, Action<int> received)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buffer = new byte[81920];
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            var read = await input.ReadAsync(buffer, stall.Token);
            if (read == 0) return;
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            received(read);
        }
    }

    public static async Task DownloadAllAsync(IEnumerable<DownloadItem> items, IProgressSink sink, string statusText, CancellationToken ct = default)
    {
        var todo = items
            .GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Where(i => !IsPresent(i))
            .ToList();
        if (todo.Count == 0) return;

        var done = 0;
        long bytes = 0;
        var total = todo.All(i => i.Size > 0) ? todo.Sum(i => i.Size) : 0;
        sink.Status($"{statusText} (0/{todo.Count})");
        sink.Progress(0);
        await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = 12, CancellationToken = ct }, async (item, token) =>
        {
            await DownloadFileAsync(item, token, total == 0 ? null : n =>
            {
                var now = Math.Clamp(Interlocked.Add(ref bytes, n), 0, total);
                sink.Bytes(now, total);
                sink.Progress((double)now / total);
            });
            var n = Interlocked.Increment(ref done);
            sink.Status($"{statusText} ({n}/{todo.Count})");
            if (total == 0) sink.Progress((double)n / todo.Count);
        });
        sink.Bytes(0, 0);
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
