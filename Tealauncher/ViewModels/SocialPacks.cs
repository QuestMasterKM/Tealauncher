using Tealauncher.Core;
using Tealauncher.Core.Instances;
using Tealauncher.Core.Sync;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class SocialViewModel
{
    const string PackMark = "pack:";
    const int ShownFiles = 15;

    readonly SemaphoreSlim _packLock = new(1, 1);

    public InstanceViewModel? FindPack(string id) => _main.Instances.FirstOrDefault(i => i.Config.SyncedFrom == PackMark + id);

    readonly Dictionary<string, PackInstall> _installs = [];

    public PackInstall? InstallOf(string id) => _installs.GetValueOrDefault(id);

    static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static bool IsFrom(InstanceViewModel instance, string friend, string? name) =>
        instance.Config is var c && (c.SharedBy != null ? Same(c.SharedBy, friend) && (name == null || c.SharedName == name) : Same(c.SyncedFrom, friend));

    static bool HasMostFiles(Instance instance, ShareManifest manifest)
    {
        var mods = manifest.Files.Where(f => f.Kind == "mods").ToList();
        return mods.Count(f => SafePaths.IsPlainFileName(f.FileName) && File.Exists(Path.Combine(instance.GameDir, "mods", f.FileName))) * 2 >= mods.Count;
    }

    InstanceViewModel? FindShared(string author, ShareManifest manifest) =>
        _main.Instances.Where(i => i.Config.MinecraftVersion == manifest.Mc && i.Config.Loader == manifest.Loader).Where(i => i.Config is var c && (
                c.SharedBy != null ? Same(c.SharedBy, author) && c.SharedName == manifest.Name
                : Same(c.SyncedFrom, author) ? c.Name.StartsWith(manifest.Name, StringComparison.Ordinal)
                : c.SyncedFrom?.StartsWith(PackMark, StringComparison.Ordinal) == true && c.Name == manifest.Name && HasMostFiles(i.Instance, manifest)))
            .OrderByDescending(i => i.Config.LastPlayed).FirstOrDefault();

    static void Adopt(Instance instance, string author, ShareManifest manifest)
    {
        var config = instance.Config;
        config.SharedBy = author;
        config.SharedName = manifest.Name;
        if (config.LoaderVersion != manifest.LoaderVersion)
        {
            config.LoaderVersion = manifest.LoaderVersion;
            config.ProfileId = null;
        }
        instance.Save();
    }

    static string FileList(IReadOnlyCollection<string> files) =>
        string.Join("\n", files.Take(ShownFiles)) + (files.Count > ShownFiles ? "\n… +" + (files.Count - ShownFiles) : "");

    static Task<bool> ConfirmScripts(string author, IReadOnlyList<string> scripts) =>
        Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => Dialogs.Confirm(Loc.T("sync_scriptsTitle"), Loc.T("sync_scriptsText", author, FileList(scripts))));

    public async Task InstallPackAsync(SharedPackViewModel pack)
    {
        if (FindPack(pack.Id) is { } ready)
        {
            _main.Select(ready);
            _main.ShowPacksCommand.Execute(null);
            return;
        }
        if (Token is not { } token || _installs.ContainsKey(pack.Id)) return;
        var path = "/api/packs/" + pack.Id;
        Instance? instance = null;
        InstanceViewModel? busy = null;
        PackInstall? install = null;
        var locked = false;
        MainWindowViewModel.UiProgressSink? sink = null;
        try
        {
            if (await ShareSync.FetchAsync(token, path, CancellationToken.None) is not { } share)
            {
                await Dialogs.Error(Loc.T("modpack_errorTitle"), Loc.T("social_err_not_found"));
                return;
            }
            var manifest = share.Manifest;
            var question = Loc.T("share_confirm", pack.Name, pack.InfoText.Split('\n')[0], pack.Author);
            if (manifest.Unknown.Count > 0) question += "\n\n" + Loc.T("share_missing", FileList(manifest.Unknown));
            var existing = FindShared(pack.Author, manifest);
            var separate = false;
            if (existing == null)
            {
                if (!await Dialogs.Confirm(Loc.T("share_confirmTitle"), question)) return;
            }
            else
            {
                var choice = await Dialogs.Choice(Loc.T("share_confirmTitle"), Loc.T("share_exists", pack.Author, existing.Name), Loc.T("share_update"), Loc.T("share_separate"), Loc.T("common_cancel"));
                if (choice is not (0 or 1)) return;
                if (choice == 1)
                {
                    separate = true;
                    existing = null;
                }
                else if (existing.IsBusy)
                {
                    await Dialogs.Info(Loc.T("share_confirmTitle"), Loc.T("error_instanceRunning"));
                    return;
                }
            }
            if (_installs.ContainsKey(pack.Id)) return;
            install = new PackInstall();
            _installs[pack.Id] = install;
            install.Show(Loc.T("share_waiting"), -1);
            pack.Install = install;
            var ct = install.Token;
            await _packLock.WaitAsync(ct);
            locked = true;
            if (!separate) existing ??= FindShared(pack.Author, manifest);
            if (existing?.IsBusy == true) throw new InvalidOperationException(Loc.T("error_instanceRunning"));
            if (existing == null)
                instance = InstanceStore.Create(new InstanceConfig
                {
                    Name = manifest.Name,
                    Group = MainWindowViewModel.FriendsFolder,
                    MinecraftVersion = manifest.Mc,
                    Loader = manifest.Loader,
                    LoaderVersion = manifest.LoaderVersion
                });
            var target = existing?.Instance ?? instance!;
            sink = new MainWindowViewModel.UiProgressSink(_main, existing ?? new InstanceViewModel(_main, target), install);
            busy = existing;
            if (busy != null) busy.IsPreparing = true;
            _main.IsBusy = true;
            await Task.Run(() => ShareSync.ApplyAsync(token, path, manifest, share.HasConfig, target, sink, ct, scripts => ConfirmScripts(pack.Author, scripts)));
            if (pack.PicturePath is { } picture && await Core.Social.SocialApi.FileAsync(picture, token) is { } icon) await File.WriteAllBytesAsync(target.IconPath, icon);
            if (pack.Kind != "custom" || File.Exists(target.IconPath)) target.Config.Icon = pack.Kind;
            target.Config.SyncedFrom = PackMark + pack.Id;
            Adopt(target, pack.Author, manifest);
            existing?.Refresh();
            var added = existing ?? _main.AddInstance(target);
            instance = null;
            busy = added;
            busy.IsPreparing = true;
            string? unready = null;
            try
            {
                await Task.Run(() => Core.Launch.GameLauncher.PrepareAsync(target, sink, ct), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                unready = e.Message;
                added.AppendLauncherLine(e.Message, true);
            }
            Finish();
            NotificationCenter.Instance.Push("modpack", "share:" + pack.Id, Loc.T("notif_modpackTitle"), pack.Name, "instance:" + added.Instance.FolderName);
            var skipped = manifest.Files.Count - ShareSync.Kinds.Sum(kind => Directory.GetFiles(target.Subfolder(kind)).Length);
            var notes = new List<string>();
            if (skipped > 0) notes.Add(Loc.T("share_skipped", skipped));
            if (unready != null) notes.Add(Loc.T("share_gameLater", unready));
            if (notes.Count > 0) await Dialogs.Info(Loc.T("notif_modpackTitle"), string.Join("\n\n", notes));
        }
        catch (OperationCanceledException) when (install?.Token.IsCancellationRequested == true)
        {
            if (instance != null) InstanceStore.Delete(instance);
        }
        catch (Exception e)
        {
            if (instance != null) InstanceStore.Delete(instance);
            await Dialogs.Error(Loc.T("modpack_errorTitle"), e.Message);
        }
        finally
        {
            Finish();
        }

        void Finish()
        {
            if (busy != null) busy.IsPreparing = false;
            if (sink != null)
            {
                _main.IsBusy = false;
                sink.Done();
            }
            if (locked) _packLock.Release();
            if (install != null && _installs.Remove(pack.Id)) install.Finish();
            busy = null;
            sink = null;
            locked = false;
        }
    }
}
