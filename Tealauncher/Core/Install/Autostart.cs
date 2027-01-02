using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Tealauncher.Core.Install;

[SupportedOSPlatform("windows")]
public static class Autostart
{
    public const string Argument = "--tray";

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string ValueName = "Tealauncher";

    static string? CurrentExe => Environment.ProcessPath is { } p
        && Path.GetFileName(p).StartsWith("Tealauncher", StringComparison.OrdinalIgnoreCase) ? p : null;

    static string Command(string exe) => $"\"{exe}\" {Argument}";

    static string ExeOf(string command) => command.StartsWith('"') && command.IndexOf('"', 1) is > 0 and var end ? command[1..end] : command;

    static string? Registered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) as string;
        }
    }

    public static bool IsEnabled
    {
        get
        {
            if (string.IsNullOrEmpty(Registered)) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
        }
    }

    public static void Enable(string? exe = null)
    {
        exe ??= CurrentExe;
        if (exe == null) return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, Command(exe));
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
        approved?.DeleteValue(ValueName, false);
    }

    public static void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        key?.DeleteValue(ValueName, false);
    }

    public static void Refresh()
    {
        try
        {
            if (AppPaths.IsPortable || CurrentExe is not { } exe) return;
            if (Registered is not { Length: > 0 } saved || saved == Command(exe) || File.Exists(ExeOf(saved))) return;
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            key?.SetValue(ValueName, Command(exe));
        }
        catch (Exception)
        {
        }
    }
}
