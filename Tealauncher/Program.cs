using Avalonia;
using Tealauncher.Core;

namespace Tealauncher;

internal static class Program
{
    public static string? LaunchFolder { get; private set; }
    public static bool UninstallMode { get; private set; }
    public static bool TrayMode { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        var launchIndex = Array.IndexOf(args, "--launch");
        if (launchIndex >= 0 && launchIndex + 1 < args.Length) LaunchFolder = args[launchIndex + 1];
        UninstallMode = args.Contains("--uninstall");
        TrayMode = OperatingSystem.IsWindows() && LaunchFolder == null && args.Contains(Core.Install.Autostart.Argument);
        var setup = OperatingSystem.IsWindows() && Core.Install.Installer.IsSetupFile;
        if (!UninstallMode && !setup && SingleInstance.TrySend(LaunchFolder != null ? "launch\n" + LaunchFolder : TrayMode ? "" : "show")) return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteCrash(e.Exception);
            e.SetObserved();
        };
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    public static void WriteCrash(Exception? e)
    {
        if (e == null) return;
        try
        {
            var dir = Path.Combine(AppPaths.Root, "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "launcher-errors.log"), $"[{DateTime.Now:u}] {e}\n\n");
        }
        catch (IOException)
        {
        }
    }
}
