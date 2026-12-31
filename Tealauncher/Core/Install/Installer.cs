using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace Tealauncher.Core.Install;

[SupportedOSPlatform("windows")]
public static class Installer
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Tealauncher";
    const string ExeName = "Tealauncher.exe";

    public static bool IsSetupFile =>
        Environment.ProcessPath is { } p && Path.GetFileNameWithoutExtension(p).Contains("setup", StringComparison.OrdinalIgnoreCase);

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Tealauncher");

    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Tealauncher.lnk");

    static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Tealauncher.lnk");

    public static string? InstalledDir
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") as string is { Length: > 0 } dir && File.Exists(Path.Combine(dir, ExeName)) ? dir : null;
        }
    }

    public static bool IsRunningFrom(string dir)
    {
        var exe = Path.GetFullPath(Path.Combine(dir, ExeName));
        foreach (var p in Process.GetProcessesByName("Tealauncher"))
        {
            try
            {
                if (p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (Exception)
            {
            }
        }
        return false;
    }

    public static async Task<bool> CloseRunningAsync(string dir)
    {
        if (!IsRunningFrom(dir)) return true;
        await Task.Run(() => SingleInstance.TrySend(SingleInstance.Exit));
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(250);
            if (!IsRunningFrom(dir)) return true;
        }
        return false;
    }

    public static async Task<string> InstallAsync(string dir, bool desktop, bool startMenu, bool autostart, IProgress<double> progress)
    {
        var source = Environment.ProcessPath ?? throw new InvalidOperationException("No process path");
        dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, ExeName);
        var tmp = target + ".installing";
        await using (var input = File.OpenRead(source))
        await using (var output = File.Create(tmp))
        {
            var buffer = new byte[1 << 20];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                progress.Report((double)done / input.Length * 0.9);
            }
        }
        File.Move(tmp, target, true);
        if (desktop) CreateLink(DesktopLink, target);
        else if (File.Exists(DesktopLink)) File.Delete(DesktopLink);
        if (startMenu) CreateLink(StartMenuLink, target);
        else if (File.Exists(StartMenuLink)) File.Delete(StartMenuLink);
        if (autostart) Autostart.Enable(target);
        else Autostart.Disable();
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", "Tealauncher");
            key.SetValue("DisplayVersion", AppInfo.Version);
            key.SetValue("Publisher", "Tealauncher");
            key.SetValue("DisplayIcon", target + ",0");
            key.SetValue("InstallLocation", dir);
            key.SetValue("UninstallString", $"\"{target}\" --uninstall");
            key.SetValue("URLInfoAbout", AppInfo.DiscordUrl);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", (int)(new FileInfo(target).Length / 1024), RegistryValueKind.DWord);
        }
        progress.Report(1);
        return target;
    }

    static void CreateLink(string path, string target) => CreateShortcut(path, target, null, "Tealauncher");

    public static void CreateShortcut(string path, string target, string? arguments, string description)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target) ?? "");
            link.SetIconLocation(target, 0);
            link.SetDescription(description);
            if (arguments != null) link.SetArguments(arguments);
            ((IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink
    {
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    public static void RefreshRegisteredVersion()
    {
        try
        {
            if (Environment.ProcessPath is not { } exe || InstalledDir is not { } dir) return;
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(exe)), Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey, true);
            key?.SetValue("DisplayVersion", AppInfo.Version);
        }
        catch (Exception)
        {
        }
    }

    public static void Uninstall(bool removeData)
    {
        var dir = InstalledDir ?? Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
        foreach (var link in new[] { DesktopLink, StartMenuLink })
        {
            try
            {
                if (File.Exists(link)) File.Delete(link);
            }
            catch (IOException)
            {
            }
        }
        Autostart.Disable();
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        if (removeData && Directory.Exists(AppPaths.Root) && !AppPaths.Root.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.Delete(AppPaths.Root, true);
            }
            catch (Exception)
            {
            }
        }
        if (dir.Length > 3 && File.Exists(Path.Combine(dir, ExeName)) && Path.GetFileName(dir).Equals("Tealauncher", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c for /l %i in (1,1,200) do (ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{dir}\" & if not exist \"{dir}\" exit)") { UseShellExecute = false, CreateNoWindow = true });
        }
    }
}
