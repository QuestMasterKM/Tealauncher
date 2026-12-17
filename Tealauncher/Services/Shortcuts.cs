namespace Tealauncher.Services;

public static class Shortcuts
{
    public static string CreateDesktopShortcut(string title, string instanceFolder)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unknown");
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(title.Select(c => invalid.Contains(c) ? '_' : c).ToArray());

        if (!OperatingSystem.IsWindows())
        {
            var script = Path.Combine(desktop, safe + ".sh");
            File.WriteAllText(script, $"#!/bin/sh\n\"{exe}\" --launch \"{instanceFolder}\"\n");
            File.SetUnixFileMode(script, File.GetUnixFileMode(script) | UnixFileMode.UserExecute);
            return script;
        }

        var path = Path.Combine(desktop, safe + ".lnk");
        Core.Install.Installer.CreateShortcut(path, exe, $"--launch \"{instanceFolder}\"", title);
        return path;
    }
}
