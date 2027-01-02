using System.Security.Cryptography;
using System.Text;

namespace Tealauncher.Core;

public static class FileGuard
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Tealauncher.FileGuard.v1");
    static readonly object Gate = new();
    static byte[]? _key;
    static bool _fresh;

    public static List<string> Restored { get; } = [];

    static string KeyPath => Path.Combine(AppPaths.Root, "guard.key");

    static byte[]? Key
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return null;
            lock (Gate)
            {
                if (_key != null) return _key;
                try
                {
                    if (File.Exists(KeyPath))
                    {
                        _key = ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), Entropy, DataProtectionScope.CurrentUser);
                        return _key;
                    }
                }
                catch (CryptographicException)
                {
                }
                _fresh = !File.Exists(KeyPath);
                var key = RandomNumberGenerator.GetBytes(32);
                Directory.CreateDirectory(AppPaths.Root);
                File.WriteAllBytes(KeyPath, ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser));
                _key = key;
                return _key;
            }
        }
    }

    static string Sign(byte[] key, string path, byte[] data)
    {
        var name = Encoding.UTF8.GetBytes(Path.GetFileName(path).ToLowerInvariant() + "\n");
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, name.Concat(data).ToArray()));
    }

    public static void Seal(string path)
    {
        if (Key is not { } key || !OperatingSystem.IsWindows() || !File.Exists(path)) return;
        try
        {
            var data = File.ReadAllBytes(path);
            File.WriteAllText(path + ".sig", Sign(key, path, data));
            File.WriteAllBytes(path + ".bak", ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static void Check(string path)
    {
        if (Key is not { } key || !OperatingSystem.IsWindows()) return;
        try
        {
            var sig = path + ".sig";
            if (!File.Exists(sig))
            {
                if (_fresh || !File.Exists(path))
                {
                    Seal(path);
                    return;
                }
                byte[]? backup = null;
                try
                {
                    if (File.Exists(path + ".bak")) backup = ProtectedData.Unprotect(File.ReadAllBytes(path + ".bak"), Entropy, DataProtectionScope.CurrentUser);
                }
                catch (CryptographicException)
                {
                }
                if (backup != null) File.WriteAllBytes(path, backup);
                else File.Delete(path);
                Seal(path);
                lock (Gate) Restored.Add(Path.GetFileName(path));
                return;
            }
            if (File.Exists(path) && string.Equals(File.ReadAllText(sig).Trim(), Sign(key, path, File.ReadAllBytes(path)), StringComparison.Ordinal)) return;
            byte[]? good = null;
            try
            {
                if (File.Exists(path + ".bak")) good = ProtectedData.Unprotect(File.ReadAllBytes(path + ".bak"), Entropy, DataProtectionScope.CurrentUser);
            }
            catch (CryptographicException)
            {
            }
            if (good != null && string.Equals(File.ReadAllText(sig).Trim(), Sign(key, path, good), StringComparison.Ordinal))
                File.WriteAllBytes(path, good);
            else
            {
                if (File.Exists(path)) File.Delete(path);
                File.Delete(sig);
                File.Delete(path + ".bak");
            }
            lock (Gate) Restored.Add(Path.GetFileName(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
