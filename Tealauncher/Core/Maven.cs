namespace Tealauncher.Core;

public static class Maven
{
    public static string ToPath(string coordinate)
    {
        var ext = "jar";
        var at = coordinate.IndexOf('@');
        if (at >= 0)
        {
            ext = coordinate[(at + 1)..];
            coordinate = coordinate[..at];
        }
        var p = coordinate.Split(':');
        if (p.Length < 3) throw new FormatException(coordinate);
        var classifier = p.Length > 3 ? "-" + p[3] : "";
        return $"{p[0].Replace('.', '/')}/{p[1]}/{p[2]}/{p[1]}-{p[2]}{classifier}.{ext}";
    }

    public static string Key(string coordinate)
    {
        var at = coordinate.IndexOf('@');
        if (at >= 0) coordinate = coordinate[..at];
        var p = coordinate.Split(':');
        return p.Length > 3 ? $"{p[0]}:{p[1]}:{p[3]}" : p.Length > 1 ? $"{p[0]}:{p[1]}" : coordinate;
    }
}
