using Tealauncher.Core.Loaders;

namespace Tealauncher.Core.Instances;

public sealed class InstanceConfig
{
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public string MinecraftVersion { get; set; } = "";
    public LoaderType Loader { get; set; } = LoaderType.Vanilla;
    public string? LoaderVersion { get; set; }
    public string? ProfileId { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? LastPlayed { get; set; }
    public long TotalPlaySeconds { get; set; }
    public long LastSessionSeconds { get; set; }
    public string Notes { get; set; } = "";
    public string? JavaPath { get; set; }
    public int? MinMemory { get; set; }
    public int? MaxMemory { get; set; }
    public string? JvmArgs { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }
    public string Icon { get; set; } = "dirt";
    public string? ImportedFrom { get; set; }
    public string? SyncedFrom { get; set; }
    public string? SharedBy { get; set; }
    public string? SharedName { get; set; }
    public bool TealModEnabled { get; set; } = true;
}

public sealed class Instance
{
    public Instance(string dir, InstanceConfig config)
    {
        Dir = dir;
        Config = config;
    }

    public string Dir { get; private set; }
    public InstanceConfig Config { get; }
    public string FolderName => Path.GetFileName(Dir);
    public string GameDir => Path.Combine(Dir, "minecraft");
    public string NativesDir => Path.Combine(Dir, "natives");
    public string ConfigPath => Path.Combine(Dir, "instance.json");
    public string IconPath => Path.Combine(Dir, "icon.png");

    public void Save() => JsonUtil.Save(ConfigPath, Config);

    public string Subfolder(string name)
    {
        var path = Path.Combine(GameDir, name);
        Directory.CreateDirectory(path);
        return path;
    }
}
