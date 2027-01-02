namespace Tealauncher.Core;

public static class SafePaths
{
    static readonly HashSet<string> Executable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msi", ".msp", ".scr", ".pif",
        ".lnk", ".url", ".reg", ".cpl", ".jar", ".class", ".sh", ".so", ".dylib", ".command", ".app", ".py", ".pyw", ".appref-ms", ".library-ms"
    };

    public static string? Combine(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains('\0') || relative.Contains(':')) return null;
        if (relative.Split('/', '\\').Any(s => s != "." && (s.EndsWith('.') || s.EndsWith(' ')))) return null;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar)));
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    public static bool IsPlainFileName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name != "." && name != ".." && !name.EndsWith('.') && !name.EndsWith(' ');

    public static bool IsExecutable(string path)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)) name = name[..^9];
        return Executable.Contains(Path.GetExtension(name));
    }

    public static bool IsVersion(string? text) =>
        text is { Length: > 0 and <= 64 } && char.IsAsciiLetterOrDigit(text[0]) && !text.Contains("..") && text.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '_' or '+' or '-');

    public static bool IsHttps(string? url, params string[] hosts) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && (hosts.Length == 0 || hosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)));
}
