using Avalonia.Media.Imaging;
using Tealauncher.Core.Social;

namespace Tealauncher.Services;

public static class SocialPictures
{
    static readonly BoundedCache<string, Bitmap> Cache = new(48);

    public static async Task<Bitmap?> LoadAsync(string token, string path, int width)
    {
        if (Cache.TryGet(path, out var cached)) return cached;
        var bytes = await SocialApi.FileAsync(path, token);
        if (bytes == null) return null;
        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes);
                return BitmapLoader.Limited(stream, width);
            });
            Cache.Set(path, bitmap);
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
