using System.Windows.Input;
using Tealauncher.ViewModels;

namespace Tealauncher.Appearance;

public sealed record LauncherAction(string Id, string LabelKey, string Icon, Func<MainWindowViewModel, ICommand> Command, string? EnabledPath = null, string? VisiblePath = null);

public static class ActionRegistry
{
    public static readonly IReadOnlyDictionary<string, LauncherAction> All = new[]
    {
        new LauncherAction("add", "main_addInstance", "Plus", m => m.AddInstanceCommand),
        new LauncherAction("folders", "main_folders", "Folder", m => m.OpenInstancesFolderCommand),
        new LauncherAction("settings", "main_settings", "Settings", m => m.OpenSettingsCommand),
        new LauncherAction("help", "main_help", "Help", m => m.AboutCommand),
        new LauncherAction("notifications", "main_notifications", "Bell", m => m.OpenNotificationsCommand),
        new LauncherAction("admin", "main_admin", "Settings", m => m.OpenAdminCommand, null, "Social.IsAdmin"),
        new LauncherAction("accounts", "main_accounts", "Account", m => m.OpenAccountsCommand),
        new LauncherAction("appearance", "main_appearance", "Palette", m => m.OpenAppearanceCommand),
        new LauncherAction("reload", "main_reload", "Refresh", m => m.ReloadInstancesCommand),
        new LauncherAction("friends", "main_friends", "Friends", m => m.OpenFriendsCommand),
        new LauncherAction("skins", "main_skins", "Skin", m => m.OpenSkinsCommand),
        new LauncherAction("servers", "main_serversBeta", "Server", m => m.OpenServersCommand),
        new LauncherAction("server", "action_server", "Server", m => m.ServerSelectedCommand, "HasSelection"),
        new LauncherAction("importPrism", "prism_action", "Download", m => m.OpenLauncherImportCommand),
        new LauncherAction("launch", "action_launch", "Play", m => m.LaunchSelectedCommand, "Selected.CanLaunch"),
        new LauncherAction("stop", "action_stop", "Stop", m => m.StopSelectedCommand, "Selected.IsBusy"),
        new LauncherAction("edit", "action_edit", "Edit", m => m.EditSelectedCommand, "HasSelection"),
        new LauncherAction("console", "action_console", "Log", m => m.ConsoleSelectedCommand, "HasSelection"),
        new LauncherAction("icon", "action_icon", "Image", m => m.IconSelectedCommand, "HasSelection"),
        new LauncherAction("rename", "action_rename", "Edit", m => m.RenameSelectedCommand, "HasSelection"),
        new LauncherAction("group", "action_group", "Tag", m => m.GroupSelectedCommand, "HasSelection"),
        new LauncherAction("folder", "action_folder", "Folder", m => m.FolderSelectedCommand, "HasSelection"),
        new LauncherAction("export", "action_export", "Export", m => m.ExportSelectedCommand, "HasSelection"),
        new LauncherAction("copy", "action_copy", "Copy", m => m.CopySelectedCommand, "HasSelection"),
        new LauncherAction("shortcut", "action_shortcut", "Shortcut", m => m.ShortcutSelectedCommand, "HasSelection"),
        new LauncherAction("archive", "action_archive", "Archive", m => m.ArchiveSelectedCommand, "HasSelection"),
        new LauncherAction("delete", "action_delete", "Delete", m => m.DeleteSelectedCommand, "HasSelection")
    }.ToDictionary(a => a.Id);
}
