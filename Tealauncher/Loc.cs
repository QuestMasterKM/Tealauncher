using System.ComponentModel;
using System.Text.Json;
using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace Tealauncher;

public sealed class Loc
{
    public static Loc Instance { get; } = new();
    public static readonly IReadOnlyList<(string Code, string Name)> Languages = [("ru", "Русский"), ("en", "English")];

    Dictionary<string, string> _strings = new();
    Dictionary<string, string> _fallback = new();

    public event Action? LanguageChanged;
    public string Language { get; private set; } = "ru";

    Loc()
    {
        _fallback = LoadLanguage("en");
        _strings = LoadLanguage("ru");
    }

    public string this[string key] =>
        _strings.TryGetValue(key, out var v) ? v : _fallback.TryGetValue(key, out var f) ? f : key;

    public static string T(string key) => Instance[key];

    public static string T(string key, params object?[] args)
    {
        try
        {
            return string.Format(Instance[key], args);
        }
        catch (FormatException)
        {
            return Instance[key];
        }
    }

    public void SetLanguage(string code)
    {
        if (!Languages.Any(l => l.Code == code)) code = "ru";
        Language = code;
        _strings = LoadLanguage(code);
        LanguageChanged?.Invoke();
    }

    static Dictionary<string, string> LoadLanguage(string code)
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream($"Tealauncher.Lang.{code}.json");
        if (stream == null) return new Dictionary<string, string>();
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();
    }
}

public sealed class LocItem : INotifyPropertyChanged
{
    readonly string _key;

    public LocItem(string key)
    {
        _key = key;
        Loc.Instance.LanguageChanged += () => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    public string Value => Loc.T(_key);

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class TExtension : MarkupExtension
{
    public TExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding(nameof(LocItem.Value)) { Source = new LocItem(Key), Mode = BindingMode.OneWay };
}
