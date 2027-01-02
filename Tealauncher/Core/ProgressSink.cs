namespace Tealauncher.Core;

public interface IProgressSink
{
    void Status(string text);
    void Progress(double fraction);
    void Log(string line);
    void Bytes(long done, long total) { }
}

public sealed class NullSink : IProgressSink
{
    public static readonly NullSink Instance = new();
    public void Status(string text) { }
    public void Progress(double fraction) { }
    public void Log(string line) { }
}
