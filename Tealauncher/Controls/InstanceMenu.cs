using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Tealauncher.ViewModels;

namespace Tealauncher.Controls;

public static class InstanceMenu
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Enabled", typeof(InstanceMenu));

    static InstanceMenu()
    {
        EnabledProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (e.NewValue is not true) return;
            control.ContextMenu = Create();
            control.DoubleTapped += OnDoubleTapped;
        });
    }

    public static bool GetEnabled(Control control) => control.GetValue(EnabledProperty);
    public static void SetEnabled(Control control, bool value) => control.SetValue(EnabledProperty, value);

    static void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: InstanceViewModel vm }) vm.LaunchCommand.Execute(null);
    }

    static ContextMenu Create()
    {
        var menu = new ContextMenu();
        MenuItem Item(string key, string command, string? enabled = null)
        {
            var item = new MenuItem();
            item.Bind(MenuItem.HeaderProperty, new Binding(nameof(LocItem.Value)) { Source = new LocItem(key) });
            item.Bind(MenuItem.CommandProperty, new Binding(command));
            if (enabled != null) item.Bind(InputElement.IsEnabledProperty, new Binding(enabled));
            return item;
        }
        menu.Items.Add(Item("action_launch", nameof(InstanceViewModel.LaunchCommand), nameof(InstanceViewModel.CanLaunch)));
        menu.Items.Add(Item("action_stop", nameof(InstanceViewModel.StopCommand), nameof(InstanceViewModel.IsBusy)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("action_edit", nameof(InstanceViewModel.EditCommand)));
        menu.Items.Add(Item("action_console", nameof(InstanceViewModel.OpenConsoleCommand)));
        menu.Items.Add(Item("action_server", nameof(InstanceViewModel.CreateServerCommand)));
        menu.Items.Add(Item("action_icon", nameof(InstanceViewModel.ChangeIconCommand)));
        menu.Items.Add(Item("action_rename", nameof(InstanceViewModel.RenameCommand)));
        menu.Items.Add(Item("action_group", nameof(InstanceViewModel.ChangeGroupCommand)));
        menu.Items.Add(Item("action_folder", nameof(InstanceViewModel.OpenFolderCommand)));
        menu.Items.Add(Item("action_export", nameof(InstanceViewModel.ExportCommand)));
        menu.Items.Add(Item("action_copy", nameof(InstanceViewModel.CopyCommand)));
        menu.Items.Add(Item("action_shortcut", nameof(InstanceViewModel.ShortcutCommand)));
        menu.Items.Add(Item("action_archive", nameof(InstanceViewModel.ArchiveCommand)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("action_delete", nameof(InstanceViewModel.DeleteCommand)));
        var single = menu.Items.Cast<Control>().ToList();
        menu.Opening += (_, _) =>
        {
            InstancePanel.TrackMenu(menu);
            var vm = menu.PlacementTarget?.DataContext as InstanceViewModel ?? (menu.Parent as Control)?.DataContext as InstanceViewModel;
            var many = vm != null && vm.IsSelected && vm.Main.SelectedCount > 1;
            menu.Items.Clear();
            foreach (var c in many ? InstancePanel.SelectionItems(vm!.Main) : single) menu.Items.Add(c);
        };
        return menu;
    }
}
