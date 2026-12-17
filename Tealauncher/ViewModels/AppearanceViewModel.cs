using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Appearance;
using Tealauncher.Controls;
using Tealauncher.Core;
using Tealauncher.Services;
using Tealauncher.Views;

namespace Tealauncher.ViewModels;

public sealed record LayoutOption(LayoutDefinition Definition)
{
    public string Name => LayoutManager.DisplayName(Definition);
    public string Description => Definition.BuiltIn ? Loc.T(Definition.DescriptionKey) : Loc.T("layout_custom_desc");
}

public sealed record ThemeOption(ThemeDefinition Definition)
{
    public string Name => ThemeManager.DisplayName(Definition);
    public IBrush BackgroundSwatch => new SolidColorBrush(ThemeManager.ParseColor(Definition.Colors.Background, Colors.Black));
    public IBrush PanelSwatch => new SolidColorBrush(ThemeManager.ParseColor(Definition.Colors.Panel, Colors.Gray));
    public IBrush AccentSwatch => new SolidColorBrush(ThemeManager.ParseColor(Definition.Colors.Accent, Colors.Teal));
    public IBrush TextSwatch => new SolidColorBrush(ThemeManager.ParseColor(Definition.Colors.Text, Colors.White));
}

public sealed record IconStyleOption(string Id)
{
    public string Name => Loc.T("iconstyle_" + Id);
}

public partial class AppearanceViewModel : ViewModelBase
{
    bool _loading;

    public AppearanceViewModel(MainWindowViewModel main)
    {
        Main = main;
        IconStyleOptions = IconStyles.All.Select(i => new IconStyleOption(i)).ToList();
        Reload();
    }

    public MainWindowViewModel Main { get; }
    public ObservableCollection<LayoutOption> Layouts { get; } = [];
    public ObservableCollection<ThemeOption> Themes { get; } = [];
    public IReadOnlyList<IconStyleOption> IconStyleOptions { get; }

    [ObservableProperty] private LayoutOption? _selectedLayout;
    [ObservableProperty] private ThemeOption? _selectedTheme;
    [ObservableProperty] private IconStyleOption? _selectedIconStyle;

    public void Reload()
    {
        _loading = true;
        Layouts.Clear();
        foreach (var l in LayoutManager.All()) Layouts.Add(new LayoutOption(l));
        Themes.Clear();
        foreach (var t in ThemeManager.All()) Themes.Add(new ThemeOption(t));
        SelectedLayout = Layouts.FirstOrDefault(l => l.Definition.Id == LayoutManager.Current.Id) ?? Layouts.FirstOrDefault();
        SelectedTheme = Themes.FirstOrDefault(t => t.Definition.Id == ThemeManager.Current.Id) ?? Themes.FirstOrDefault();
        SelectedIconStyle = IconStyleOptions.FirstOrDefault(i => i.Id == IconStyles.Current) ?? IconStyleOptions[0];
        _loading = false;
    }

    partial void OnSelectedLayoutChanged(LayoutOption? value)
    {
        if (_loading || value == null) return;
        LayoutManager.Apply(value.Definition);
        LauncherSettings.Current.LayoutId = value.Definition.Id;
        LauncherSettings.Save();
    }

    partial void OnSelectedThemeChanged(ThemeOption? value)
    {
        if (_loading || value == null) return;
        ThemeManager.Apply(value.Definition);
        LauncherSettings.Current.ThemeId = value.Definition.Id;
        LauncherSettings.Save();
    }

    partial void OnSelectedIconStyleChanged(IconStyleOption? value)
    {
        if (_loading || value == null) return;
        IconStyles.Current = value.Id;
        LauncherSettings.Current.IconStyle = value.Id;
        LauncherSettings.Save();
    }

    [RelayCommand]
    private async Task OpenLayoutEditor()
    {
        var owner = App.ActiveWindow;
        if (owner == null) return;
        var vm = new LayoutEditorViewModel(Main, LayoutManager.Current);
        await new LayoutEditorWindow { DataContext = vm }.ShowDialog(owner);
        if (vm.SavedId != null)
        {
            LauncherSettings.Current.LayoutId = vm.SavedId;
            LauncherSettings.Save();
        }
        LayoutManager.Apply(LayoutManager.Find(LauncherSettings.Current.LayoutId));
        Reload();
    }

    [RelayCommand]
    private async Task OpenThemeEditor()
    {
        var owner = App.ActiveWindow;
        if (owner == null) return;
        var vm = new ThemeEditorViewModel(Main, ThemeManager.Current);
        await new ThemeEditorWindow { DataContext = vm }.ShowDialog(owner);
        if (vm.SavedId != null)
        {
            LauncherSettings.Current.ThemeId = vm.SavedId;
            LauncherSettings.Save();
        }
        ThemeManager.Apply(ThemeManager.Find(LauncherSettings.Current.ThemeId));
        Reload();
    }

    [RelayCommand]
    private async Task DeleteLayout()
    {
        if (SelectedLayout is not { Definition.BuiltIn: false } layout) return;
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("appearance_deleteLayout", layout.Name))) return;
        LayoutManager.DeleteCustom(layout.Definition);
        LauncherSettings.Current.LayoutId = "prism";
        LauncherSettings.Save();
        LayoutManager.Apply(LayoutManager.Find("prism"));
        Reload();
    }

    [RelayCommand]
    private async Task DeleteTheme()
    {
        if (SelectedTheme is not { Definition.BuiltIn: false } theme) return;
        if (!await Dialogs.Confirm(Loc.T("dialog_deleteTitle"), Loc.T("appearance_deleteTheme", theme.Name))) return;
        ThemeManager.DeleteCustom(theme.Definition);
        LauncherSettings.Current.ThemeId = "dark";
        LauncherSettings.Save();
        ThemeManager.Apply(ThemeManager.Find("dark"));
        Reload();
    }
}
