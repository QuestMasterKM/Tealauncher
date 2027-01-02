using System.IO.Compression;
using Tealauncher.Core.Content;
using Tealauncher.Core.Instances;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class MainWindowViewModel
{
    bool _dropping;

    static string? DropFolder(string path)
    {
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".jar") return "mods";
            if (ext != ".zip" || !File.Exists(path)) return null;
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry("pack.mcmeta") != null) return "resourcepacks";
            if (zip.Entries.Any(e => e.FullName.StartsWith("shaders/", StringComparison.OrdinalIgnoreCase))) return "shaderpacks";
            return zip.Entries.Any(e => e.Name == "level.dat") ? "saves" : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static ModpackInfo? ReadPack(string path)
    {
        try
        {
            return Path.GetExtension(path).ToLowerInvariant() is ".mrpack" or ".zip" ? ModpackInstaller.ReadInfo(path) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task DropFilesAsync(IReadOnlyList<string> paths)
    {
        if (_dropping || paths.Count == 0) return;
        _dropping = true;
        try
        {
            var packs = await Task.Run(() => paths.Select(p => (Path: p, Info: ReadPack(p))).Where(p => p.Info != null).ToList());
            foreach (var (path, info) in packs)
            {
                if (!await Dialogs.Confirm(Loc.T("share_confirmTitle"), Loc.T("drop_pack", info!.Name, info.MinecraftVersion))) continue;
                if (IsBusy)
                {
                    await Dialogs.Info(Loc.T("share_confirmTitle"), Loc.T("drop_busy"));
                    return;
                }
                await CreateFromModpackAsync(new NewInstanceResult(new InstanceConfig { Name = info.Name, MinecraftVersion = info.MinecraftVersion }, path));
            }
            var files = await Task.Run(() => paths.Where(p => packs.All(x => x.Path != p)).Select(p => (Path: p, Folder: DropFolder(p))).ToList());
            var known = files.Where(f => f.Folder != null).ToList();
            if (known.Count == 0)
            {
                if (files.Count > 0) await Dialogs.Info(Loc.T("drop_title"), Loc.T("drop_unknown"));
                return;
            }
            if (Selected is not { } target)
            {
                await Dialogs.Info(Loc.T("drop_title"), Loc.T("drop_noInstance"));
                return;
            }
            var list = string.Join("\n", known.Take(12).Select(f => $"{Path.GetFileName(f.Path)} ({Loc.T("drop_" + f.Folder)})")) + (known.Count > 12 ? "\n… +" + (known.Count - 12) : "");
            if (!await Dialogs.Confirm(Loc.T("drop_title"), Loc.T("drop_files", target.Name, list))) return;
            await Task.Run(() =>
            {
                foreach (var (path, folder) in known)
                {
                    var dir = target.Instance.Subfolder(folder!);
                    if (folder == "saves") WorldBackups.Unpack(path, dir, FreeName(dir, Path.GetFileNameWithoutExtension(path)));
                    else if (!Path.GetFullPath(path).Equals(Path.GetFullPath(Path.Combine(dir, Path.GetFileName(path))), StringComparison.OrdinalIgnoreCase))
                        File.Copy(path, Path.Combine(dir, Path.GetFileName(path)), true);
                }
            });
            target.Refresh();
            OnPropertyChanged(nameof(SelectedInfo));
            App.OnScreen?.ShowToast(Loc.T("drop_done", target.Name));
        }
        catch (Exception e)
        {
            await Dialogs.Error(Loc.T("common_error"), e.Message);
        }
        finally
        {
            _dropping = false;
        }
    }

    public static string FreeName(string dir, string name)
    {
        var free = name;
        for (var n = 2; Directory.Exists(Path.Combine(dir, free)); n++) free = $"{name} ({n})";
        return free;
    }
}
