using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tealauncher.Appearance;
using Tealauncher.Controls;

namespace Tealauncher.Views.Blocks;

public static class BlockButtons
{
    public static IEnumerable<string> Labels(LayoutBlock block) =>
        BlockFactory.ButtonIds(block).Select(id => Loc.T(ActionRegistry.All[id].LabelKey).TrimEnd('.'));

    public static async Task<List<string>?> ConfigureAsync(Window owner, LayoutBlock block)
    {
        List<string>? result = null;
        var current = BlockFactory.ButtonIds(block).ToList();
        var order = current.Concat(BlockTypes.AvailableButtons(block.Type).Where(b => !current.Contains(b))).ToList();
        var window = new Window
        {
            Title = Loc.T("editor_buttonsTitle"),
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var list = new StackPanel { Spacing = 2 };
        void Render()
        {
            list.Children.Clear();
            for (var i = 0; i < order.Count; i++)
            {
                var id = order[i];
                var index = i;
                var check = new CheckBox
                {
                    IsChecked = current.Contains(id),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children = { new AppIcon { Kind = ActionRegistry.All[id].Icon }, new TextBlock { Text = Loc.T(ActionRegistry.All[id].LabelKey) } }
                    },
                    MinWidth = 220
                };
                check.IsCheckedChanged += (_, _) =>
                {
                    if (check.IsChecked == true) { if (!current.Contains(id)) current.Add(id); }
                    else current.Remove(id);
                };
                var up = new Button { Content = "▲", Padding = new Thickness(8, 2), IsEnabled = index > 0 };
                up.Click += (_, _) =>
                {
                    (order[index - 1], order[index]) = (order[index], order[index - 1]);
                    Render();
                };
                var down = new Button { Content = "▼", Padding = new Thickness(8, 2), IsEnabled = index < order.Count - 1 };
                down.Click += (_, _) =>
                {
                    (order[index + 1], order[index]) = (order[index], order[index + 1]);
                    Render();
                };
                list.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { check, up, down } });
            }
        }
        Render();
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        ok.Classes.Add("accent");
        ok.Click += (_, _) =>
        {
            result = order.Where(current.Contains).ToList();
            window.Close();
        };
        var cancel = new Button { Content = Loc.T("common_cancel"), MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
        cancel.Click += (_, _) => window.Close();
        window.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = Loc.T("editor_buttonsHint"), TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 340 },
                list,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } }
            }
        };
        await window.ShowDialog(owner);
        return result;
    }
}
