using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using Tealauncher.Core;

namespace Tealauncher.Services;

public static class ImageCache
{
    static readonly ConcurrentDictionary<string, Task<Bitmap?>> Memory = new();
    static readonly SemaphoreSlim Throttle = new(6, 6);

    public static Task<Bitmap?> GetAsync(string? url) =>
        string.IsNullOrEmpty(url) ? Task.FromResult<Bitmap?>(null) : Memory.GetOrAdd(url, LoadAsync);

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
                var bytes = await Net.Client.GetByteArrayAsync(url);
                await File.WriteAllBytesAsync(file, bytes);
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
