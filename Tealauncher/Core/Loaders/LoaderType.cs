namespace Tealauncher.Core.Loaders;

public enum LoaderType
{
    Vanilla,
    NeoForge,
    Forge,
    Fabric,
    Quilt
}

public sealed record LoaderVersion(string Id, string Display, bool Stable, bool Recommended)
{
    public string Label => Recommended ? Display + "  ★" : Stable ? Display : Display + "  (beta)";
}

public static class LoaderNames
{
    public static string Display(LoaderType type) => type switch
    {
        LoaderType.NeoForge => "NeoForge",
        LoaderType.Forge => "Forge",
        LoaderType.Fabric => "Fabric",
        LoaderType.Quilt => "Quilt",
        _ => Loc.T("loader.vanilla")
    };
}

public sealed class VersionComparer : IComparer<string>
{
    public static readonly VersionComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        var a = Tokenize(x ?? "");
        var b = Tokenize(y ?? "");
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            if (i >= a.Count) return b[i] is string ? 1 : -1;
            if (i >= b.Count) return a[i] is string ? -1 : 1;
            int c = (a[i], b[i]) switch
            {
                (long la, long lb) => la.CompareTo(lb),
                (long, string) => 1,
                (string, long) => -1,
                (string sa, string sb) => string.CompareOrdinal(sa, sb),
                _ => 0
            };
            if (c != 0) return c;
        }
        return 0;
    }

    static List<object> Tokenize(string s)
    {
        var result = new List<object>();
        var i = 0;
        while (i < s.Length)
        {
            if (char.IsDigit(s[i]))
            {
                var start = i;
                while (i < s.Length && char.IsDigit(s[i])) i++;
                result.Add(long.TryParse(s.AsSpan(start, i - start), out var n) ? n : 0L);
            }
            else if (char.IsLetter(s[i]))
            {
                var start = i;
                while (i < s.Length && char.IsLetter(s[i])) i++;
                result.Add(s[start..i].ToLowerInvariant());
            }
            else
            {
                i++;
            }
        }
        return result;
    }
}
