using System.Text;
using System.Text.RegularExpressions;

namespace Tealauncher.Core.Launch;

public sealed class Log4jParser
{
    readonly StringBuilder _buffer = new();
    bool _inEvent;

    public IEnumerable<string> Feed(string line)
    {
        if (!_inEvent)
        {
            if (!line.TrimStart().StartsWith("<log4j:Event", StringComparison.Ordinal))
            {
                yield return line;
                yield break;
            }
            _inEvent = true;
            _buffer.Clear();
        }

        _buffer.AppendLine(line);
        if (!line.Contains("</log4j:Event>", StringComparison.Ordinal)) yield break;

        _inEvent = false;
        foreach (var formatted in Format(_buffer.ToString())) yield return formatted;
    }

    static IEnumerable<string> Format(string xml)
    {
        var level = Attr(xml, "level") ?? "INFO";
        var thread = Attr(xml, "thread") ?? "main";
        var time = "";
        if (long.TryParse(Attr(xml, "timestamp"), out var ms))
            time = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("HH:mm:ss");
        var message = Cdata(xml, "log4j:Message") ?? "";
        var lines = message.Replace("\r", "").Split('\n');
        yield return $"[{time}] [{thread}/{level}]: {lines[0]}";
        foreach (var extra in lines.Skip(1)) yield return extra;
        var throwable = Cdata(xml, "log4j:Throwable");
        if (throwable == null) yield break;
        foreach (var t in throwable.Replace("\r", "").Split('\n'))
            if (t.Length > 0) yield return t;
    }

    static string? Attr(string xml, string name)
    {
        var m = Regex.Match(xml, name + "=\"([^\"]*)\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    static string? Cdata(string xml, string tag)
    {
        var m = Regex.Match(xml, "<" + tag + @"><!\[CDATA\[(.*?)\]\]></" + tag + ">", RegexOptions.Singleline);
        return m.Success ? m.Groups[1].Value.TrimEnd() : null;
    }
}
