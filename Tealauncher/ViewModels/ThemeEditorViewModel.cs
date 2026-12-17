using System.Reflection;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Appearance;
using Tealauncher.Core;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class ColorRowViewModel : ViewModelBase
{
    readonly ThemeEditorViewModel _editor;
    bool _syncing;

    public ColorRowViewModel(ThemeEditorViewModel editor, PropertyInfo property, string value)
    {
        _editor = editor;
        Property = property;
        _color = ThemeManager.ParseColor(value, Colors.Magenta);
        _hex = value;
    }

    public PropertyInfo Property { get; }
    public string Label => Loc.T("color_" + Property.Name);

    [ObservableProperty] private Color _color;
    [ObservableProperty] private string _hex;

    partial void OnColorChanged(Color value)
    {
        if (_syncing) return;
        _syncing = true;
        Hex = value.A == 255 ? $"#{value.R:X2}{value.G:X2}{value.B:X2}" : $"#{value.A:X2}{value.R:X2}{value.G:X2}{value.B:X2}";
        _syncing = false;
        _editor.OnColorEdited(this);
    }

    partial void OnHexChanged(string value)
    {
        if (_syncing || !Color.TryParse(value?.Trim(), out var c)) return;
        _syncing = true;
        Color = c;
        _syncing = false;
        _editor.OnColorEdited(this);
    }
}

public sealed record OptionItem(string Id, string Name);

public partial class ThemeEditorViewModel : ViewModelBase
{
    ThemeDefinition _draft = new();
    bool _loading;

    public ThemeEditorViewModel(MainWindowViewModel main, ThemeDefinition source)
    {
        Main = main;
        Bases = ThemeManager.All().Select(t => new ThemeOption(t)).ToList();
        StyleOptions = ["flat", "win95", "minecraft"];
        StyleItems = StyleOptions.Select(s => new OptionItem(s, Loc.T("themestyle_" + s))).ToList();
        TextureItems = new[] { new OptionItem("", Loc.T("texture_none")) }.Concat(Textures.Kinds.Select(k => new OptionItem(k, Loc.T("icon_" + k)))).ToList();
        Fonts = new[] { "Inter", "Consolas", "Segoe UI", "Arial", "Tahoma", "Microsoft Sans Serif", "Comic Sans MS", "Courier New", "Georgia" }
            .Concat(FontManager.Current.SystemFonts.Select(f => f.Name)).Distinct().OrderBy(f => f).ToList();
        Load(source);
        _selectedBase = Bases.FirstOrDefault(b => b.Definition.Id == source.Id);
    }

    public MainWindowViewModel Main { get; }
    public IReadOnlyList<ThemeOption> Bases { get; }
    public IReadOnlyList<string> StyleOptions { get; }
    public IReadOnlyList<OptionItem> StyleItems { get; }
    public IReadOnlyList<OptionItem> TextureItems { get; }
    public IReadOnlyList<string> Fonts { get; }
    public List<ColorRowViewModel> ColorRows { get; private set; } = [];
    public string? SavedId { get; private set; }
    public string HelpText => Loc.T("editor_themeHelp", ThemeManager.ThemesDir);

    [ObservableProperty] private ThemeOption? _selectedBase;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private bool _isDark = true;
    [ObservableProperty] private OptionItem? _selectedStyle;
    [ObservableProperty] private OptionItem? _selectedTexture;
    [ObservableProperty] private string _backgroundImage = "";
    [ObservableProperty] private double _backgroundOpacity = 0.55;
    [ObservableProperty] private double _cornerRadius = 4;
    [ObservableProperty] private string _fontFamily = "Inter";
    [ObservableProperty] private double _fontSize = 13;
    [ObservableProperty] private string _message = "";

    partial void OnSelectedBaseChanged(ThemeOption? value)
    {
        if (value != null && !_loading) Load(value.Definition);
    }

    public bool IsLight
    {
        get => !IsDark;
        set { if (value) IsDark = false; }
    }

    partial void OnIsDarkChanged(bool value)
    {
        OnPropertyChanged(nameof(IsLight));
        Push();
    }
    partial void OnSelectedStyleChanged(OptionItem? value) => Push();
    partial void OnSelectedTextureChanged(OptionItem? value) => Push();
    partial void OnBackgroundImageChanged(string value) => Push();
    partial void OnBackgroundOpacityChanged(double value) => Push();
    partial void OnCornerRadiusChanged(double value) => Push();
    partial void OnFontFamilyChanged(string value) => Push();
    partial void OnFontSizeChanged(double value) => Push();

    void Load(ThemeDefinition source)
    {
        _loading = true;
        _draft = source.Clone();
        Name = source.BuiltIn ? Loc.T("theme_myPrefix") + " " + ThemeManager.DisplayName(source) : source.Name;
        IsDark = source.Base != "light";
        SelectedStyle = StyleItems.FirstOrDefault(s => s.Id == source.Style) ?? StyleItems[0];
        SelectedTexture = TextureItems.FirstOrDefault(t => t.Id == (source.Texture ?? "")) ?? TextureItems[0];
        BackgroundImage = source.BackgroundImage ?? "";
        BackgroundOpacity = source.BackgroundImageOpacity;
        CornerRadius = source.CornerRadius;
        FontFamily = source.FontFamily;
        FontSize = source.FontSize;
        ColorRows = typeof(ThemeColors).GetProperties()
            .Where(p => p.PropertyType == typeof(string))
            .Select(p => new ColorRowViewModel(this, p, (string)p.GetValue(_draft.Colors)!))
            .ToList();
        OnPropertyChanged(nameof(ColorRows));
        _loading = false;
        Push();
    }

    public void OnColorEdited(ColorRowViewModel row)
    {
        if (_loading) return;
        row.Property.SetValue(_draft.Colors, row.Hex);
        Push();
    }

    ThemeDefinition Build()
    {
        _draft.Name = Name.Trim();
        _draft.Base = IsDark ? "dark" : "light";
        _draft.Style = SelectedStyle?.Id ?? "flat";
        _draft.Texture = string.IsNullOrEmpty(SelectedTexture?.Id) ? null : SelectedTexture.Id;
        _draft.BackgroundImage = string.IsNullOrWhiteSpace(BackgroundImage) ? null : BackgroundImage.Trim();
        _draft.BackgroundImageOpacity = BackgroundOpacity;
        _draft.CornerRadius = CornerRadius;
        _draft.FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? "Inter" : FontFamily;
        _draft.FontSize = FontSize;
        _draft.BuiltIn = false;
        return _draft;
    }

    void Push()
    {
        if (_loading) return;
        ThemeManager.Apply(Build());
    }

    [RelayCommand]
    private async Task BrowseImage()
    {
        var owner = App.ActiveWindow;
        if (owner == null) return;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            var dir = Path.Combine(ThemeManager.ThemesDir, "images");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, Path.GetFileName(path));
            File.Copy(path, target, true);
            BackgroundImage = target;
        }
    }

    [RelayCommand] private void ClearImage() => BackgroundImage = "";

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            Message = Loc.T("editor_nameRequired");
            return;
        }
        var theme = Build();
        SavedId = ThemeManager.SaveCustom(theme.Clone());
        ThemeManager.Apply(ThemeManager.Find(SavedId));
        Message = Loc.T("editor_saved", theme.Name);
    }

    [RelayCommand]
    private async Task Export()
    {
        var owner = App.ActiveWindow;
        if (owner == null) return;
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = (string.IsNullOrWhiteSpace(Name) ? "theme" : Name.Trim()) + ".json",
            DefaultExtension = "json",
            FileTypeChoices = [new FilePickerFileType("Tealauncher theme") { Patterns = ["*.json"] }]
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        var theme = Build().Clone();
        theme.Id = "";
        JsonUtil.Save(path, theme);
        Message = Loc.T("editor_exported", path);
    }

    [RelayCommand]
    private async Task Import()
    {
        var owner = App.ActiveWindow;
        if (owner == null) return;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Tealauncher theme") { Patterns = ["*.json"] }]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        var theme = JsonUtil.Load<ThemeDefinition>(path);
        if (theme == null)
        {
            await Dialogs.Error(Loc.T("common_error"), Loc.T("editor_importError"));
            return;
        }
        theme.BuiltIn = false;
        Load(theme);
        Message = Loc.T("editor_imported", theme.Name);
    }
}
