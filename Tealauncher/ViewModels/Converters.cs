using Avalonia.Data.Converters;

namespace Tealauncher.ViewModels;

public static class Converters
{
    public static readonly IValueConverter IsNone = new FuncValueConverter<string?, bool>(s => s == "none");
    public static readonly IValueConverter IsCustom = new FuncValueConverter<string?, bool>(s => s == "custom");
}
