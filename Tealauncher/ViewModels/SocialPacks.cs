using Tealauncher.Core.Instances;
using Tealauncher.Core.Sync;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public partial class SocialViewModel
{
    const string PackMark = "pack:";
    const int ShownFiles = 15;

    public InstanceViewModel? FindPack(string id) => _main.Instances.FirstOrDefault(i => i.Config.SyncedFrom == PackMark + id);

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
        if (Token is not { } token) return;
        var path = "/api/packs/" + pack.Id;
        Instance? instance = null;
        MainWindowViewModel.UiProgressSink? sink = null;
        try
        {
            if (await ShareSync.FetchAsync(token, path, CancellationToken.None) is not { } share)
            {
                await Dialogs.Error(Loc.T("modpack_errorTitle"), Loc.T("social_err_not_found"));
                return;
            }
            var manifest = share.Manifest;
            var question = Loc.T("share_confirm", pack.Name, pack.InfoText, pack.Author);
            if (manifest.Unknown.Count > 0) question += "\n\n" + Loc.T("share_missing", FileList(manifest.Unknown));
            if (!await Dialogs.Confirm(Loc.T("share_confirmTitle"), question)) return;
            instance = InstanceStore.Create(new InstanceConfig
            {
                Name = manifest.Name,
                MinecraftVersion = manifest.Mc,
                Loader = manifest.Loader,
                LoaderVersion = manifest.LoaderVersion
            });
            var target = instance;
            sink = (MainWindowViewModel.UiProgressSink)_main.CreateSink(new InstanceViewModel(_main, target));
            _main.IsBusy = true;
            await Task.Run(() => ShareSync.ApplyAsync(token, path, manifest, share.HasConfig, target, sink, CancellationToken.None, scripts => ConfirmScripts(pack.Author, scripts)));
            if (pack.PicturePath is { } picture && await Core.Social.SocialApi.FileAsync(picture, token) is { } icon) await File.WriteAllBytesAsync(target.IconPath, icon);
            if (pack.Kind != "custom" || File.Exists(target.IconPath)) target.Config.Icon = pack.Kind;
            target.Config.SyncedFrom = PackMark + pack.Id;
            target.Save();
            var added = _main.AddInstance(target);
            instance = null;
            NotificationCenter.Instance.Push("modpack", "share:" + pack.Id, Loc.T("notif_modpackTitle"), pack.Name, "instance:" + added.Instance.FolderName);
            var skipped = manifest.Files.Count - ShareSync.Kinds.Sum(kind => Directory.GetFiles(target.Subfolder(kind)).Length);
            if (skipped > 0) await Dialogs.Info(Loc.T("notif_modpackTitle"), Loc.T("share_skipped", skipped));
        }
        catch (Exception e)
        {
            if (instance != null) InstanceStore.Delete(instance);
            await Dialogs.Error(Loc.T("modpack_errorTitle"), e.Message);
        }
        finally
        {
            if (sink != null)
            {
                _main.IsBusy = false;
                sink.Done();
            }
        }
    }
}
