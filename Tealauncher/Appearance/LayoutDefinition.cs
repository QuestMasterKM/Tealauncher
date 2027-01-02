using Tealauncher.Core;

namespace Tealauncher.Appearance;

public sealed class LayoutBlock
{
    public string Type { get; set; } = "";
    public List<string>? Buttons { get; set; }

    public LayoutBlock Clone() => new() { Type = Type, Buttons = Buttons?.ToList() };
}

public sealed class LayoutDefinition
{
    public static readonly IReadOnlyList<string> ZoneKeys = ["top", "left", "center", "right", "bottom"];

    public string Id { get; set; } = "prism";
    public string Name { get; set; } = "";
    public string DescriptionKey { get; set; } = "";
    public string? SuggestedTheme { get; set; }
    public bool BuiltIn { get; set; }
    public double LeftWidth { get; set; } = 220;
    public double RightWidth { get; set; } = 210;
    public Dictionary<string, List<LayoutBlock>> Zones { get; set; } = new();

    public List<LayoutBlock> Zone(string key)
    {
        if (!Zones.TryGetValue(key, out var list)) Zones[key] = list = [];
        return list;
    }

    public LayoutDefinition Clone() => new()
    {
        Id = Id,
        Name = Name,
        DescriptionKey = DescriptionKey,
        SuggestedTheme = SuggestedTheme,
        LeftWidth = LeftWidth,
        RightWidth = RightWidth,
        Zones = Zones.ToDictionary(z => z.Key, z => z.Value.Select(b => b.Clone()).ToList())
    };
}

public static class BlockTypes
{
    public static readonly IReadOnlyList<string> All =
    [
        "menu", "packs", "packPanel", "title", "toolbar", "account", "spacer", "instanceGrid", "instanceCards", "instanceList",
        "details", "actions", "navRail", "hero", "playBar", "playButton", "instanceSelector", "status"
    ];

    public static readonly HashSet<string> Fill = ["menu", "packs", "packPanel", "instanceGrid", "instanceCards", "instanceList", "hero", "spacer"];

    public static readonly HashSet<string> Configurable = ["toolbar", "actions", "navRail"];

    public static IReadOnlyList<string> DefaultButtons(string type) => type switch
    {
        "toolbar" => ["add", "friends", "skins", "servers", "folders", "settings", "help", "notifications", "admin"],
        "navRail" => ["add", "friends", "skins", "servers", "folders", "accounts", "appearance", "settings", "help", "notifications", "admin"],
        "actions" => ["launch", "stop", "edit", "console", "server", "icon", "group", "folder", "export", "copy", "shortcut", "archive", "delete"],
        _ => []
    };

    public static readonly IReadOnlyList<string> ToolbarButtons = ["add", "friends", "skins", "servers", "folders", "settings", "help", "notifications", "admin", "accounts", "appearance", "reload", "importPrism"];
    public static readonly IReadOnlyList<string> InstanceButtons = ["launch", "stop", "edit", "console", "server", "icon", "rename", "group", "folder", "export", "copy", "shortcut", "archive", "delete"];

    public static IReadOnlyList<string> AvailableButtons(string type) => type == "actions" ? InstanceButtons : ToolbarButtons;
}

public static class LayoutManager
{
    public static LayoutDefinition Current { get; private set; } = BuiltInLayouts.All[0];
    public static event Action? Changed;

    public static string LayoutsDir => Path.Combine(AppPaths.Root, "layouts");

    public static List<LayoutDefinition> All()
    {
        var list = BuiltInLayouts.All.ToList();
        if (Directory.Exists(LayoutsDir))
        {
            foreach (var file in Directory.GetFiles(LayoutsDir, "*.json"))
            {
                var layout = JsonUtil.Load<LayoutDefinition>(file);
                if (layout == null) continue;
                layout.Id = "custom:" + Path.GetFileNameWithoutExtension(file);
                layout.BuiltIn = false;
                list.Add(layout);
            }
        }
        return list;
    }

    public static string DisplayName(LayoutDefinition layout) => layout.BuiltIn ? Loc.T(layout.Name) : layout.Name;

    public static LayoutDefinition Find(string? id) => All().FirstOrDefault(l => l.Id == id) ?? BuiltInLayouts.All[0];

    public static void Apply(LayoutDefinition layout)
    {
        Current = layout;
        Changed?.Invoke();
    }

    public static string SaveCustom(LayoutDefinition layout)
    {
        Directory.CreateDirectory(LayoutsDir);
        var invalid = Path.GetInvalidFileNameChars();
        var fileName = new string(layout.Name.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "layout";
        layout.BuiltIn = false;
        layout.Id = "custom:" + fileName;
        JsonUtil.Save(Path.Combine(LayoutsDir, fileName + ".json"), layout);
        return layout.Id;
    }

    public static void DeleteCustom(LayoutDefinition layout)
    {
        if (layout.BuiltIn || !layout.Id.StartsWith("custom:")) return;
        var path = Path.Combine(LayoutsDir, layout.Id["custom:".Length..] + ".json");
        if (File.Exists(path)) File.Delete(path);
    }
}

public static class BuiltInLayouts
{
    static LayoutBlock B(string type, params string[] buttons) =>
        new() { Type = type, Buttons = buttons.Length > 0 ? buttons.ToList() : null };

    public static IReadOnlyList<LayoutDefinition> All { get; } =
    [
        new()
        {
            Id = "main", Name = "layout_main", DescriptionKey = "layout_main_desc", BuiltIn = true, SuggestedTheme = "main",
            RightWidth = 270,
            Zones = new()
            {
                ["top"] = [B("menu")],
                ["center"] = [B("packs")],
                ["right"] = [B("packPanel")]
            }
        },
        new()
        {
            Id = "prism", Name = "layout_prism", DescriptionKey = "layout_prism_desc", BuiltIn = true, SuggestedTheme = "dark",
            RightWidth = 210,
            Zones = new()
            {
                ["top"] = [B("toolbar", "add", "friends", "skins", "servers", "folders", "settings", "help", "admin"), B("spacer"), B("account")],
                ["center"] = [B("instanceGrid")],
                ["right"] = [B("details"), B("actions", "launch", "stop", "edit", "console", "server", "icon", "group", "folder", "export", "copy", "shortcut", "archive", "delete")],
                ["bottom"] = [B("status")]
            }
        },
        new()
        {
            Id = "tlauncher", Name = "layout_tlauncher", DescriptionKey = "layout_tlauncher_desc", BuiltIn = true, SuggestedTheme = "minecraft",
            Zones = new()
            {
                ["top"] = [B("title"), B("spacer"), B("toolbar", "add", "friends", "skins", "servers", "folders", "appearance", "settings", "help")],
                ["center"] = [B("hero")],
                ["bottom"] = [B("playBar")]
            }
        },
        new()
        {
            Id = "klauncher", Name = "layout_klauncher", DescriptionKey = "layout_klauncher_desc", BuiltIn = true, SuggestedTheme = "dark",
            LeftWidth = 250,
            Zones = new()
            {
                ["top"] = [B("title"), B("spacer"), B("toolbar", "friends", "skins", "servers", "folders", "appearance", "settings", "help", "admin")],
                ["left"] = [B("instanceList")],
                ["center"] = [B("hero")],
                ["bottom"] = [B("playBar")]
            }
        },
        new()
        {
            Id = "modrinth", Name = "layout_modrinth", DescriptionKey = "layout_modrinth_desc", BuiltIn = true, SuggestedTheme = "mint",
            LeftWidth = 64, RightWidth = 240,
            Zones = new()
            {
                ["left"] = [B("navRail", "add", "friends", "skins", "servers", "folders", "accounts", "appearance", "settings", "help", "admin")],
                ["center"] = [B("instanceCards")],
                ["right"] = [B("details"), B("playButton"), B("actions", "edit", "console", "server", "folder", "export", "delete")],
                ["bottom"] = [B("status")]
            }
        },
        new()
        {
            Id = "curseforge", Name = "layout_curseforge", DescriptionKey = "layout_curseforge_desc", BuiltIn = true, SuggestedTheme = "ember",
            Zones = new()
            {
                ["top"] = [B("title"), B("toolbar", "add", "friends", "skins", "servers", "folders", "settings", "help"), B("spacer"), B("account")],
                ["center"] = [B("instanceCards")],
                ["bottom"] = [B("status")]
            }
        }
    ];
}
