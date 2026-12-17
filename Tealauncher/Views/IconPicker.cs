using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Tealauncher.Controls;

namespace Tealauncher.Views;

public static class IconPicker
{
    public static async Task<(string Kind, string? ImageFile)?> ShowAsync(Window owner, string current)
    {
        (string, string?)? result = null;
        var window = new Window
        {
            Title = Loc.T("icon_title"),
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var grid = new WrapPanel { MaxWidth = 420 };
        foreach (var kind in BlockIcon.Kinds)
        {
            var button = new Button
            {
                Width = 84,
                Height = 84,
                Margin = new Thickness(4),
                Padding = new Thickness(10),
                Content = new BlockIcon { Kind = kind },
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch
            };
            ToolTip.SetTip(button, Loc.T("icon_" + kind));
            if (kind == current) button.Classes.Add("accent");
            button.Click += (_, _) =>
            {
                result = (kind, null);
                window.Close();
            };
            grid.Children.Add(button);
        }
        var custom = new Button { Content = Loc.T("icon_custom"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        custom.Click += async (_, _) =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = false,
                FileTypeFilter = [FilePickerFileTypes.ImageAll]
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                result = ("custom", path);
                window.Close();
            }
        };
        window.Content = new StackPanel { Margin = new Thickness(14), Spacing = 10, Children = { grid, custom } };
        await window.ShowDialog(owner);
        return result;
    }
}
