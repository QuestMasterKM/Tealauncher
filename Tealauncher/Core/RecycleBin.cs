using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tealauncher.Core;

[SupportedOSPlatform("windows")]
public static class RecycleBin
{
    const uint FoDelete = 3;
    const ushort FofSilent = 0x4;
    const ushort FofNoConfirmation = 0x10;
    const ushort FofAllowUndo = 0x40;
    const ushort FofNoErrorUi = 0x400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileOp
    {
        public IntPtr Hwnd;
        public uint Func;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    static extern int SHFileOperation(ref FileOp op);

    static void EnsureFree(string path)
    {
        var probe = path.TrimEnd('\\', '/') + ".deleting";
        try
        {
            if (Directory.Exists(probe) || File.Exists(probe)) return;
            Directory.Move(path, probe);
            Directory.Move(probe, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!Directory.Exists(path) && Directory.Exists(probe))
            {
                try
                {
                    Directory.Move(probe, path);
                }
                catch (Exception)
                {
                }
            }
            throw new IOException(Loc.T("error_deleteBusy", Path.GetFileName(path)));
        }
    }

    public static void Send(string path)
    {
        path = Path.GetFullPath(path);
        if (!Directory.Exists(path) && !File.Exists(path)) return;
        if (Directory.Exists(path)) EnsureFree(path);
        var op = new FileOp
        {
            Func = FoDelete,
            From = path + "\0\0",
            Flags = FofSilent | FofNoConfirmation | FofAllowUndo | FofNoErrorUi
        };
        var code = SHFileOperation(ref op);
        if (code != 0 || op.Aborted || Directory.Exists(path) || File.Exists(path))
            throw new IOException(Loc.T("error_deleteBusy", Path.GetFileName(path)));
    }
}
