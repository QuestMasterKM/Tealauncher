using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Tealauncher.Core;

public static class SingleInstance
{
    public const string Exit = "exit";

    static string PipeName
    {
        get
        {
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(AppPaths.Root.ToLowerInvariant() + "|" + Environment.UserName)))[..16];
            return "Tealauncher-" + id;
        }
    }

    public static bool TrySend(string message)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(400);
            var bytes = Encoding.UTF8.GetBytes(message);
            pipe.Write(bytes);
            pipe.Flush();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void Listen(Action<string> onMessage)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    pipe.WaitForConnection();
                    using var ms = new MemoryStream();
                    var buffer = new byte[4096];
                    int read;
                    while (ms.Length < 8192 && (read = pipe.Read(buffer)) > 0) ms.Write(buffer, 0, read);
                    var text = Encoding.UTF8.GetString(ms.ToArray());
                    if (text.Length > 0) onMessage(text);
                }
                catch (Exception)
                {
                    Thread.Sleep(500);
                }
            }
        })
        { IsBackground = true, Name = "single-instance" };
        thread.Start();
    }
}
