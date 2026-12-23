using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Tealauncher.Core;
using Tealauncher.Services;

namespace Tealauncher.Appearance;

public static class ThemeManager
{
    static StyleInclude? _variantStyles;
    static string? _variantStyleName;

    public static ThemeDefinition Current { get; private set; } = BuiltInThemes.All[0];
    public static event Action? Changed;

    public static string ThemesDir => Path.Combine(AppPaths.Root, "themes");

    public static List<ThemeDefinition> All()
    {
        var list = BuiltInThemes.All.ToList();
        if (Directory.Exists(ThemesDir))
        {
            foreach (var file in Directory.GetFiles(ThemesDir, "*.json"))
            {
                var theme = JsonUtil.Load<ThemeDefinition>(file);
                if (theme == null) continue;
                theme.Id = "custom:" + Path.GetFileNameWithoutExtension(file);
                theme.BuiltIn = false;
                list.Add(theme);
            }
        }
        return list;
    }

    public static string DisplayName(ThemeDefinition theme) => theme.BuiltIn ? Loc.T(theme.Name) : theme.Name;

    public static ThemeDefinition Find(string? id) => All().FirstOrDefault(t => t.Id == id) ?? BuiltInThemes.All[0];

    public static string SaveCustom(ThemeDefinition theme)
    {
        Directory.CreateDirectory(ThemesDir);
        var invalid = Path.GetInvalidFileNameChars();
        var fileName = new string(theme.Name.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "theme";
        var path = Path.Combine(ThemesDir, fileName + ".json");
        theme.BuiltIn = false;
        theme.Id = "custom:" + fileName;
        JsonUtil.Save(path, theme);
        return theme.Id;
    }

    public static void DeleteCustom(ThemeDefinition theme)
    {
        if (theme.BuiltIn || !theme.Id.StartsWith("custom:")) return;
        var path = Path.Combine(ThemesDir, theme.Id["custom:".Length..] + ".json");
        if (File.Exists(path)) File.Delete(path);
    }

    public static void Apply(ThemeDefinition theme)
    {
        var app = Application.Current;
        if (app == null) return;
        Current = theme;
        app.RequestedThemeVariant = theme.Base == "light" ? ThemeVariant.Light : ThemeVariant.Dark;
        var c = theme.Colors;
        var r = app.Resources;

        var accent = ParseColor(c.Accent, Color.Parse("#2BB3A3"));
        r["SystemAccentColor"] = accent;
        r["SystemAccentColorLight1"] = Mix(accent, Colors.White, 0.15);
        r["SystemAccentColorLight2"] = Mix(accent, Colors.White, 0.30);
        r["SystemAccentColorLight3"] = Mix(accent, Colors.White, 0.45);
        r["SystemAccentColorDark1"] = Mix(accent, Colors.Black, 0.15);
        r["SystemAccentColorDark2"] = Mix(accent, Colors.Black, 0.30);
        r["SystemAccentColorDark3"] = Mix(accent, Colors.Black, 0.45);

        IBrush background = Solid(c.Background);
        IBrush panel = Solid(c.Panel);
        IBrush panelDark = Solid(c.PanelDark);
        if (!string.IsNullOrEmpty(theme.Texture))
        {
            background = Textures.Brush(theme.Texture, 0.45);
            panel = Textures.Brush(theme.Texture == "dirt" ? "stone" : theme.Texture, 0.35);
        }
        r["BackgroundBrush"] = background;
        r["PanelBrush"] = panel;
        r["PanelDarkBrush"] = panelDark;
        r["BorderSoftBrush"] = Solid(c.Border);
        r["TextBrush"] = Solid(c.Text);
        r["MutedTextBrush"] = Solid(c.MutedText);
        r["AccentBrush"] = new SolidColorBrush(accent);
        r["AccentTextBrush"] = Solid(c.AccentText);
        r["SelectedTileBrush"] = Solid(c.Selected);
        r["DangerBrush"] = Solid(c.Danger);
        r["SuccessBrush"] = Solid(c.Success);
        r["WarningBrush"] = Solid(c.Warning);
        r["ButtonBrush"] = Solid(c.Button);
        r["InputBrush"] = Solid(c.Input);
        r["BackgroundImageBrush"] = BackgroundImage(theme);

        var text = Solid(c.Text);
        var buttonText = Solid(c.ButtonText);
        r["ButtonBackground"] = Solid(c.Button);
        r["ButtonBackgroundPointerOver"] = Solid(c.ButtonHover);
        r["ButtonBackgroundPressed"] = Solid(c.ButtonHover);
        r["ButtonForeground"] = buttonText;
        r["ButtonForegroundPointerOver"] = buttonText;
        r["ButtonForegroundPressed"] = buttonText;
        r["ButtonBorderBrush"] = Solid(c.Border);
        r["ButtonBorderBrushPointerOver"] = Solid(c.Border);
        r["ToggleButtonBackground"] = Solid(c.Button);
        r["ToggleButtonBackgroundPointerOver"] = Solid(c.ButtonHover);
        r["ToggleButtonForeground"] = buttonText;
        r["TextControlBackground"] = Solid(c.Input);
        r["TextControlBackgroundPointerOver"] = Solid(c.Input);
        r["TextControlBackgroundFocused"] = Solid(c.Input);
        r["TextControlForeground"] = text;
        r["TextControlForegroundPointerOver"] = text;
        r["TextControlForegroundFocused"] = text;
        r["TextControlBorderBrush"] = Solid(c.Border);
        r["TextControlPlaceholderForeground"] = Solid(c.MutedText);
        r["ComboBoxBackground"] = Solid(c.Input);
        r["ComboBoxBackgroundPointerOver"] = Solid(c.Input);
        r["ComboBoxForeground"] = text;
        r["ComboBoxBorderBrush"] = Solid(c.Border);
        r["ComboBoxDropDownBackground"] = Solid(c.Panel);
        r["CheckBoxForegroundUnchecked"] = text;
        r["CheckBoxForegroundChecked"] = text;
        r["RadioButtonForeground"] = text;
        r["SystemControlForegroundBaseHighBrush"] = text;
        r["SystemControlHighlightListAccentLowBrush"] = new SolidColorBrush(accent, 0.55);
        r["SystemControlHighlightListAccentMediumBrush"] = new SolidColorBrush(accent, 0.70);
        r["SystemControlHighlightListAccentHighBrush"] = new SolidColorBrush(accent, 0.80);
        r["SystemControlHighlightListLowBrush"] = new SolidColorBrush(Mix(ParseColor(c.PanelDark, Colors.Black), ParseColor(c.Text, Colors.White), 0.08));
        r["FlyoutPresenterBackground"] = Solid(c.Panel);
        r["MenuFlyoutPresenterBackground"] = Solid(c.Panel);

        var radius = new CornerRadius(theme.CornerRadius);
        r["ControlCornerRadius"] = radius;
        r["OverlayCornerRadius"] = radius;
        r["ThemeCornerRadius"] = radius;
        r["ThemeFontFamily"] = new FontFamily(string.IsNullOrWhiteSpace(theme.FontFamily) ? "Inter" : theme.FontFamily);
        r["ThemeFontSize"] = theme.FontSize > 6 ? theme.FontSize : 13;

        ApplyVariantStyles(app, theme.Style);
        Changed?.Invoke();
    }

    static void ApplyVariantStyles(Application app, string style)
    {
        var wanted = style switch { "win95" => "Win95", "minecraft" => "Minecraft", _ => null };
        if (wanted == _variantStyleName) return;
        if (_variantStyles != null) app.Styles.Remove(_variantStyles);
        _variantStyles = null;
        _variantStyleName = wanted;
        if (wanted == null) return;
        var baseUri = new Uri("avares://Tealauncher/");
        _variantStyles = new StyleInclude(baseUri) { Source = new Uri($"avares://Tealauncher/Styles/{wanted}.axaml") };
        app.Styles.Add(_variantStyles);
    }

    static IBrush BackgroundImage(ThemeDefinition theme)
    {
        if (string.IsNullOrEmpty(theme.BackgroundImage) || !File.Exists(theme.BackgroundImage)) return Brushes.Transparent;
        try
        {
            using var stream = File.OpenRead(theme.BackgroundImage);
            return new ImageBrush(BitmapLoader.Limited(stream, 2560))
            {
                Stretch = Stretch.UniformToFill,
                Opacity = Math.Clamp(theme.BackgroundImageOpacity, 0.05, 1)
            };
        }
        catch (Exception)
        {
            return Brushes.Transparent;
        }
    }

    public static Color ParseColor(string? value, Color fallback) =>
        !string.IsNullOrWhiteSpace(value) && Color.TryParse(value.Trim(), out var c) ? c : fallback;

    static IBrush Solid(string value) => new SolidColorBrush(ParseColor(value, Colors.Magenta));

    static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        255,
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));
}
