namespace Tealauncher.Appearance;

public sealed class ThemeColors
{
    public string Background { get; set; } = "#25262A";
    public string Panel { get; set; } = "#2B2D31";
    public string PanelDark { get; set; } = "#1F2023";
    public string Border { get; set; } = "#3A3C42";
    public string Text { get; set; } = "#E6E7EA";
    public string MutedText { get; set; } = "#A3A6AD";
    public string Accent { get; set; } = "#2BB3A3";
    public string AccentText { get; set; } = "#FFFFFF";
    public string Button { get; set; } = "#3A3C42";
    public string ButtonHover { get; set; } = "#46484F";
    public string ButtonText { get; set; } = "#E6E7EA";
    public string Input { get; set; } = "#1F2023";
    public string Selected { get; set; } = "#2A4D4A";
    public string Danger { get; set; } = "#FF7B72";
    public string Success { get; set; } = "#5BD27A";
    public string Warning { get; set; } = "#E3C26B";

    public ThemeColors Clone() => (ThemeColors)MemberwiseClone();
}

public sealed class ThemeDefinition
{
    public string Id { get; set; } = "dark";
    public string Name { get; set; } = "Dark";
    public string Base { get; set; } = "dark";
    public string Style { get; set; } = "flat";
    public ThemeColors Colors { get; set; } = new();
    public string? Texture { get; set; }
    public string? BackgroundImage { get; set; }
    public double BackgroundImageOpacity { get; set; } = 0.55;
    public double CornerRadius { get; set; } = 4;
    public string FontFamily { get; set; } = "Inter";
    public double FontSize { get; set; } = 13;
    public bool BuiltIn { get; set; }

    public ThemeDefinition Clone()
    {
        var copy = (ThemeDefinition)MemberwiseClone();
        copy.Colors = Colors.Clone();
        copy.BuiltIn = false;
        return copy;
    }
}

public static class BuiltInThemes
{
    public static IReadOnlyList<ThemeDefinition> All { get; } =
    [
        new()
        {
            Id = "main", Name = "theme_main", BuiltIn = true,
            Colors = new ThemeColors
            {
                Background = "#242226", Panel = "#2E2B31", PanelDark = "#1C1A1E", Border = "#454049",
                Text = "#ECE9EE", MutedText = "#AAA4B0", Accent = "#8B45CF", AccentText = "#FFFFFF",
                Button = "#3B3740", ButtonHover = "#48434E", ButtonText = "#ECE9EE", Input = "#1C1A1E",
                Selected = "#46325C", Danger = "#FF8A80", Success = "#6CC46C", Warning = "#E3B75B"
            }
        },
        new()
        {
            Id = "dark", Name = "theme_dark", BuiltIn = true
        },
        new()
        {
            Id = "light", Name = "theme_light", Base = "light", BuiltIn = true,
            Colors = new ThemeColors
            {
                Background = "#F3F4F6", Panel = "#FFFFFF", PanelDark = "#FAFAFB", Border = "#D9DCE1",
                Text = "#1D1F23", MutedText = "#61656E", Accent = "#1E8C80", AccentText = "#FFFFFF",
                Button = "#E6E8EC", ButtonHover = "#DADDE2", ButtonText = "#1D1F23", Input = "#FFFFFF",
                Selected = "#CDEDE9", Danger = "#C9372C", Success = "#1F8F3A", Warning = "#A86B00"
            }
        },
        new()
        {
            Id = "tea", Name = "theme_tea", BuiltIn = true, CornerRadius = 8,
            Colors = new ThemeColors
            {
                Background = "#17121F", Panel = "#211A2C", PanelDark = "#120E19", Border = "#3A2E4D",
                Text = "#EEE6FA", MutedText = "#A99BBE", Accent = "#A15CE6", AccentText = "#FFFFFF",
                Button = "#30263F", ButtonHover = "#3D3150", ButtonText = "#EEE6FA", Input = "#120E19",
                Selected = "#3E2A5C", Danger = "#FF7B8A", Success = "#6FD89A", Warning = "#E8C46A"
            }
        },
        new()
        {
            Id = "ember", Name = "theme_ember", BuiltIn = true, CornerRadius = 6,
            Colors = new ThemeColors
            {
                Background = "#1B1B1F", Panel = "#232328", PanelDark = "#141417", Border = "#36363D",
                Text = "#F1F1F3", MutedText = "#A5A5AE", Accent = "#F16436", AccentText = "#FFFFFF",
                Button = "#2F2F36", ButtonHover = "#3A3A42", ButtonText = "#F1F1F3", Input = "#141417",
                Selected = "#4A2A1E", Danger = "#FF6B6B", Success = "#5BD27A", Warning = "#F2C14E"
            }
        },
        new()
        {
            Id = "mint", Name = "theme_mint", BuiltIn = true, CornerRadius = 10,
            Colors = new ThemeColors
            {
                Background = "#16181C", Panel = "#1F2228", PanelDark = "#111317", Border = "#2E323A",
                Text = "#E8EAED", MutedText = "#9AA0A9", Accent = "#1BD96A", AccentText = "#0B1F12",
                Button = "#2A2E36", ButtonHover = "#343943", ButtonText = "#E8EAED", Input = "#111317",
                Selected = "#1E3A2A", Danger = "#FF6B6B", Success = "#1BD96A", Warning = "#F2C14E"
            }
        },
        new()
        {
            Id = "retro", Name = "theme_retro", BuiltIn = true, CornerRadius = 0, FontFamily = "Consolas", FontSize = 13,
            Colors = new ThemeColors
            {
                Background = "#140E06", Panel = "#1E1509", PanelDark = "#0D0904", Border = "#6B4A12",
                Text = "#FFB000", MutedText = "#B07A12", Accent = "#FF7A00", AccentText = "#140E06",
                Button = "#2C1F0C", ButtonHover = "#3D2A10", ButtonText = "#FFB000", Input = "#0D0904",
                Selected = "#3D2A10", Danger = "#FF5A36", Success = "#9CD44A", Warning = "#FFD45A"
            }
        },
        new()
        {
            Id = "win95", Name = "theme_win95", Base = "light", Style = "win95", BuiltIn = true, CornerRadius = 0,
            FontFamily = "Microsoft Sans Serif,Tahoma,Arial", FontSize = 12,
            Colors = new ThemeColors
            {
                Background = "#008080", Panel = "#C0C0C0", PanelDark = "#FFFFFF", Border = "#808080",
                Text = "#000000", MutedText = "#404040", Accent = "#000080", AccentText = "#FFFFFF",
                Button = "#C0C0C0", ButtonHover = "#C8C8C8", ButtonText = "#000000", Input = "#FFFFFF",
                Selected = "#000080", Danger = "#AA0000", Success = "#007000", Warning = "#806000"
            }
        },
        new()
        {
            Id = "minecraft", Name = "theme_minecraft", Style = "minecraft", Texture = "dirt", BuiltIn = true, CornerRadius = 0,
            Colors = new ThemeColors
            {
                Background = "#3B2A1D", Panel = "#4A4A4A", PanelDark = "#1E1E1E", Border = "#000000",
                Text = "#FFFFFF", MutedText = "#BDBDBD", Accent = "#5BA33B", AccentText = "#FFFFFF",
                Button = "#6F6F6F", ButtonHover = "#7F8FB8", ButtonText = "#FFFFFF", Input = "#000000",
                Selected = "#3E6B2A", Danger = "#FF5555", Success = "#55FF55", Warning = "#FFFF55"
            }
        }
    ];
}
