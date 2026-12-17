using System.Reflection;

namespace Tealauncher.Core;

public static class Terms
{
    public const int Version = 1;

    public static string Text()
    {
        var lang = LauncherSettings.Current.Language == "en" ? "en" : "ru";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Legal/terms.{lang}.txt");
        if (stream == null) return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static bool Accepted => LauncherSettings.Current.AcceptedTermsVersion >= Version;
}
