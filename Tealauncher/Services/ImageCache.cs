using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using Tealauncher.Core;

namespace Tealauncher.Services;

public static class ImageCache
{
    static readonly BoundedCache<string, Task<Bitmap?>> Memory = new(200);
    static readonly SemaphoreSlim Throttle = new(6, 6);

    public static Task<Bitmap?> GetAsync(string? url)
    {
        if (string.IsNullOrEmpty(url)) return Task.FromResult<Bitmap?>(null);
        lock (Memory)
        {
            if (Memory.TryGet(url, out var cached)) return cached;
            var task = LoadAsync(url);
            Memory.Set(url, task);
            return task;
        }
    }

    static async Task<Bitmap?> LoadAsync(string url)
    {
        var dir = Path.Combine(AppPaths.Cache, "icons");
        var file = Path.Combine(dir, Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(url))));
        await Throttle.WaitAsync();
        try
        {
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(dir);
                var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    await using (var input = await Net.Client.GetStreamAsync(url, cts.Token))
                    await using (var output = File.Create(tmp))
                        await input.CopyToAsync(output, cts.Token);
                    File.Move(tmp, file, true);
                }
                finally
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
            }
            await using var stream = File.OpenRead(file);
            return Bitmap.DecodeToWidth(stream, 64);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            Throttle.Release();
        }
    }
}
